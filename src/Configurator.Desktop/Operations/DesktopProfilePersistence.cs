namespace Configurator.Desktop.Operations;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Presentation;

/// <summary>Limits profile plaintext and key leases to the operation that reads or seals a snapshot.</summary>
internal sealed class DesktopProfilePersistence(
    Func<DefinitionFormModel?> currentForm, Func<Definition> currentDefinition,
    IMessenger messenger,
    Func<string, IProfileVaultStore> stores,
    IOsKeyringProvider keyring)
{
    internal async Task<bool> OpenAsync(DesktopOperation operation, DefinitionFormModel form,
        ProfileRecipientChoice choice, Func<bool> isSelectionCurrent, string directory, string passphrase)
    {
        CancellationToken token = operation.Token;
        byte[] material = Encode(passphrase);
        DefinitionFormModel? candidate = null;
        try
        {
            var store = stores(directory);
            using var codec = new NativeProfileContainerCodec();
            // Resume on the native owner context before synchronous form adoption.
            // The shell token fences all input/replacement changes during native work.
            UnlockedProfile unlocked = await codec.OpenSelectedAsync(store, choice, material, keyring, token).ConfigureAwait(continueOnCapturedContext: true);
            bool transferred = false;
            try
            {
                token.ThrowIfCancellationRequested();
                if (!isSelectionCurrent()) return false;
                candidate = new DefinitionFormModel(form.Definition);
                bool opened = await new DefinitionProfileActions(currentDefinition(), candidate).OpenAsync(_ =>
                {
                    transferred = true;
                    return Task.FromResult(unlocked);
                }, token).ConfigureAwait(continueOnCapturedContext: true);
                if (!opened || !await TransferAsync(operation, form: form, candidate: candidate, isSelectionCurrent)
                        .ConfigureAwait(continueOnCapturedContext: true)) return false;
                candidate = null;
                return true;
            }
            finally { if (!transferred) unlocked.Dispose(); }
        }
        finally
        {
            candidate?.Dispose();
            CryptographicOperations.ZeroMemory(material);
        }
    }

    private async Task<bool> TransferAsync(DesktopOperation operation, DefinitionFormModel form,
        DefinitionFormModel candidate, Func<bool> isSelectionCurrent)
    {
        var request = messenger.Send(new WorkspaceReplacementRequestedMessage
        {
            Operation = operation,
            Release = currentDefinition(),
            Candidate = candidate,
            ExpectedForm = form,
            ExpectedRevision = operation.ExpectedRevision,
            Mode = WorkspaceReplacementMode.Interactive,
            IsSourceCurrent = isSelectionCurrent
        });
        return request.HasReceivedResponse && await request.Response.ConfigureAwait(continueOnCapturedContext: true);
    }

    internal async Task SaveAsync(IProfileSaveSettings settings, string passphrase, string confirmation,
        Action<ProfileRecoveryReference> recordReference, CancellationToken token)
    {
        DefinitionFormModel form = currentForm() ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (settings.ModeIndex is < 0 or > 3) throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (settings.ModeIndex == 3)
        {
            messenger.Send(new FocusRequestedMessage("SelectOutput"));
            settings.Status = "profile-target-output";
            return;
        }
        var store = stores(settings.Directory);
        Guid snapshotId = Guid.NewGuid();
        if (settings.ModeIndex == 0)
        {
            await SaveBaselineAsync(settings, store, form, snapshotId, token).ConfigureAwait(continueOnCapturedContext: true);
            return;
        }
        byte[] material = Encode(passphrase);
        byte[]? confirmed = null;
        try
        {
            confirmed = Encode(confirmation);
            ValidatePassphrase(material: material, confirmed: confirmed);
            using OsKeyringResult? device = await LookupDeviceAsync(settings, token).ConfigureAwait(continueOnCapturedContext: true);
            token.ThrowIfCancellationRequested();
            using var codec = new NativeProfileContainerCodec(device?.Lease);
            IReadOnlyList<ReadOnlyMemory<byte>> recipients = material.Length == 0 ? [] : [material];
            using var sealedProfile = await SealAsync(settings, form, codec, snapshotId, recipients, token)
                .ConfigureAwait(continueOnCapturedContext: true);
            if (sealedProfile is null) { settings.Status = "profile-stale"; return; }
            await SaveEncryptedAsync(settings, store, sealedProfile, recordReference, token)
                .ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
            if (confirmed is not null) CryptographicOperations.ZeroMemory(confirmed);
        }
    }

    private static void ValidatePassphrase(byte[] material, byte[] confirmed)
    {
        if (!CryptographicOperations.FixedTimeEquals(left: material, right: confirmed))
            throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
        if (material.Length > 0) ProfileContainerPolicy.ValidatePassphrase(material, creating: true);
    }

    private async Task SaveBaselineAsync(IProfileSaveSettings settings, IProfileVaultStore store,
        DefinitionFormModel form, Guid snapshotId, CancellationToken token)
    {
        // An ordinary snapshot is incomplete after blind open; never silently turn it into a baseline.
        if (form.Profile is not null) throw new ProfileException(ProfileFailureCode.InvalidPayload);
        Guid profileId = Guid.NewGuid();
        byte[] baseline = CompareBaselineCodec.Serialize(CompareBaselineCodec.Create(currentDefinition(),
            form.Snapshot(), profileId: profileId, snapshotId: snapshotId, settings.EnvironmentContext));
        try { Report(settings, await store.SaveAsync(profileId: profileId, snapshotId: snapshotId, ProfileFileKind.Comparison, baseline, token).ConfigureAwait(continueOnCapturedContext: true)); }
        finally { CryptographicOperations.ZeroMemory(baseline); }
    }

    private async Task<ProfileSealedSnapshot?> SealAsync(IProfileSaveSettings settings,
        DefinitionFormModel form, NativeProfileContainerCodec codec, Guid snapshotId,
        IReadOnlyList<ReadOnlyMemory<byte>> recipients, CancellationToken token)
    {
        if (form.Profile is { } held)
            return await form.SealProfileAsync(codec, snapshotId, recipients,
                settings.AcknowledgeDeviceOnly ? held.ProfileId : null, token).ConfigureAwait(continueOnCapturedContext: true);
        Guid profileId = Guid.NewGuid();
        byte[] payload = ProfilePayloadCodec.Serialize(currentDefinition(), form.Snapshot(),
            settings.ModeIndex == 1 ? ProfileProtectionMode.ImportUpgradeOnly : ProfileProtectionMode.InspectableEncrypted,
            profileId: profileId, snapshotId: snapshotId, definitionSource: "local", environmentContext: settings.EnvironmentContext);
        try
        {
            using UnlockedProfile fresh = ProfilePayloadCodec.Admit(payload);
            return await ProfileRecipientLifecycle.SealAsync(fresh, codec, recipients,
                settings.AcknowledgeDeviceOnly ? profileId : null, token).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    private static async Task SaveEncryptedAsync(IProfileSaveSettings settings, IProfileVaultStore store,
        ProfileSealedSnapshot sealedProfile, Action<ProfileRecoveryReference> recordReference, CancellationToken token)
    {
        byte[] encrypted = sealedProfile.CopyContainer();
        try
        {
            ProfileRecoveryReference reference = sealedProfile.Reference;
            var result = await store.SaveAsync(profileId: reference.ProfileId, snapshotId: reference.SnapshotId,
                ProfileFileKind.Encrypted, encrypted, token).ConfigureAwait(continueOnCapturedContext: true);
            Report(settings, result);
            if (result.Outcomes.Count > 0 && result.Outcomes.All(outcome => outcome.Result?.InstallationEstablished == true))
                recordReference(reference);
        }
        finally { CryptographicOperations.ZeroMemory(encrypted); }
    }

    internal async Task<string> CompareBaselineAsync(DefinitionFormModel form, ProfileRevisionDescriptor revision,
        IProfileSaveSettings settings, CancellationToken token)
    {
        byte[] bytes = await stores(settings.Directory).ReadAsync(revision, token).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            CompareBaselineSnapshot baseline = CompareBaselineCodec.ParseJson(bytes);
            CompareBaselineSnapshot current = CompareBaselineCodec.Create(currentDefinition(), form.Snapshot(),
                profileId: baseline.ProfileId, snapshotId: Guid.NewGuid(), settings.EnvironmentContext);
            return baseline.DefinitionDigest != current.DefinitionDigest ? "profile-schema-unavailable" :
                JsonElement.DeepEquals(element1: baseline.PublicValues, element2: current.PublicValues)
                    ? "profile-public-unchanged-secret-unavailable" : "profile-public-changed-secret-unavailable";
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private async ValueTask<OsKeyringResult?> LookupDeviceAsync(IProfileSaveSettings settings, CancellationToken token)
    {
        if (!settings.UseDevice) return null;
        if (!Guid.TryParse(settings.DeviceKeyId, out Guid id)) throw new OsKeyringException(OsKeyringStatus.InvalidRequest);
        OsKeyringResult result = await keyring.LookupAsync(id, OsKeyringPurpose.NativeRecipient, token).ConfigureAwait(continueOnCapturedContext: true);
        if (result.Status == OsKeyringStatus.Success && result.Lease is not null) return result;
        OsKeyringStatus status = result.Status;
        result.Dispose();
        throw new OsKeyringException(status);
    }

    internal static byte[] Encode(string value)
    {
        if (value.Length > ProfileContainerPolicy.MaximumPassphraseUtf8Bytes)
            throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
        try { return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetBytes(value); }
        catch (EncoderFallbackException) { throw new ProfileException(ProfileFailureCode.InvalidPassphrase); }
    }

    private static void Report(IProfileSaveSettings settings, ProtectedArtifactBundleResult result) =>
        settings.Status = "profile-publication:" + result.CompletionCode + ":cleanup=" + result.CleanupFailed + ":" +
            string.Join(",", result.Outcomes.Select(outcome => outcome.Result?.ToString() ?? (outcome.IsUnknown ? "unknown" : "unattempted")));
}
