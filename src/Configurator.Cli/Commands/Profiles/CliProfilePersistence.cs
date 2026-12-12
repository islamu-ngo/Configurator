using System.Security.Cryptography;
using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using static Configurator.Cli.CliProfileResults;

namespace Configurator.Cli;

internal static class CliProfilePersistence
{
    internal static async Task<CliCommandResult> SaveAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, Func<string, IProfileVaultStore> stores, Func<IOsKeyringProvider> keyrings,
        CancellationToken token)
    {
        if (command.ProfileMode == "unencrypted-target")
        {
            // The ordinary target mode uses ordinary answers, never a blind retained profile.
            return await CliArtifactHandlers.ExecuteAsync(command with
            { Family = "artifact", Operation = "create" }, invocation, ledger, token).ConfigureAwait(continueOnCapturedContext: false);
        }
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, token).ConfigureAwait(continueOnCapturedContext: false);
        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation, command.Input!, "0", token).ConfigureAwait(continueOnCapturedContext: false);
        Guid profileId = Guid.NewGuid();
        Guid snapshotId = Guid.NewGuid();
        IProfileVaultStore store = stores(command.Store!);
        if (command.ProfileMode == "compare-only")
        {
            byte[] baseline = CompareBaselineCodec.Serialize(CompareBaselineCodec.Create(definition, answers,
                profileId: profileId, snapshotId: snapshotId, command.EnvironmentContext ?? ""));
            try
            {
                return await PublishAsync(command, invocation, ledger, store, profileId: profileId, snapshotId: snapshotId,
                    ProfileFileKind.Comparison, baseline, null, token).ConfigureAwait(continueOnCapturedContext: false);
            }
            finally { CryptographicOperations.ZeroMemory(baseline); }
        }
        ProfileProtectionMode mode = command.ProfileMode == "import-upgrade-only"
            ? ProfileProtectionMode.ImportUpgradeOnly : ProfileProtectionMode.InspectableEncrypted;
        byte[] payload = ProfilePayloadCodec.Serialize(definition, answers, mode, profileId: profileId, snapshotId: snapshotId,
            "local", command.EnvironmentContext!);
        try
        {
            using UnlockedProfile profile = ProfilePayloadCodec.Admit(payload);
            return await SealAndPublishAsync(command, invocation, ledger, store, profile, keyrings, token)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    private static async Task<CliCommandResult> SealAndPublishAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, IProfileVaultStore store, UnlockedProfile profile, Func<IOsKeyringProvider> keyrings,
        CancellationToken token)
    {
        using CliInputBuffer? credential = command.PassphraseInput is null ? null
            : await CliProfileInput.CredentialAsync(command.PassphraseInput, invocation, creating: true, token).ConfigureAwait(continueOnCapturedContext: false);
        using CliInputBuffer? confirmation = command.PassphraseConfirmationInput is null ? null
            : await CliProfileInput.CredentialAsync(command.PassphraseConfirmationInput, invocation, creating: false, token).ConfigureAwait(continueOnCapturedContext: false);
        if (credential is not null && !CryptographicOperations.FixedTimeEquals(left: credential.Bytes.Span, right: confirmation!.Bytes.Span))
            return CliResults.Failure(CliExitCode.Data, "passphrase-confirmation-mismatch");
        using OsKeyringResult? device = command.Device
            ? await keyrings().CreateAsync(OsKeyringPurpose.NativeRecipient, token).ConfigureAwait(continueOnCapturedContext: false) : null;
        if (CheckDevice(device) is { } failure) return failure;
        using var codec = new NativeProfileContainerCodec(device?.Lease);
        using ProfileSealedSnapshot sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec,
            credential is null ? [] : [credential.Bytes],
            command.AcknowledgeDeviceOnly ? profile.ProfileId : null, token).ConfigureAwait(continueOnCapturedContext: false);
        return await PublishSnapshotAsync(command, invocation, ledger, store, sealedProfile, token).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static CliCommandResult? CheckDevice(OsKeyringResult? device) =>
        device is not null && (device.Status != OsKeyringStatus.Success || device.Lease is null)
            ? CliResults.Failure(CliExitCode.Blocked, "profile-keyring-" + Token(device.Status)) : null;

    internal static async Task<CliCommandResult> ResealAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, IProfileVaultStore store, UnlockedProfile profile, NativeProfileContainerCodec codec,
        CancellationToken token)
    {
        using CliInputBuffer newCredential = await CliProfileInput.CredentialAsync(command.NewPassphraseInput!, invocation, creating: true, token).ConfigureAwait(continueOnCapturedContext: false);
        using CliInputBuffer confirmation = await CliProfileInput.CredentialAsync(command.PassphraseConfirmationInput!, invocation, creating: false, token).ConfigureAwait(continueOnCapturedContext: false);
        if (!CryptographicOperations.FixedTimeEquals(left: newCredential.Bytes.Span, right: confirmation.Bytes.Span))
            return CliResults.Failure(CliExitCode.Data, "passphrase-confirmation-mismatch");
        using ProfileSealedSnapshot resealed = await ProfileRecipientLifecycle.ResealAsync(profile, Guid.NewGuid(),
            codec, [newCredential.Bytes], cancellationToken: token).ConfigureAwait(continueOnCapturedContext: false);
        return await PublishSnapshotAsync(command, invocation, ledger, store, resealed, token).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> PublishSnapshotAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, IProfileVaultStore store, ProfileSealedSnapshot snapshot, CancellationToken token)
    {
        byte[] bytes = snapshot.CopyContainer();
        try
        {
            return await PublishAsync(command, invocation, ledger, store, profileId: snapshot.Reference.ProfileId,
                snapshotId: snapshot.Reference.SnapshotId, ProfileFileKind.Encrypted, bytes, snapshot.Reference, token).ConfigureAwait(continueOnCapturedContext: false);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static async Task<CliCommandResult> PublishAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, IProfileVaultStore store, Guid profileId, Guid snapshotId, ProfileFileKind kind,
        ReadOnlyMemory<byte> bytes, ProfileRecoveryReference? reference, CancellationToken token)
    {
        CliMachineArtifact receipt = Receipt(profileId: profileId, snapshotId: snapshotId, kind, intent: "output", status: "not-attempted") with
        { Digest = ArtifactDigest.Compute(bytes.Span).Value };
        CliCommandResult planned = CliResults.Success([receipt]) with
        {
            Readiness = new("unassessed", missingKeys: [], blockedKeys: []),
            Diagnostics = [Info(code: "profile-snapshot", path: $"/profiles/{profileId:N}/snapshots/{snapshotId:N}"),
                Info(code: "profile-ciphertext-digest", path: $"/digest/{receipt.Digest}"),
                .. reference is null ? new[] { Info("profile-comparison-not-restorable") }
                : [Info(reference.State == ProfileRecoveryState.DeviceBoundOnly
                    ? "profile-device-bound-only" : "profile-recovery-configured-unverified"), .. Policy(),
                    .. reference.DeviceRecipientId is { } deviceId
                        ? new[] { Info(code: "profile-device-recipient", path: $"/deviceRecipient/{deviceId:N}") } : []]]
        };
        ledger.Plan(invocation, command, planned);
        ledger.BeginPublication();
        ProtectedArtifactBundleResult saved = await store.SaveAsync(profileId: profileId, snapshotId: snapshotId, kind, bytes, token).ConfigureAwait(continueOnCapturedContext: false);
        var publication = new CliPublicationResult(saved.Outcomes.Select(outcome => new CliPublicationOutcome(outcome.Result)).ToArray(),
            CleanupFailed: saved.CleanupFailed, Cancelled: saved.CompletionCode == ProtectedArtifactBundleCompletionCode.Cancelled);
        return ledger.Apply(publication, planned, blockedRejections: true);
    }
}
