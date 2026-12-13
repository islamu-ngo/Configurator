namespace Configurator.Cli.Execution.Requests;

internal sealed record ProfileInput
{
    internal string? Store { get; init; }
    internal string? Input { get; init; }
    internal Guid? ProfileId { get; init; }
    internal Guid? SnapshotId { get; init; }
    internal int RecipientIndex { get; init; }
    internal string? PassphraseInput { get; init; }
    internal bool Device { get; init; }
    internal bool Comparison { get; init; }
}

internal sealed record ProfileRecoveryRequest(ProfileInput Source, string RecoveryDigest, Guid? DeviceRecipientId);
internal sealed record ProfileResealRequest(string NewPassphraseInput, string PassphraseConfirmationInput);
internal sealed record ProfilePlanRequest(ProfileInput Source, string Definition, string? SourceDefinition, string? Baseline);
internal sealed record ProfileAdoption(string Artifact, string? Answers, string Output);
internal sealed record ProfileSaveRequest
{
    internal string? Store { get; init; }
    internal required string Definition { get; init; }
    internal required string Input { get; init; }
    internal required string ProfileMode { get; init; }
    internal string? Artifact { get; init; }
    internal string? Output { get; init; }
    internal string? EnvironmentContext { get; init; }
    internal string? PassphraseInput { get; init; }
    internal string? PassphraseConfirmationInput { get; init; }
    internal bool Device { get; init; }
    internal bool AcknowledgeDeviceOnly { get; init; }
}
