using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using static Configurator.Cli.CliProfileResults;

namespace Configurator.Cli;

internal static class CliProfileHandlers
{
    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, Func<string, IProfileVaultStore> stores, Func<IOsKeyringProvider> keyrings,
        CancellationToken token)
    {
        try
        {
            if (command.Operation == "save")
                return await CliProfilePersistence.SaveAsync(command, invocation, ledger, stores, keyrings, token).ConfigureAwait(continueOnCapturedContext: false);
            if (command.Operation == "list")
                return await ListAsync(command, stores(command.Store!), token).ConfigureAwait(continueOnCapturedContext: false);
            IProfileVaultStore? store = command.Store is null ? null : stores(command.Store);
            ProfileRevisionDescriptor? revision = store is null ? null : await CliProfileInput.ResolveAsync(store, command, token).ConfigureAwait(continueOnCapturedContext: false);
            if (command.Operation == "recovery-check")
                return await CheckRecoveryAsync(command, invocation, store!, revision!, token).ConfigureAwait(continueOnCapturedContext: false);
            if (command.Operation == "inspect" || command.Operation == "slots" && command.ProfileAction == "inspect")
                return await InspectAsync(command, invocation, store, revision, token).ConfigureAwait(continueOnCapturedContext: false);
            return await ExecuteWithDefinitionsAsync(command, invocation, ledger, store, revision, keyrings, token)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (ProfileException exception)
        {
            return CliResults.Failure(CliExitCode.Data, code: "profile-" + Token(exception.Code), path: "/input");
        }
        catch (ProfileRecoveryException exception)
        {
            return CliResults.Failure(CliExitCode.Blocked, "profile-recovery-" + Token(exception.Failure));
        }
        catch (ProfileVaultStoreException)
        {
            return CliResults.Failure(CliExitCode.Blocked, "profile-store-unavailable");
        }
        catch (OsKeyringException exception)
        {
            return CliResults.Failure(CliExitCode.Blocked, "profile-keyring-" + Token(exception.Status));
        }
    }

    private static async Task<CliCommandResult> ListAsync(CliCommand command, IProfileVaultStore store, CancellationToken token)
    {
        IReadOnlyList<ProfileRevisionDescriptor> revisions = await store.ListAsync(token).ConfigureAwait(continueOnCapturedContext: false);
        ProfileRevisionDescriptor[] ordered = revisions.OrderBy(item => item.ProfileId)
            .ThenBy(item => item.SnapshotId).ThenBy(item => item.Kind).ToArray();
        ProfileRevisionDescriptor[] page = ordered.Skip(command.ProfileListOffset).Take(command.ProfileListLimit).ToArray();
        CliCommandResult result = CliResults.Success() with
        {
            Artifacts = page.Select(item => Receipt(profileId: item.ProfileId, snapshotId: item.SnapshotId, item.Kind, intent: "input", status: "none")).ToArray(),
            Diagnostics = page.Select(item => Info(code: item.Kind == ProfileFileKind.Encrypted
                ? "profile-encrypted-discovery-unverified" : "profile-comparison-discovery-unverified",
                path: $"/profiles/{item.ProfileId:N}/snapshots/{item.SnapshotId:N}")).ToArray()
        };
        return ordered.Length > command.ProfileListOffset + command.ProfileListLimit
            ? result with { Diagnostics = [.. result.Diagnostics, Info("profile-list-more")] } : result;
    }

    private static async Task<CliCommandResult> CheckRecoveryAsync(CliCommand command, CliInvocation invocation,
        IProfileVaultStore store, ProfileRevisionDescriptor revision, CancellationToken token)
    {
        using CliInputBuffer credential = await CliProfileInput.CredentialAsync(command.PassphraseInput!, invocation, creating: false, token).ConfigureAwait(continueOnCapturedContext: false);
        var reference = new ProfileRecoveryReference(profileId: revision.ProfileId, snapshotId: revision.SnapshotId,
            ArtifactDigest.Parse(command.RecoveryDigest!), command.DeviceRecipientId, portableRecoveryConfigured: true);
        ProfileRecoveryResult verified = await ProfileRecoveryVerifier.VerifyAsync(store, revision,
            reference, command.RecipientIndex, credential.Bytes, token).ConfigureAwait(continueOnCapturedContext: false);
        return verified.State == ProfileRecoveryState.VerifiedForSnapshot && verified.Failure == ProfileRecoveryFailure.None
            ? Status("profile-recovery-verified-for-snapshot")
            : CliResults.Failure(CliExitCode.Blocked, "profile-recovery-" + Token(verified.Failure));
    }

    private static async Task<CliCommandResult> InspectAsync(CliCommand command, CliInvocation invocation,
        IProfileVaultStore? store, ProfileRevisionDescriptor? revision, CancellationToken token)
    {
        if (command.PassphraseInput is not null || command.Device)
            return CliResults.Failure(CliExitCode.Usage, "profile-credentials-inapplicable");
        using CliInputBuffer bytes = await CliProfileInput.ReadProfileAsync(command, invocation, store, revision, token).ConfigureAwait(continueOnCapturedContext: false);
        int recipients = ProfileContainerPolicy.Admit(bytes.Bytes);
        return Status("profile-container-unverified") with
        {
            Diagnostics = [Info("profile-container-unverified"), .. Policy(),
                .. Enumerable.Range(start: 0, count: recipients).Select(index =>
                    Info(code: "profile-recipient-unverified", path: "/recipients/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)))]
        };
    }

    private static async Task<CliCommandResult> ExecuteWithDefinitionsAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, IProfileVaultStore? store, ProfileRevisionDescriptor? revision,
        Func<IOsKeyringProvider> keyrings, CancellationToken token)
    {
        Definition? target = command.Definition is null ? null
            : await CliIoOperations.DefinitionAsync(invocation, command.Definition, token).ConfigureAwait(continueOnCapturedContext: false);
        Definition? source = command.SourceDefinition is null ? null
            : await CliIoOperations.DefinitionAsync(invocation, command.SourceDefinition, token).ConfigureAwait(continueOnCapturedContext: false);
        if (command.ProfileMode == "compare-only")
        {
            using CliInputBuffer bytes = await CliProfileInput.ReadProfileAsync(command, invocation, store, revision, token).ConfigureAwait(continueOnCapturedContext: false);
            CompareBaselineSnapshot baseline = CompareBaselineCodec.ParseJson(bytes.Bytes);
            if (command.Baseline is not null)
            {
                using CliInputBuffer before = await CliIoOperations.ReadAsync(invocation, command.Baseline, token).ConfigureAwait(continueOnCapturedContext: false);
                return PlanResult(ProfileUpgradePlanner.Compare(before: CompareBaselineCodec.ParseJson(before.Bytes),
                    after: baseline, source, target!, ""));
            }
            return PlanResult(ProfileUpgradePlanner.Plan(baseline, target!, source));
        }
        using var codec = new NativeProfileContainerCodec();
        using UnlockedProfile profile = await CliProfileInput.OpenAsync(command, invocation, codec, store, revision, keyrings, token).ConfigureAwait(continueOnCapturedContext: false);
        if (command.Operation == "unlock")
            return Status("profile-unlocked-status-only") with { Diagnostics = [Info("profile-unlocked-status-only"), .. Policy()] };
        if (command.Operation == "slots")
            return await CliProfilePersistence.ResealAsync(command, invocation, ledger, store!, profile, codec, token)
                .ConfigureAwait(continueOnCapturedContext: false);
        return await PlanOrAdoptAsync(command, invocation, ledger, profile, source, target!, token)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> PlanOrAdoptAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, UnlockedProfile profile, Definition? source, Definition target, CancellationToken token)
    {
        // A supplied baseline's source evidence belongs to that baseline, independently of this profile.
        if (command.Operation is "diff" or "upgrade-plan" && command.Baseline is not null)
        {
            using CliInputBuffer before = await CliIoOperations.ReadAsync(invocation, command.Baseline, token).ConfigureAwait(continueOnCapturedContext: false);
            return PlanResult(ProfileUpgradePlanner.Compare(before: CompareBaselineCodec.ParseJson(before.Bytes),
                after: CompareBaselineCodec.Create(profile), source: source, target: target, ""));
        }
        // Core owns embedded historical admission and its joint binding with the target.
        // Independently supplied evidence is optional, but must match when present.
        if (source is not null)
        {
            if (source.FamilyId != profile.FamilyId || source.Revision != profile.DefinitionRevision
                || source.Digest != profile.DefinitionDigest)
                return CliResults.Failure(CliExitCode.Blocked, "profile-source-definition-mismatch");
            _ = new DefinitionRegistry([source, target]);
        }
        if (command.Operation is "diff" or "upgrade-plan")
            return PlanResult(ProfileUpgradePlanner.Plan(profile, target));
        if (command.Operation == "adopt")
            return await AdoptAsync(command, invocation, ledger, profile, target, token).ConfigureAwait(continueOnCapturedContext: false);
        return CliResults.Failure(CliExitCode.Usage, "operation-unknown");
    }

    private static async Task<CliCommandResult> AdoptAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, UnlockedProfile profile, Definition target, CancellationToken token)
    {
        if (await invocation.Io.Output.CheckArtifactDestinationAsync(command.Output!, token).ConfigureAwait(continueOnCapturedContext: false) is not null)
            return CliResults.Failure(CliExitCode.Blocked, code: "profile-output-unavailable", path: "/output");
        AnswerSnapshot replacements = command.Answers is null
            ? AnswerSnapshotCodec.ParseJson("""{"answerContractVersion":"0.0.1","values":{},"omitted":[]}"""u8.ToArray(), 0)
            : await CliIoOperations.AnswersAsync(invocation, path: command.Answers, revision: "0", token).ConfigureAwait(continueOnCapturedContext: false);
        using var input = new ProfileCompositionInput(profile, target, replacements);
        ProfileArtifactResult composed = ProfileArtifactComposer.Compose(input, command.Artifact!, token);
        if (!composed.Succeeded)
            return CliResults.Failure(CliExitCode.Validation, code: "profile-adoption-revalidation-required", path: "/input");
        using ProfileArtifact artifact = composed.Artifact!;
        var receipt = new CliMachineArtifact
        {
            Kind = "definition-artifact",
            MediaType = artifact.MediaType,
            Sensitivity = "restricted",
            PathIntent = "output",
            WriteStatus = "not-attempted",
            Id = artifact.ArtifactId
        };
        CliCommandResult planned = CliResults.Success([receipt]) with { DefinitionDigest = target.Digest.Value };
        ledger.Plan(invocation, command, planned);
        CliPublicationResult? publication = null;
        await artifact.WriteToNativeSaveAsync(async (bytes, cancellation) =>
        {
            ledger.BeginPublication();
            publication = await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.Configuration,
                bytes, invocation.Io.MaximumBytes, cancellation).ConfigureAwait(continueOnCapturedContext: false);
            foreach (CliPublicationOutcome outcome in publication.Outcomes) ledger.Record(artifact.ArtifactId, outcome);
        }, token).ConfigureAwait(continueOnCapturedContext: false);
        return ledger.Apply(publication!, planned, blockedRejections: true);
    }
}
