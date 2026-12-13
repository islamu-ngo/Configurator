using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Core.Profiles;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliProfileInput
{
    internal static async ValueTask<CliInputBuffer> CredentialAsync(string path, CliExecution invocation,
        bool creating, CancellationToken token)
    {
        int maximum = Math.Min(val1: invocation.Io.MaximumBytes, val2: ProfileContainerPolicy.MaximumPassphraseUtf8Bytes);
        CliInputBuffer buffer = await invocation.Io.Input.ReadAsync(path, maximum, token).ConfigureAwait(continueOnCapturedContext: false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (buffer.Bytes.Length > maximum) throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
            ProfileContainerPolicy.ValidatePassphrase(buffer.Bytes.Span, creating);
            return buffer;
        }
        catch
        {
            // Containment reason: Dispose the passphrase input if validation or cancellation prevents transferring it to the caller.
            buffer.Dispose(); throw;
        }
    }

    internal static async ValueTask<ProfileRevisionDescriptor> ResolveAsync(IProfileVaultStore store,
        ProfileInput command, CancellationToken token)
    {
        IReadOnlyList<ProfileRevisionDescriptor> revisions = await store.ListAsync(token).ConfigureAwait(continueOnCapturedContext: false);
        ProfileFileKind kind = command.Comparison ? ProfileFileKind.Comparison : ProfileFileKind.Encrypted;
        return revisions.SingleOrDefault(item => item.ProfileId == command.ProfileId && item.SnapshotId == command.SnapshotId
            && item.Kind == kind) ?? throw new ProfileVaultStoreException(ProtectedArtifactStatus.InvalidRequest);
    }

    internal static async ValueTask<CliInputBuffer> ReadProfileAsync(ProfileInput command, CliExecution invocation,
        IProfileVaultStore? store, ProfileRevisionDescriptor? revision, CancellationToken token)
    {
        if (store is null) return await CliIoOperations.ReadAsync(invocation, command.Input!, token).ConfigureAwait(continueOnCapturedContext: false);
        byte[] bytes = await store.ReadAsync(revision!, token).ConfigureAwait(continueOnCapturedContext: false);
        return new CliInputBuffer(bytes);
    }

    internal static async ValueTask<UnlockedProfile> OpenAsync(ProfileInput command, CliExecution invocation,
        NativeProfileContainerCodec codec, IProfileVaultStore? store, ProfileRevisionDescriptor? revision,
        Func<IOsKeyringProvider> keyrings, CancellationToken token)
    {
        if (command.Device)
            return await codec.OpenNativeAsync(store!, revision!, command.RecipientIndex, keyrings(), token).ConfigureAwait(continueOnCapturedContext: false);
        using CliInputBuffer credential = await CredentialAsync(command.PassphraseInput!, invocation, creating: false, token).ConfigureAwait(continueOnCapturedContext: false);
        if (store is not null)
            return await codec.OpenStoredAsync(store, revision!, command.RecipientIndex, credential.Bytes, token).ConfigureAwait(continueOnCapturedContext: false);
        using CliInputBuffer bytes = await ReadProfileAsync(command, invocation, store: null, revision: null, token).ConfigureAwait(continueOnCapturedContext: false);
        return await codec.OpenAsync(bytes.Bytes, command.RecipientIndex, credential.Bytes, token).ConfigureAwait(continueOnCapturedContext: false);
    }
}
