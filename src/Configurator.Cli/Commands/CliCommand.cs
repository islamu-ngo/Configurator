using Configurator.Core.Definitions;

namespace Configurator.Cli;

internal sealed record CliCommand
{
    internal required string Family { get; init; }
    internal required string Operation { get; init; }
    internal required bool Machine { get; init; }
    internal bool DryRun { get; init; }
    internal bool Help { get; init; }
    internal string? Definition { get; init; }
    internal string? Artifact { get; init; }
    internal string? Input { get; init; }
    internal string? Baseline { get; init; }
    internal string? Output { get; init; }
    internal DefinitionFieldId? Key { get; init; }
    internal string? Format { get; init; }
    internal string? SourceFormat { get; init; }
    internal string InputRevision { get; init; } = "0";
    internal string? ExpectedRevision { get; init; }
    internal DefinitionFieldId? RevisionField { get; init; }
    internal string? Answers { get; init; }
    internal string[]? Artifacts { get; init; }
    internal string? Detail { get; init; }
    internal string? Tag { get; init; }
    internal int Offset { get; init; }
    internal int Limit { get; init; } = 16;
    internal string? ExpectedDetailDigest { get; init; }
    internal string? Source { get; init; }
    internal string? Root { get; init; }
    internal string? Against { get; init; }
    internal string? IdMap { get; init; }
    internal string? ProjectId { get; init; }
    internal string? ProjectName { get; init; }
    internal string? ApplicationVersion { get; init; }
    internal string? ForkFrom { get; init; }
    internal string? FromEnvExample { get; init; }
    internal string? FromSchema { get; init; }
    internal string? FromEnvSchema { get; init; }
    internal string? EnvironmentDialect { get; init; }
    internal string? OnUnsupported { get; init; }
    internal bool AcceptBoundedSemantics { get; init; }
    internal bool Quality { get; init; }
    internal bool Strict { get; init; }
    internal string SchemaKind { get; init; } = "authoring";
    internal string? Pointer { get; init; }
    internal string? SecretInput { get; init; }
    internal string? GeneratedPasswordOutput { get; init; }
    internal string? Store { get; init; }
    internal string? ProfileMode { get; init; }
    internal string? EnvironmentContext { get; init; }
    internal string? PassphraseConfirmationInput { get; init; }
    internal string? PassphraseInput { get; init; }
    internal bool Device { get; init; }
    internal bool AcknowledgeDeviceOnly { get; init; }
    internal Guid? ProfileId { get; init; }
    internal Guid? SnapshotId { get; init; }
    internal int RecipientIndex { get; init; }
    internal string? SourceDefinition { get; init; }
    internal string? RecoveryDigest { get; init; }
    internal Guid? DeviceRecipientId { get; init; }
    internal string ProfileAction { get; init; } = "inspect";
    internal string? NewPassphraseInput { get; init; }
    internal int ProfileListOffset { get; init; }
    internal int ProfileListLimit { get; init; } = 16;
    internal bool Version { get; init; }
    internal string[]? RequiredCapabilities { get; init; }
    internal bool Draft { get; init; }
    internal string? Fixtures { get; init; }
}

