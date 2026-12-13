using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using static Configurator.Cli.Execution.Handlers.CliProfileResults;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliProfileHandlers
{
    internal static async Task<CliCommandResult> RunAsync(Func<Task<CliCommandResult>> execute)
    {
        try { return await execute().ConfigureAwait(continueOnCapturedContext: false); }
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

    internal static async Task<CliCommandResult> ListAsync(int offset, int limit, IProfileVaultStore store, CancellationToken token)
    {
        IReadOnlyList<ProfileRevisionDescriptor> revisions = await store.ListAsync(token).ConfigureAwait(continueOnCapturedContext: false);
        ProfileRevisionDescriptor[] ordered = revisions.OrderBy(item => item.ProfileId)
            .ThenBy(item => item.SnapshotId).ThenBy(item => item.Kind).ToArray();
        ProfileRevisionDescriptor[] page = ordered.Skip(offset).Take(limit).ToArray();
        CliCommandResult result = CliResults.Success() with
        {
            Artifacts = page.Select(item => Receipt(profileId: item.ProfileId, snapshotId: item.SnapshotId, item.Kind, intent: "input", status: "none")).ToArray(),
            Diagnostics = page.Select(item => Info(code: item.Kind == ProfileFileKind.Encrypted
                ? "profile-encrypted-discovery-unverified" : "profile-comparison-discovery-unverified",
                path: $"/profiles/{item.ProfileId:N}/snapshots/{item.SnapshotId:N}")).ToArray()
        };
        return ordered.Length > offset + limit
            ? result with { Diagnostics = [.. result.Diagnostics, Info("profile-list-more")] } : result;
    }

    internal static async Task<CliCommandResult> CheckRecoveryAsync(ProfileRecoveryRequest command, CliExecution invocation, CancellationToken token)
    {
        IProfileVaultStore store = invocation.ProfileStore(command.Source.Store!);
        ProfileRevisionDescriptor revision = await CliProfileInput.ResolveAsync(store, command.Source, token).ConfigureAwait(continueOnCapturedContext: false);
        using CliInputBuffer credential = await CliProfileInput.CredentialAsync(command.Source.PassphraseInput!, invocation, creating: false, token).ConfigureAwait(continueOnCapturedContext: false);
        var reference = new ProfileRecoveryReference(profileId: revision.ProfileId, snapshotId: revision.SnapshotId,
            ArtifactDigest.Parse(command.RecoveryDigest!), command.DeviceRecipientId, portableRecoveryConfigured: true);
        ProfileRecoveryResult verified = await ProfileRecoveryVerifier.VerifyAsync(store, revision,
            reference, command.Source.RecipientIndex, credential.Bytes, token).ConfigureAwait(continueOnCapturedContext: false);
        return verified.State == ProfileRecoveryState.VerifiedForSnapshot && verified.Failure == ProfileRecoveryFailure.None
            ? Status("profile-recovery-verified-for-snapshot")
            : CliResults.Failure(CliExitCode.Blocked, "profile-recovery-" + Token(verified.Failure));
    }

    internal static async Task<CliCommandResult> InspectAsync(ProfileInput command, CliExecution invocation, CancellationToken token)
    {
        var (store, revision) = await ResolveAsync(command, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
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

    private static async Task<(IProfileVaultStore? Store, ProfileRevisionDescriptor? Revision)> ResolveAsync(
        ProfileInput input, CliExecution execution, CancellationToken token)
    {
        if (input.Store is null) return (null, null);
        IProfileVaultStore store = execution.ProfileStore(input.Store);
        return (store, await CliProfileInput.ResolveAsync(store, input, token).ConfigureAwait(continueOnCapturedContext: false));
    }

    internal static async Task<CliCommandResult> UnlockAsync(ProfileInput input, CliExecution invocation,
        ProfileResealRequest? reseal, CancellationToken token)
    {
        var (store, revision) = await ResolveAsync(input, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        using var codec = new NativeProfileContainerCodec();
        using UnlockedProfile profile = await CliProfileInput.OpenAsync(input, invocation, codec, store, revision,
            invocation.ProfileKeyring, token).ConfigureAwait(continueOnCapturedContext: false);
        if (reseal is null)
            return Status("profile-unlocked-status-only") with { Diagnostics = [Info("profile-unlocked-status-only"), .. Policy()] };
        return await CliProfilePersistence.ResealAsync(reseal, invocation, invocation.Ledger, store!, profile, codec, token)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    internal static async Task<CliCommandResult> PlanAsync(ProfilePlanRequest command, CliExecution invocation,
        ProfileAdoption? adoption, CancellationToken token)
    {
        var (store, revision) = await ResolveAsync(command.Source, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        Definition target = await CliIoOperations.DefinitionAsync(invocation, command.Definition, token).ConfigureAwait(continueOnCapturedContext: false);
        Definition? source = command.SourceDefinition is null ? null
            : await CliIoOperations.DefinitionAsync(invocation, command.SourceDefinition, token).ConfigureAwait(continueOnCapturedContext: false);
        if (command.Source.Comparison)
        {
            using CliInputBuffer bytes = await CliProfileInput.ReadProfileAsync(command.Source, invocation, store, revision, token).ConfigureAwait(continueOnCapturedContext: false);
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
        using UnlockedProfile profile = await CliProfileInput.OpenAsync(command.Source, invocation, codec, store, revision,
            invocation.ProfileKeyring, token).ConfigureAwait(continueOnCapturedContext: false);
        // A supplied baseline owns its own source evidence.
        if (command.Baseline is not null)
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
        if (adoption is null) return PlanResult(ProfileUpgradePlanner.Plan(profile, target));
        return await AdoptAsync(adoption, invocation, invocation.Ledger, profile, target, token).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> AdoptAsync(ProfileAdoption command, CliExecution invocation,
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
        ledger.Plan(planned);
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
