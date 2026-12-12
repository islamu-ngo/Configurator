namespace Configurator.Browser.Worker.Profiles;

using System.Security.Cryptography;
using Configurator.Browser.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

/// <summary>Retains restricted output until the session rechecks cancellation and transfers ownership.</summary>
internal sealed class ProfileWorkerOutput : IDisposable
{
    private byte[]? _bytes;

    internal ProfileWorkerResult TakeResult(ProfileWorkerReply reply)
    {
        var result = new ProfileWorkerResult(reply, _bytes);
        _bytes = null;
        return result;
    }

    internal void Inspect(UnlockedProfile profile) =>
        _bytes = AnswerSnapshotCodec.Serialize(ProfilePayloadCodec.InspectAnswers(profile));

    internal async ValueTask<ProfileWorkerReply> CreateAsync(ProfileWorkerRequest request, ProfileWorkerInput input,
        ProfileWorkerReply reply, IProfileContainerCodec codec, CancellationToken cancellationToken)
    {
        Definition definition = DefinitionCodec.ParseJson(input.Definition);
        AnswerSnapshot answers = AnswerSnapshotCodec.ParseJson(input.Answers, request.Authority.AnswerRevision);
        if (!DefinitionValidator.Validate(definition.Preparation, answers, cancellationToken).IsReady)
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        ProfileProtectionMode mode = request.Mode switch
        {
            nameof(ProfileProtectionMode.ImportUpgradeOnly) => ProfileProtectionMode.ImportUpgradeOnly,
            nameof(ProfileProtectionMode.InspectableEncrypted) => ProfileProtectionMode.InspectableEncrypted,
            _ => throw new ProfileException(ProfileFailureCode.ModeRestricted)
        };
        byte[] payload = ProfilePayloadCodec.Serialize(definition, answers, mode, profileId: request.ProfileId,
            snapshotId: request.SnapshotId, definitionSource: request.DefinitionSource ?? "", environmentContext: request.EnvironmentContext ?? "");
        try { _bytes = await codec.SealAsync(payload, Materials(input), cancellationToken).ConfigureAwait(continueOnCapturedContext: false); }
        finally { CryptographicOperations.ZeroMemory(payload); }
        return reply with
        {
            ProfileId = request.ProfileId,
            SnapshotId = request.SnapshotId,
            Mode = request.Mode,
            FamilyId = definition.FamilyId,
            DefinitionRevision = definition.Revision,
            DefinitionDigest = definition.Digest.Value,
            OutputKind = "profile",
            CiphertextDigest = ArtifactDigest.Compute(_bytes).Value
        };
    }

    internal async ValueTask<ProfileWorkerReply> SealAsync(ProfileCompositionInput scope, ProfileWorkerRequest request,
        ProfileWorkerInput input, ProfileWorkerReply reply, IProfileContainerCodec codec, CancellationToken cancellationToken)
    {
        using ProfileSealedSnapshot sealedProfile = await ProfileArtifactComposer.SealAsync(scope,
            codec, request.SnapshotId, Materials(input), cancellationToken: cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        _bytes = sealedProfile.CopyContainer();
        return reply with
        {
            SnapshotId = sealedProfile.Reference.SnapshotId,
            OutputKind = "profile",
            CiphertextDigest = sealedProfile.Reference.Digest.Value
        };
    }

    internal async ValueTask<ProfileWorkerReply> DownloadAsync(ProfileCompositionInput scope, ProfileWorkerRequest request,
        ProfileWorkerReply reply, Action<CancellationToken> ensureAlive, CancellationToken cancellationToken)
    {
        ProfileArtifactResult prepared = ProfileArtifactComposer.Compose(scope,
            request.ArtifactId ?? throw new ProfileException(ProfileFailureCode.InvalidPayload),
            cancellationToken);
        using ProfileArtifact? artifact = prepared.Artifact;
        if (artifact is null)
            return reply with { Status = "not-ready", Codes = prepared.Diagnostics.Select(d => d.Code).Distinct().ToArray() };
        await artifact.WriteToBrowserDownloadAsync((bytes, token) =>
        {
            ensureAlive(token);
            _bytes = bytes.ToArray();
            return ValueTask.CompletedTask;
        }, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        return reply with { OutputKind = "artifact" };
    }

    private static ReadOnlyMemory<byte>[] Materials(ProfileWorkerInput input) =>
        input.Recipients.Select(bytes => (ReadOnlyMemory<byte>)bytes).ToArray();

    public void Dispose()
    {
        if (_bytes is not null) CryptographicOperations.ZeroMemory(_bytes);
        _bytes = null;
    }
}
