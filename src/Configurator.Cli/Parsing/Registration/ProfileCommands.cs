namespace Configurator.Cli.Parsing.Registration;

internal static class ProfileCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Family("profile",
        Operation<ProfileSaveSettings>("save", static (s, e, token) =>
            CliProfilePersistence.SaveAsync(s.Bind(), e, e.Ledger, e.ProfileStore, e.ProfileKeyring, token)),
        Operation<ProfileListSettings>("list", static (s, e, token) =>
            CliProfileHandlers.ListAsync(offset: s.Offset, limit: s.Limit, e.ProfileStore(s.Store!), token)),
        Operation<ProfileInputSettings>("inspect", static (s, e, token) => CliProfileHandlers.InspectAsync(Input(s), e, token)),
        Operation<ProfileUnlockSettings>("unlock", static (s, e, token) => CliProfileHandlers.UnlockAsync(Input(s), e, null, token)),
        Operation<ProfilePlanSettings>("diff", static (s, e, token) => CliProfileHandlers.PlanAsync(Plan(s), e, null, token)),
        Operation<ProfilePlanSettings>("upgrade-plan", static (s, e, token) => CliProfileHandlers.PlanAsync(Plan(s), e, null, token)),
        Operation<ProfileAdoptSettings>("adopt", static (s, e, token) => CliProfileHandlers.PlanAsync(Plan(s), e,
            new(Artifact: s.Artifact!, Answers: s.Answers, Output: s.Output!), token)),
        Operation<ProfileSlotsSettings>("slots", static (s, e, token) => s.Action == "inspect"
            ? CliProfileHandlers.InspectAsync(Input(s), e, token)
            : CliProfileHandlers.UnlockAsync(Input(s), e, new(
                NewPassphraseInput: s.NewPassphraseStdin ? "-" : s.NewPassphraseFile!,
                PassphraseConfirmationInput: s.ConfirmPassphraseStdin ? "-" : s.ConfirmPassphraseFile!), token)),
        Operation<ProfileRecoverySettings>("recovery-check", static (s, e, token) =>
            CliProfileHandlers.CheckRecoveryAsync(new(Input(s), s.ExpectedDigest!, s.DeviceRecipientId), e, token)));

    private static ProfileInput Input(ProfileInputSettings settings) =>
        new()
        {
            Store = settings.Store,
            Input = settings.Input,
            ProfileId = settings.ProfileId,
            SnapshotId = settings.SnapshotId,
            RecipientIndex = settings.RecipientIndex,
            PassphraseInput = settings.PassphraseStdin ? "-" : settings.PassphraseFile,
            Device = settings.Device,
            Comparison = settings is ProfilePlanSettings { Comparison: true }
        };

    private static ProfilePlanRequest Plan(ProfilePlanSettings settings) =>
        new(Input(settings), Definition: settings.Definition!, SourceDefinition: settings.SourceDefinition, Baseline: settings.Baseline);

    private static CliOperationDescriptor Operation<TSettings>(string name,
        Func<TSettings, CliExecution, CancellationToken, Task<CliCommandResult>> execute) where TSettings : CliCommandSettings =>
        CliCommandRegistry.Operation<TSettings>(name, (settings, execution, token) =>
            CliProfileHandlers.RunAsync(() => execute(settings, execution, token)));
}
