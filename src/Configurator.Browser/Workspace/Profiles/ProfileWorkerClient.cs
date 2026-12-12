namespace Configurator.Browser.Profiles;

using System.Security.Cryptography;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Microsoft.JSInterop;

/// <summary>
/// Browser transport for one owned dedicated worker. The callback reads the actual workspace's authority.
/// Retirement terminates the worker synchronously; it promises neither physical WebCrypto termination nor erasure.
/// </summary>
internal sealed class ProfileWorkerClient(IJSInProcessRuntime javascript, Func<ProfileWorkerAuthority> currentAuthority)
    : IDisposable
{
    private static int _admittedOperation;
    private IJSInProcessObjectReference? _bridge;
    private string _channel = Guid.NewGuid().ToString("N");
    private long _request;
    private bool _disposed;

    public Task<ProfileWorkerReply> OpenAsync(ReadOnlyMemory<byte> container, int recipientIndex,
        ReadOnlyMemory<byte> passphraseUtf8, Func<ProfileWorkerReply, bool> admitHistoricalIdentity,
        CancellationToken cancellationToken = default) =>
        RunAsync(new(Capture(), 0, "unlock") { RecipientIndex = recipientIndex }, payload: container, credential: passphraseUtf8,
            definition: null, answers: null, recipients: [], confirmations: null, cancellationToken, historicalAdmission: admitHistoricalIdentity);

    public Task<ProfileWorkerReply> PlanAsync(Guid profileReference, Definition admittedTarget,
        CancellationToken cancellationToken = default) =>
        RunAsync(new(Capture(), 0, "plan") { ProfileReference = profileReference }, payload: default, credential: default,
            admittedTarget, null, recipients: [], confirmations: null, cancellationToken);

    /// <summary>Retires the worker's whole retained root before an ordinary replacement can be accepted.</summary>
    public async Task<ProfileWorkerReply> RetireAsync(Guid profileReference, DefinitionPath path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        DiscardOutput();
        try
        {
            return await RunAsync(new(Capture(), 0, "retire-field")
            {
                ProfileReference = profileReference,
                ExcludedPaths = [path.ToPointer()]
            }, payload: default, credential: default, definition: null, answers: null,
                recipients: [], confirmations: null, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch
        {
            // Containment reason: Retire the channel if field retirement fails so the worker cannot retain authority over that field.
            Retire();
            throw;
        }
    }

    public Task<ProfileWorkerReply> DownloadArtifactAsync(Guid profileReference, Definition admittedTarget,
        AnswerSnapshot ordinaryPublicAndReplacementAnswers, string artifactId,
        IReadOnlySet<DefinitionPath>? excludedRetainedPaths = null, CancellationToken cancellationToken = default) =>
        RunAsync(new(Capture(), 0, "download")
        {
            ProfileReference = profileReference,
            ArtifactId = artifactId,
            ExcludedPaths = Paths(excludedRetainedPaths)
        }, payload: default, credential: default, admittedTarget, ordinaryPublicAndReplacementAnswers, recipients: [], confirmations: null, cancellationToken);

    public Task<ProfileWorkerReply> SealAsync(Guid profileReference, Definition admittedTarget,
        AnswerSnapshot ordinaryPublicAndReplacementAnswers, Guid newSnapshotId,
        IReadOnlyList<ReadOnlyMemory<byte>> passphrases, IReadOnlyList<ReadOnlyMemory<byte>> confirmations,
        IReadOnlySet<DefinitionPath>? excludedRetainedPaths = null, CancellationToken cancellationToken = default) =>
        RunAsync(new(Capture(), 0, "seal")
        {
            ProfileReference = profileReference,
            SnapshotId = newSnapshotId,
            ExcludedPaths = Paths(excludedRetainedPaths)
        }, payload: default, credential: default, admittedTarget, ordinaryPublicAndReplacementAnswers,
            recipients: passphrases, confirmations: confirmations, cancellationToken);

    public Task<ProfileWorkerReply> CreateAsync(Definition admittedDefinition, AnswerSnapshot answers,
        ProfileProtectionMode mode, Guid profileId, Guid snapshotId, string definitionSource, string environmentContext,
        IReadOnlyList<ReadOnlyMemory<byte>> passphrases, IReadOnlyList<ReadOnlyMemory<byte>> confirmations,
        CancellationToken cancellationToken = default) =>
        RunAsync(new(Capture(), 0, "create")
        {
            ProfileId = profileId,
            SnapshotId = snapshotId,
            Mode = mode.ToString(),
            DefinitionSource = definitionSource,
            EnvironmentContext = environmentContext
        }, payload: default, credential: default, admittedDefinition, answers, recipients: passphrases, confirmations: confirmations, cancellationToken);

    public Task<ProfileWorkerReply> VerifyRecoveryAsync(ProfileRecoveryReference trustedReference,
        ReadOnlyMemory<byte> exactContainer, int recipientIndex, ReadOnlyMemory<byte> passphraseUtf8,
        CancellationToken cancellationToken = default)
    {
        if (!trustedReference.PortableRecoveryConfigured ||
            recipientIndex < (trustedReference.DeviceRecipientId is null ? 0 : 1))
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
        return RunAsync(new(Capture(), 0, "recover")
        {
            ProfileId = trustedReference.ProfileId,
            SnapshotId = trustedReference.SnapshotId,
            TrustedDigest = trustedReference.Digest.Value,
            RecipientIndex = recipientIndex,
            DeviceRecipientId = trustedReference.DeviceRecipientId,
            PortableRecoveryConfigured = trustedReference.PortableRecoveryConfigured
        }, payload: exactContainer, credential: passphraseUtf8, definition: null, answers: null,
            recipients: [], confirmations: null, cancellationToken);
    }

    /// <summary>Explicit inspectable-mode disclosure into the caller's consented editable answer flow.</summary>
    public async Task<AnswerSnapshot> InspectAsync(Guid profileReference, CancellationToken cancellationToken = default)
    {
        AnswerSnapshot? disclosed = null;
        await RunAsync(new(Capture(), 0, "inspect") { ProfileReference = profileReference }, payload: default, credential: default,
            definition: null, answers: null, recipients: [], confirmations: null, cancellationToken, bytes =>
            {
                disclosed = AnswerSnapshotCodec.ParseJson(bytes, currentAuthority().AnswerRevision);
            }).ConfigureAwait(continueOnCapturedContext: false);
        return disclosed ?? throw new ProfileException(ProfileFailureCode.ModeRestricted);
    }

    /// <summary>Call directly from consent revocation, workspace replacement and disposal, before awaiting cleanup.</summary>
    public void Retire()
    {
        string retired = _channel;
        _channel = Guid.NewGuid().ToString("N");
        _bridge?.InvokeVoid("retire", retired);
    }

    public void DiscardOutput() => _bridge?.InvokeVoid("discard", _channel);

    private ProfileWorkerAuthority Capture()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ProfileWorkerAuthority authority = currentAuthority();
        if (!authority.ConsentGranted || authority.WorkspaceId == Guid.Empty || authority.ConsentEpoch <= 0)
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
        return authority;
    }

    private async Task<ProfileWorkerReply> RunAsync(ProfileWorkerRequest command, ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> credential, Definition? definition, AnswerSnapshot? answers,
        IReadOnlyList<ReadOnlyMemory<byte>> recipients, IReadOnlyList<ReadOnlyMemory<byte>>? confirmations,
        CancellationToken cancellationToken, Action<ReadOnlyMemory<byte>>? disclose = null,
        Func<ProfileWorkerReply, bool>? historicalAdmission = null)
    {
        ReserveOperation(cancellationToken);
        string channel = _channel;
        bool opening = command.Operation == "unlock";
        bool adopted = false;
        var transfer = new ProfileWorkerTransfer();
        try
        {
            CheckCurrent(command.Authority, channel, cancellationToken);
            transfer.Admit(command, payload: payload, credential: credential, recipients: recipients, confirmations: confirmations);
            command = BindRevision(command, answers);
            transfer.Serialize(definition, answers);
            IJSInProcessObjectReference bridge = await GetBridgeAsync(command.Authority, channel, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
            CheckCurrent(command.Authority, channel, cancellationToken);
            using CancellationTokenRegistration registration = RetireOnCancellation(channel, cancellationToken);
            await bridge.InvokeVoidAsync("open", channel).ConfigureAwait(continueOnCapturedContext: false);
            CheckCurrent(command.Authority, channel, cancellationToken);
            string response = await transfer.ExecuteAsync(bridge, channel, command).ConfigureAwait(continueOnCapturedContext: false);
            CheckCurrent(command.Authority, channel, cancellationToken);
            ProfileWorkerReply reply = ProfileWorkerTransfer.Parse(response, command);
            if (opening && reply.Status == "ok")
            {
                reply = await AdoptAsync(bridge, channel, reply, historicalAdmission, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                adopted = true;
            }
            PublishOutput(bridge, channel, command, reply, disclose, cancellationToken);
            return reply;
        }
        catch (JSException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
        }
        finally
        {
            try { ReleaseChannel(channel, opening && !adopted); }
            finally
            {
                transfer.Dispose();
                Volatile.Write(ref _admittedOperation, 0);
            }
        }
    }

    private static void ReserveOperation(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref _admittedOperation, value: 1, comparand: 0) != 0)
            throw new ProfileException(ProfileFailureCode.Busy);
    }

    private ProfileWorkerRequest BindRevision(ProfileWorkerRequest command, AnswerSnapshot? answers)
    {
        if (answers is not null && answers.InputRevision != command.Authority.AnswerRevision)
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
        return command with { RequestId = checked(++_request) };
    }

    private CancellationTokenRegistration RetireOnCancellation(string channel, CancellationToken token) =>
        token.Register(() =>
        {
            if (_channel == channel) Retire();
        });

    private void ReleaseChannel(string channel, bool retire)
    {
        if (retire && _channel == channel) Retire();
        _bridge?.InvokeVoid("discard", channel);
    }

    private async Task<IJSInProcessObjectReference> GetBridgeAsync(ProfileWorkerAuthority authority, string channel,
        CancellationToken cancellationToken)
    {
        if (_bridge is not null) return _bridge;
        using IJSInProcessObjectReference module = await javascript.InvokeAsync<IJSInProcessObjectReference>("import",
            "./js/profile-worker-host.js").ConfigureAwait(continueOnCapturedContext: false);
        return _bridge = CreateBridge(module, authority, channel, cancellationToken);
    }

    private IJSInProcessObjectReference CreateBridge(IJSInProcessObjectReference module,
        ProfileWorkerAuthority authority, string channel, CancellationToken token)
    {
        CheckCurrent(authority, channel, token);
        return module.Invoke<IJSInProcessObjectReference>("createBridge");
    }

    private async Task<ProfileWorkerReply> AdoptAsync(IJSInProcessObjectReference bridge, string channel,
        ProfileWorkerReply candidate, Func<ProfileWorkerReply, bool>? historicalAdmission, CancellationToken cancellationToken)
    {
        try
        {
            if (candidate.OutputKind is not null || candidate.PublicValues is not null ||
                historicalAdmission is null || !historicalAdmission(candidate))
                throw new ProfileException(ProfileFailureCode.ModeRestricted);
            CheckCurrent(candidate.Authority, channel, cancellationToken);
            ProfileWorkerRequest command = new(candidate.Authority, checked(++_request), "adopt")
            {
                ProfileReference = candidate.ProfileReference
            };
            using var adoption = new ProfileWorkerTransfer();
            string response = await adoption.ExecuteAsync(bridge, channel, command).ConfigureAwait(continueOnCapturedContext: false);
            CheckCurrent(command.Authority, channel, cancellationToken);
            ProfileWorkerReply reply = ProfileWorkerTransfer.Parse(response, command);
            if (reply.ProfileReference != command.ProfileReference || reply.Status != "ok")
                throw new ProfileException(ProfileFailureCode.ModeRestricted);
            return reply;
        }
        catch
        {
            // Containment reason: Retire the still-current channel if adoption cannot be verified, then propagate the original failure.
            if (_channel == channel) Retire();
            throw;
        }
    }

    private void PublishOutput(IJSInProcessObjectReference bridge, string channel, ProfileWorkerRequest command,
        ProfileWorkerReply reply, Action<ReadOnlyMemory<byte>>? disclose, CancellationToken cancellationToken)
    {
        if (reply.OutputKind is null) return;
        if (reply.Status != "ok") throw new ProfileException(ProfileFailureCode.ModeRestricted);
        switch (command.Operation)
        {
            case "download" when reply.OutputKind == "artifact":
            case "seal" or "create" when reply.OutputKind == "profile":
                bridge.InvokeVoid("download", channel, command.RequestId, reply.OutputKind);
                break;
            case "inspect" when reply.OutputKind == "inspect" && disclose is not null:
                TakeDisclosure(bridge, command, channel, disclose, cancellationToken);
                break;
            default: throw new ProfileException(ProfileFailureCode.ModeRestricted);
        }
    }

    // Keep in-process JS transfers synchronous with authority checks and zeroization.
    private void TakeDisclosure(IJSInProcessObjectReference bridge, ProfileWorkerRequest command,
        string channel, Action<ReadOnlyMemory<byte>> disclose, CancellationToken token)
    {
        byte[] bytes = bridge.Invoke<byte[]>("takeDisclosure", channel, command.RequestId);
        try
        {
            CheckCurrent(command.Authority, channel, token);
            disclose(bytes);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private void CheckCurrent(ProfileWorkerAuthority captured, string channel, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_channel != channel || currentAuthority() != captured || !captured.ConsentGranted)
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
    }

    private static string[] Paths(IReadOnlySet<DefinitionPath>? paths) =>
        paths?.Select(path => path.ToPointer()).ToArray() ?? [];

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Retire();
        _bridge?.Dispose();
        _bridge = null;
    }
}
