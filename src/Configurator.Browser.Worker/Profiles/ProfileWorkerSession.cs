namespace Configurator.Browser.Worker.Profiles;

using System.Security.Cryptography;
using Configurator.Browser.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

/// <summary>Owns admitted transient input copies for one command, never a second editable answer tree.</summary>
internal sealed class ProfileWorkerInput : IDisposable
{
    public ProfileWorkerInput(ReadOnlyMemory<byte> payload = default, ReadOnlyMemory<byte> credential = default,
        ReadOnlyMemory<byte> definition = default, ReadOnlyMemory<byte> answers = default,
        IReadOnlyList<ReadOnlyMemory<byte>>? recipients = null)
    {
        if (payload.Length > ProfileContainerPolicy.MaximumContainerBytes ||
            credential.Length > ProfileContainerPolicy.MaximumPassphraseUtf8Bytes ||
            definition.Length > ProfileContainerPolicy.MaximumPayloadBytes ||
            answers.Length > ProfileContainerPolicy.MaximumPayloadBytes ||
            ExceedsRecipientLimits(recipients))
            throw new ProfileException(ProfileFailureCode.LimitExceeded);
        Payload = payload.ToArray();
        Credential = credential.ToArray();
        Definition = definition.ToArray();
        Answers = answers.ToArray();
        Recipients = recipients?.Select(bytes => bytes.ToArray()).ToArray() ?? [];
    }

    private static bool ExceedsRecipientLimits(IReadOnlyList<ReadOnlyMemory<byte>>? recipients) =>
        recipients is not null && (recipients.Count > ProfileContainerPolicy.MaximumRecipients ||
            recipients.Any(bytes => bytes.Length > ProfileContainerPolicy.MaximumPassphraseUtf8Bytes));

    public byte[] Payload { get; }
    public byte[] Credential { get; }
    public byte[] Definition { get; }
    public byte[] Answers { get; }
    public IReadOnlyList<byte[]> Recipients { get; }
    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(Payload);
        CryptographicOperations.ZeroMemory(Credential);
        CryptographicOperations.ZeroMemory(Definition);
        CryptographicOperations.ZeroMemory(Answers);
        foreach (byte[] bytes in Recipients) CryptographicOperations.ZeroMemory(bytes);
    }
    public override string ToString() => "ProfileWorkerInput:Restricted";
}

/// <summary>Only explicit download or inspect operations may attach owned restricted bytes.</summary>
internal sealed class ProfileWorkerResult(ProfileWorkerReply reply, byte[]? output = null) : IDisposable
{
    private byte[]? _output = output;
    public ProfileWorkerReply Reply { get; } = reply;
    public ReadOnlyMemory<byte> Output => _output ?? ReadOnlyMemory<byte>.Empty;
    public void Dispose()
    {
        byte[]? bytes = Interlocked.Exchange(ref _output, null);
        if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
    }
    public override string ToString() => nameof(ProfileWorkerResult);
}

/// <summary>Dedicated worker custody. Caller-supplied authority is fenced again by the owning Browser client.</summary>
internal sealed class ProfileWorkerSession(IProfileContainerCodec codec) : IDisposable
{
    // Disposal can race a completed unlock or a synchronous replacement of the retained profile.
    private readonly Lock _profileGate = new();
    private UnlockedProfile? _profile;
    private Guid _reference;
    private bool _adopted;
    private ProfileWorkerAuthority? _authority;
    private long _request;
    private int _active;
    private int _disposed;
    private readonly HashSet<DefinitionPath> _excluded = [];

    public async ValueTask<ProfileWorkerResult> ExecuteAsync(ProfileWorkerRequest request, ProfileWorkerInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(input);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.CompareExchange(ref _active, value: 1, comparand: 0) != 0)
            throw new ProfileException(ProfileFailureCode.Busy);
        try
        {
            Admit(request);
            cancellationToken.ThrowIfCancellationRequested();
            using var output = new ProfileWorkerOutput();
            ProfileWorkerReply reply = await DispatchAsync(request, input, output, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
            EnsureAlive(cancellationToken);
            return output.TakeResult(reply);
        }
        finally { Volatile.Write(ref _active, 0); }
    }

    private async ValueTask<ProfileWorkerReply> DispatchAsync(ProfileWorkerRequest request, ProfileWorkerInput input,
        ProfileWorkerOutput output, CancellationToken cancellationToken)
    {
        ProfileWorkerReply reply = new(request.Authority, request.RequestId, "ok");
        return request.Operation switch
        {
            "unlock" => await UnlockAsync(request, input, reply, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
            "adopt" => Adopt(request, reply),
            "plan" => Plan(request, input, reply),
            "inspect" => Inspect(request, reply, output),
            "retire-field" => RetireField(request, reply),
            "download" or "seal" => await ComposeAsync(request, input, reply, output, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false),
            "create" => await output.CreateAsync(request, input, reply, codec, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false),
            "recover" => await RecoverAsync(request, input, reply, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
            _ => throw new ProfileException(ProfileFailureCode.InvalidPayload)
        };
    }

    private async ValueTask<ProfileWorkerReply> UnlockAsync(ProfileWorkerRequest request, ProfileWorkerInput input,
        ProfileWorkerReply reply, CancellationToken cancellationToken)
    {
        if (_profile is not null) throw new ProfileException(ProfileFailureCode.ModeRestricted);
        UnlockedProfile opened = await codec.OpenAsync(input.Payload, request.RecipientIndex,
            input.Credential, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        try
        {
            lock (_profileGate)
            {
                EnsureAlive(cancellationToken);
                _reference = Guid.NewGuid();
                reply = Describe(reply, opened);
                _profile = opened;
            }
        }
        catch
        {
            // Containment reason: Dispose the unlocked profile if the session cannot take ownership, then propagate the original failure.
            opened.Dispose();
            throw;
        }
        return reply;
    }

    private ProfileWorkerReply Adopt(ProfileWorkerRequest request, ProfileWorkerReply reply)
    {
        if (_adopted || _profile is null || request.ProfileReference == Guid.Empty ||
            request.ProfileReference != _reference)
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
        // The real catalogue checks safe historical identity before the client sends this command.
        CompareBaselineSnapshot baseline = CompareBaselineCodec.Create(_profile);
        _adopted = true;
        return Describe(reply, _profile) with { PublicValues = baseline.PublicValues };
    }

    private ProfileWorkerReply Plan(ProfileWorkerRequest request, ProfileWorkerInput input, ProfileWorkerReply reply)
    {
        UnlockedProfile profile = RequireProfile(request);
        Definition target = DefinitionCodec.ParseJson(input.Definition);
        ProfileUpgradePlan plan = ProfileUpgradePlanner.Plan(profile, target);
        return Describe(reply, profile) with
        {
            Fields = plan.Fields.Select(field => new ProfileWorkerField(Path: field.FieldPath,
                Eligibility: field.Eligibility.ToString(), Comparison: field.Comparison.ToString())).ToArray()
        };
    }

    private ProfileWorkerReply Inspect(ProfileWorkerRequest request, ProfileWorkerReply reply, ProfileWorkerOutput output)
    {
        UnlockedProfile profile = RequireProfile(request);
        output.Inspect(profile);
        return Describe(reply, profile) with { OutputKind = "inspect" };
    }

    private ProfileWorkerReply RetireField(ProfileWorkerRequest request, ProfileWorkerReply reply)
    {
        _ = RequireProfile(request);
        if (request.ExcludedPaths.Length != 1)
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        RetireFields(request.ExcludedPaths);
        return Describe(reply, RequireProfile(request));
    }

    private async ValueTask<ProfileWorkerReply> ComposeAsync(ProfileWorkerRequest request, ProfileWorkerInput input,
        ProfileWorkerReply reply, ProfileWorkerOutput output, CancellationToken cancellationToken)
    {
        _ = RequireProfile(request);
        RetireFields(request.ExcludedPaths);
        UnlockedProfile profile = RequireProfile(request);
        Definition target = DefinitionCodec.ParseJson(input.Definition);
        AnswerSnapshot answers = AnswerSnapshotCodec.ParseJson(input.Answers, request.Authority.AnswerRevision);
        using var scope = new ProfileCompositionInput(profile, target, answers, _excluded);
        reply = Describe(reply, profile);
        return request.Operation == "download"
            ? await output.DownloadAsync(scope, request, reply, EnsureAlive, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)
            : await output.SealAsync(scope, request, input, reply, codec, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private async ValueTask<ProfileWorkerReply> RecoverAsync(ProfileWorkerRequest request, ProfileWorkerInput input,
        ProfileWorkerReply reply, CancellationToken cancellationToken)
    {
        if (!request.PortableRecoveryConfigured ||
            request.RecipientIndex < (request.DeviceRecipientId is null ? 0 : 1))
            throw new ProfileRecoveryException(ProfileRecoveryFailure.NotPortableRecipient);
        if (request.ProfileId == Guid.Empty || request.SnapshotId == Guid.Empty ||
            !ArtifactDigest.TryParse(request.TrustedDigest, out ArtifactDigest expected) ||
            ArtifactDigest.Compute(input.Payload) != expected)
            throw new ProfileRecoveryException(ProfileRecoveryFailure.CiphertextMismatch);
        using UnlockedProfile recovered = await codec.OpenAsync(input.Payload, request.RecipientIndex,
            input.Credential, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (recovered.ProfileId != request.ProfileId || recovered.SnapshotId != request.SnapshotId)
            throw new ProfileRecoveryException(ProfileRecoveryFailure.IdentityMismatch);
        return reply with
        {
            ProfileId = recovered.ProfileId,
            SnapshotId = recovered.SnapshotId,
            CiphertextDigest = expected.Value,
            Status = "verified-for-snapshot"
        };
    }

    private void Admit(ProfileWorkerRequest request)
    {
        ProfileWorkerAuthority current = request.Authority;
        if (!HasConsent(current) || request.RequestId <= _request ||
            request.ExcludedPaths.Length > 4096 || request.ExcludedPaths.Any(path => path is null || path.Length > 4096) ||
            codec.DeviceRecipientId is not null)
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
        if (_authority is { } prior && !ContinuesAuthority(current: current, prior: prior))
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
        _authority = current;
        _request = request.RequestId;
    }

    private static bool ContinuesAuthority(ProfileWorkerAuthority current, ProfileWorkerAuthority prior) =>
        current.WorkspaceId == prior.WorkspaceId && current.ConsentEpoch == prior.ConsentEpoch &&
        current.Generation >= prior.Generation && current.AnswerRevision >= prior.AnswerRevision;

    private static bool HasConsent(ProfileWorkerAuthority authority) =>
        authority.ConsentGranted && authority.WorkspaceId != Guid.Empty && authority.ConsentEpoch > 0 &&
        authority.Generation >= 0 && authority.AnswerRevision >= 0;

    private UnlockedProfile RequireProfile(ProfileWorkerRequest request) =>
        _adopted && _profile is { } profile && request.ProfileReference != Guid.Empty && request.ProfileReference == _reference
            ? profile : throw new ProfileException(ProfileFailureCode.ModeRestricted);

    private void RetireFields(string[] paths)
    {
        DefinitionPath[] retiring = paths.Select(DefinitionPath.Parse)
            .Select(path => path.Segments.Count == 0 ? path : DefinitionPath.FromSegments([path.Segments[0]]))
            .Where(path => !_excluded.Contains(path)).Distinct().ToArray();
        if (retiring.Length == 0) return;
        lock (_profileGate)
        {
            UnlockedProfile predecessor = _profile ?? throw new ProfileException(ProfileFailureCode.ModeRestricted);
            _profile = null;
            _profile = ProfilePayloadCodec.RetireRetainedFields(predecessor, retiring);
            _excluded.UnionWith(retiring);
        }
    }

    private ProfileWorkerReply Describe(ProfileWorkerReply reply, UnlockedProfile profile) => reply with
    {
        ProfileReference = _reference,
        ProfileId = profile.ProfileId,
        SnapshotId = profile.SnapshotId,
        Mode = profile.Mode.ToString(),
        FamilyId = profile.FamilyId,
        DefinitionRevision = profile.DefinitionRevision,
        DefinitionDigest = profile.DefinitionDigest.Value,
        RetainedPaths = ProfileUpgradePlanner.RetainedFieldPaths(profile)
            .Where(path => !_excluded.Contains(path))
            .Select(path => path.ToPointer()).ToArray()
    };

    private void EnsureAlive(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        token.ThrowIfCancellationRequested();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        lock (_profileGate)
        {
            _profile?.Dispose();
            _profile = null;
            _reference = Guid.Empty;
        }
    }
}
