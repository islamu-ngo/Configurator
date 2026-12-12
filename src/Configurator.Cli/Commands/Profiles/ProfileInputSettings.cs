using Configurator.Core.Profiles;
using Spectre.Console.Cli;

namespace Configurator.Cli.Commands;

internal class ProfileCredentialSettings : CliCommandSettings
{
    [CommandOption("--passphrase-stdin")]
    public bool PassphraseStdin { get; set; }
    [CommandOption("--passphrase-file <PATH>")]
    public string? PassphraseFile { get; set; }
    [CommandOption("--device")]
    public bool Device { get; set; }

    protected bool HasPassphrase => PassphraseStdin || PassphraseFile is not null;
    protected bool HasCredentials => Device || HasPassphrase;

    protected override string? ValidateValues() => base.ValidateValues()
        ?? ValidatePassphrase(PassphraseStdin, PassphraseFile);

    protected static string? ValidatePassphrase(bool stdin, string? file) =>
        stdin && file is not null ? "passphrase-input-conflict" :
        file is "" or "-" ? "passphrase-file-invalid" : null;

    protected static string? ValidateConfirmation(bool stdin, string? file) =>
        stdin && file is not null ? "passphrase-confirmation-conflict" :
        file is "" or "-" ? "passphrase-confirmation-file-invalid" : null;

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        { PassphraseInput = PassphraseStdin ? "-" : PassphraseFile, Device = Device };
}

internal class ProfileInputSettings : ProfileCredentialSettings
{
    [CommandOption("--store <PATH>")]
    public string? Store { get; set; }
    [CommandOption("--input <PATH>")]
    public string? Input { get; set; }
    [CommandOption("--profile-id <GUID>")]
    public Guid? ProfileId { get; set; }
    [CommandOption("--snapshot-id <GUID>")]
    public Guid? SnapshotId { get; set; }
    [CommandOption("--recipient <INDEX>")]
    public int RecipientIndex { get; set; }

    protected override string? ValidateRequired() => base.ValidateRequired()
        ?? (Input is null && Store is null ? "profile-input-required" : null);

    protected override string? ValidateValues() => base.ValidateValues()
        ?? ValidateSource()
        ?? ValidateIdentity()
        ?? (RecipientIndex is < 0 or >= ProfileContainerPolicy.MaximumRecipients ? "recipient-invalid" : null);

    private string? ValidateSource() =>
        Input is not null && Store is not null ? "profile-input-conflict" :
        Input is "" or "-" || Store is "" or "-" ? "profile-local-input-required" : null;

    private string? ValidateIdentity() =>
        Store is not null && (ProfileId is null || SnapshotId is null) ? "profile-identity-required" :
        ProfileId == Guid.Empty || SnapshotId == Guid.Empty ? "profile-identity-invalid" : null;

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        { Store = Store, Input = Input, ProfileId = ProfileId, SnapshotId = SnapshotId, RecipientIndex = RecipientIndex };
}

internal class ProfileUnlockSettings : ProfileInputSettings
{
    protected virtual bool RequiresUnlock => true;
    protected override string? ValidateValues() => base.ValidateValues()
        ?? (Device && HasPassphrase ? "passphrase-input-conflict" : null)
        ?? (RequiresUnlock && !HasCredentials ? "passphrase-input-required" : null)
        ?? (Device && Store is null ? "device-store-required" : null);
}

internal class ProfilePlanSettings : ProfileUnlockSettings
{
    [CommandOption("--comparison")]
    public bool Comparison { get; set; }
    [CommandOption("--definition <PATH>")]
    public string? Definition { get; set; }
    [CommandOption("--source-definition <PATH>")]
    public string? SourceDefinition { get; set; }
    [CommandOption("--baseline <PATH>")]
    public string? Baseline { get; set; }
    protected override bool RequiresUnlock => !Comparison;

    protected override string? ValidateRequired() => base.ValidateRequired()
        ?? (string.IsNullOrEmpty(Definition) ? "definition-required" : null);
    protected override string? ValidateValues() => base.ValidateValues()
        ?? (Comparison && HasCredentials ? "profile-credentials-inapplicable" : null)
        ?? (Baseline is "" or "-" ? "baseline-local-file-required" : null)
        ?? (Definition == "-" || SourceDefinition is "" or "-" ? "definition-local-file-required" : null);
    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        {
            Definition = Definition,
            SourceDefinition = SourceDefinition,
            Baseline = Baseline,
            ProfileMode = Comparison ? "compare-only" : null
        };
}

internal sealed class ProfileAdoptSettings : ProfilePlanSettings
{
    [CommandOption("--artifact <ID>")]
    public string? Artifact { get; set; }
    [CommandOption("--answers <PATH>")]
    public string? Answers { get; set; }
    [CommandOption("--output <PATH>")]
    public string? Output { get; set; }

    protected override string? ValidateRequired() => base.ValidateRequired()
        ?? (string.IsNullOrEmpty(Artifact) ? "artifact-required" : null)
        ?? (string.IsNullOrEmpty(Output) ? "output-required" : null);
    protected override string? ValidateValues()
    {
        if (base.ValidateValues() is { } error) return error;
        if (Comparison) return "comparison-not-restorable";
        if (Baseline is not null) return "baseline-inapplicable";
        if (Output == "-") return "restricted-stdout";
        if (!IsIdentifier(Artifact!)) return "artifact-invalid";
        return ValidateStdin(Answers, PassphraseStdin ? "-" : null);
    }
    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with { Artifact = Artifact, Answers = Answers, Output = Output };
}

internal sealed class ProfileRecoverySettings : ProfileUnlockSettings
{
    [CommandOption("--expected-digest <SHA256>")]
    public string? ExpectedDigest { get; set; }
    [CommandOption("--device-recipient-id <GUID>")]
    public Guid? DeviceRecipientId { get; set; }
    protected override string? ValidateRequired() => base.ValidateRequired()
        ?? (Store is null ? "recovery-store-required" : null)
        ?? (ExpectedDigest is null ? "recovery-reference-required" : null);
    protected override string? ValidateValues() => base.ValidateValues()
        ?? (Device ? "independent-recovery-required" : null)
        ?? (DeviceRecipientId == Guid.Empty ? "device-recipient-invalid" : null)
        ?? (!IsDigest(ExpectedDigest!) ? "recovery-digest-invalid" : null);
    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        { RecoveryDigest = ExpectedDigest, DeviceRecipientId = DeviceRecipientId };
}

internal sealed class ProfileListSettings : CliCommandSettings
{
    [CommandOption("--store <PATH>")]
    public string? Store { get; set; }
    [CommandOption("--offset <COUNT>")]
    public int Offset { get; set; }
    [CommandOption("--limit <COUNT>")]
    public int Limit { get; set; } = 16;
    protected override string? ValidateRequired() => string.IsNullOrEmpty(Store) ? "store-required" : null;
    protected override string? ValidateValues() => base.ValidateValues()
        ?? (Store == "-" ? "store-local-required" : null)
        ?? (Offset is < 0 or > 4096 || Limit is < 1 or > 32 ? "profile-page-invalid" : null);
    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        { Store = Store, ProfileListOffset = Offset, ProfileListLimit = Limit };
}
