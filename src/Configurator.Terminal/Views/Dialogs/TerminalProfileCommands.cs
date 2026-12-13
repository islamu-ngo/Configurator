namespace Configurator.Terminal.Views.Dialogs;

using System.Globalization;
using System.Security.Cryptography;
using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Profiles;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using global::Terminal.Gui.Views;

/// <summary>Executes profile commands with dialog-scoped revision selection and recovery receipts.</summary>
internal sealed class TerminalProfileCommands(
    TerminalProfileDialog inputs,
    DefinitionFormModel form,
    DefinitionProfileActions profiles,
    Func<string, IProfileVaultStore> stores,
    IOsKeyringProvider keyring,
    TerminalSecretBuffer passphrase,
    TerminalSecretBuffer confirmation)
{
    internal bool Device { get; set; }
    internal bool Acknowledged { get; set; }
    private IReadOnlyList<ProfileRevisionDescriptor> _revisions = [];
    internal ProfileRecoveryReference? RecoveryReference { get; private set; }
    internal ProtectedArtifactCommitResult? LastTargetReceipt { get; private set; }

    private IProfileVaultStore Store() => stores(inputs.StoreRoot.Text);
    private static int Index(TextField field) => int.TryParse(field.Text, NumberStyles.None,
        CultureInfo.InvariantCulture, out int index) && index >= 0 ? index
        : throw new ProfileException(ProfileFailureCode.InvalidPayload);
    private ProfileRevisionDescriptor Selected() => Index(inputs.Revision) < _revisions.Count
        ? _revisions[Index(inputs.Revision)] : throw new ProfileException(ProfileFailureCode.InvalidPayload);

    internal async Task<string> ListAsync(CancellationToken token)
    {
        _revisions = await Store().ListAsync(token).ConfigureAwait(continueOnCapturedContext: false);
        return string.Join(" | ", _revisions.Select((revision, index) =>
            $"{index}: {revision.ProfileId:N}/{revision.SnapshotId:N} {revision.Kind}"));
    }

    internal async Task<string> OpenAsync(CancellationToken token)
    {
        IProfileVaultStore store = Store();
        ProfileRevisionDescriptor revision = Selected();
        int recipient = Index(inputs.Recipient);
        bool device = Device;
        byte[] material = passphrase.Count == 0 ? [] : passphrase.CopyUtf8Bytes();
        try
        {
            using var codec = new NativeProfileContainerCodec();
            bool opened = await profiles.OpenAsync(async cancellation => device
                ? await codec.OpenNativeAsync(store, revision, recipient, keyring, cancellation).ConfigureAwait(continueOnCapturedContext: false)
                : await codec.OpenStoredAsync(store, revision, recipient, material, cancellation).ConfigureAwait(continueOnCapturedContext: false), token).ConfigureAwait(continueOnCapturedContext: false);
            return opened ? "Unlocked" : "Stale";
        }
        finally { CryptographicOperations.ZeroMemory(material); }
    }

    internal async Task<string> CompareAsync(CancellationToken token)
    {
        IProfileVaultStore store = Store();
        ProfileRevisionDescriptor revision = Selected();
        if (form.Profile is { } current && current.ProfileId == revision.ProfileId &&
            current.SnapshotId == revision.SnapshotId) return PlanSummary(current.Upgrade);
        if (revision.Kind == ProfileFileKind.Comparison)
        {
            byte[] bytes = await store.ReadAsync(revision, token).ConfigureAwait(continueOnCapturedContext: false);
            try
            {
                ProfileUpgradePlan plan = ProfileUpgradePlanner.Plan(CompareBaselineCodec.ParseJson(bytes), profiles.Target);
                return PlanSummary(plan);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        string result = await OpenAsync(token).ConfigureAwait(continueOnCapturedContext: false);
        return result == "Unlocked" && form.Profile is { } profile
            ? PlanSummary(profile.Upgrade) : result;
    }

    private static string PlanSummary(ProfileUpgradePlan plan) =>
        $"SchemaAvailable={plan.SourceSchemaAvailable}; SchemaChanges={plan.SchemaDeltas.Count}; " +
        string.Join(", ", plan.Fields.GroupBy(field => field.Eligibility).Select(group => $"{group.Key}={group.Count()}"));

    internal async Task<string> SaveAsync(ProfileProtectionMode mode, bool upgrade, CancellationToken token)
    {
        var request = new SaveRequest
        {
            Store = Store(),
            Revision = form.InputRevision,
            ProfileId = ResolveProfileId(upgrade),
            SnapshotId = Guid.NewGuid(),
            Mode = mode,
            Upgrade = upgrade
        };
        byte[] material = passphrase.Count == 0 ? [] : passphrase.CopyUtf8Bytes();
        try
        {
            string? error = ValidateProtection(material, upgrade);
            if (error is not null) return error;
            using OsKeyringResult? device = Device
                ? await keyring.CreateAsync(OsKeyringPurpose.NativeRecipient, token).ConfigureAwait(continueOnCapturedContext: false) : null;
            if (device is not null && (device.Status != OsKeyringStatus.Success || device.Lease is null))
                return device.Status.ToString();
            using var codec = new NativeProfileContainerCodec(device?.Lease);
            return await SealAndSaveAsync(request, codec, material, token).ConfigureAwait(continueOnCapturedContext: false);
        }
        finally { CryptographicOperations.ZeroMemory(material); }
    }

    private string? ValidateProtection(byte[] material, bool upgrade)
    {
        byte[] repeated = confirmation.Count == 0 ? [] : confirmation.CopyUtf8Bytes();
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(left: material, right: repeated))
                return "PassphraseConfirmationMismatch";
        }
        finally { CryptographicOperations.ZeroMemory(repeated); }
        if (material.Length != 0) ProfileContainerPolicy.ValidatePassphrase(material, creating: true);
        else if (!Device || !Acknowledged) return "DeviceBoundAcknowledgementRequired";
        // Inspectable saves never downgrade an existing blind owner through ordinary answers.
        return !upgrade && form.Profile is not null ? "UseUpgradeSnapshot" : null;
    }

    private Guid ResolveProfileId(bool upgrade) => upgrade
        ? form.Profile?.ProfileId ?? throw new ProfileException(ProfileFailureCode.InvalidPayload)
        : Guid.NewGuid();

    private sealed record SaveRequest
    {
        internal required IProfileVaultStore Store { get; init; }
        internal required long Revision { get; init; }
        internal required Guid ProfileId { get; init; }
        internal required Guid SnapshotId { get; init; }
        internal required ProfileProtectionMode Mode { get; init; }
        internal required bool Upgrade { get; init; }
    }

    private async Task<string> SealAndSaveAsync(SaveRequest request, NativeProfileContainerCodec codec,
        byte[] material, CancellationToken token)
    {
        Guid profileId = request.ProfileId;
        Guid snapshotId = request.SnapshotId;
        ReadOnlyMemory<byte>[] recipients = material.Length == 0 ? [] : [material];
        using ProfileSealedSnapshot? sealedProfile = request.Upgrade
            ? await form.SealProfileAsync(codec, snapshotId, recipients,
                Acknowledged ? profileId : null, token).ConfigureAwait(continueOnCapturedContext: false)
            : await SealNewAsync(codec, request.Mode, profileId: profileId, snapshotId: snapshotId, recipients, token).ConfigureAwait(continueOnCapturedContext: false);
        if (sealedProfile is null || form.InputRevision != request.Revision) return "Stale";
        byte[] bytes = sealedProfile.CopyContainer();
        try
        {
            ProtectedArtifactBundleResult saved = await request.Store.SaveAsync(profileId: profileId, snapshotId: snapshotId,
                ProfileFileKind.Encrypted, bytes, token).ConfigureAwait(continueOnCapturedContext: false);
            bool installed = saved.Outcomes.Any(outcome => outcome.Result?.InstallationEstablished == true);
            if (installed)
                RecoveryReference = sealedProfile.Reference;
            return Receipt(saved) + $"; Current={form.InputRevision == request.Revision}" +
                (installed && RecoveryReference is { } reference
                ? $" {reference.State}; Digest={reference.Digest.Value}; Device={reference.DeviceRecipientId:N}; Snapshot={snapshotId:N}" : "");
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private async ValueTask<ProfileSealedSnapshot> SealNewAsync(NativeProfileContainerCodec codec,
        ProfileProtectionMode mode, Guid profileId, Guid snapshotId,
        IReadOnlyList<ReadOnlyMemory<byte>> recipients, CancellationToken token)
    {
        byte[] payload = ProfilePayloadCodec.Serialize(profiles.Target, form.Snapshot(), mode,
            profileId: profileId, snapshotId: snapshotId, definitionSource: "local", environmentContext: "local");
        try
        {
            using UnlockedProfile profile = ProfilePayloadCodec.Admit(payload);
            return await ProfileRecipientLifecycle.SealAsync(profile, codec, recipients,
                Acknowledged ? profileId : null, token).ConfigureAwait(continueOnCapturedContext: false);
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    internal async Task<string> SaveComparisonAsync(CancellationToken token)
    {
        if (form.Profile is not null) return "UseUpgradeSnapshot";
        Guid profileId = Guid.NewGuid(), snapshotId = Guid.NewGuid();
        byte[] bytes = CompareBaselineCodec.Serialize(CompareBaselineCodec.Create(profiles.Target,
            form.Snapshot(), profileId: profileId, snapshotId: snapshotId, "local"));
        try { return Receipt(await Store().SaveAsync(profileId: profileId, snapshotId: snapshotId, ProfileFileKind.Comparison, bytes, token).ConfigureAwait(continueOnCapturedContext: false)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal async Task<string> CheckRecoveryAsync(CancellationToken token)
    {
        ProfileRevisionDescriptor revision = Selected();
        ProfileRecoveryReference reference = RecoveryReference is { } saved &&
            saved.ProfileId == revision.ProfileId && saved.SnapshotId == revision.SnapshotId ? saved
            : new(profileId: revision.ProfileId, snapshotId: revision.SnapshotId, ArtifactDigest.Parse(inputs.TrustedDigest.Text),
                string.IsNullOrWhiteSpace(inputs.DeviceId.Text) ? null : Guid.Parse(inputs.DeviceId.Text), portableRecoveryConfigured: true);
        byte[] material = passphrase.Count == 0 ? [] : passphrase.CopyUtf8Bytes();
        try
        {
            ProfileRecoveryResult result = await ProfileRecoveryVerifier.VerifyAsync(Store(), revision,
                reference, Index(inputs.Recipient), material, token).ConfigureAwait(continueOnCapturedContext: false);
            return $"{result.State}; {result.Failure}";
        }
        finally { CryptographicOperations.ZeroMemory(material); }
    }

    internal async Task<string> SaveHeldTargetAsync(CancellationToken token)
    {
        string artifact = inputs.ArtifactId.Text;
        string path = inputs.TargetPath.Text;
        if (!Path.IsPathFullyQualified(path)) return "InvalidRequest";
        IReadOnlyList<string> diagnostics = await form.PrepareProfileOutputAsync(artifact, token).ConfigureAwait(continueOnCapturedContext: false);
        if (diagnostics.Count != 0) return string.Join(", ", diagnostics);
        ProtectedArtifactPreparation? preparation = null;
        ProtectedArtifactCommitResult? receipt = null;
        try
        {
            bool current = await form.WriteProfileOutputToNativeSaveAsync(async (bytes, cancellation) =>
            {
                preparation = await new ProtectedArtifactWriter().PrepareAsync(ArtifactKind.Configuration,
                    path, bytes, cancellation).ConfigureAwait(continueOnCapturedContext: false);
                receipt = await preparation.CommitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: false);
                LastTargetReceipt = receipt;
            }, token).ConfigureAwait(continueOnCapturedContext: false);
            return $"{receipt}; Current={current}";
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception) && preparation?.EstablishedResult is not null)
        {
            // Containment reason: Keep the established target receipt even if the write subsequently throws.
            LastTargetReceipt = preparation.EstablishedResult;
            return $"{preparation.EstablishedResult}; CleanupFailed={preparation.CleanupFailed}";
        }
        finally { preparation?.Dispose(); }
    }

    private static string Receipt(ProtectedArtifactBundleResult result) =>
        $"{result}; " + string.Join("; ", result.Outcomes.Select(outcome => outcome.Result is { } receipt
            ? $"Status={receipt.Status}; Installed={receipt.InstallationEstablished}; Verified={receipt.VerificationSucceeded}; CleanupFailed={receipt.CleanupFailed}"
            : outcome.IsUnknown ? "Unknown" : "NotAttempted"));
}
