using Configurator.Core.Profiles;
using Spectre.Console.Cli;

namespace Configurator.Cli.Commands;

internal sealed class ProfileSaveSettings : ProfileCredentialSettings
{
    [CommandOption("--store <PATH>")]
    public string? Store { get; set; }
    [CommandOption("--definition <PATH>")]
    public string? Definition { get; set; }
    [CommandOption("--input <PATH>")]
    public string? Input { get; set; }
    [CommandOption("--mode <MODE>")]
    public string? Mode { get; set; }
    [CommandOption("--environment-context <CONTEXT>")]
    public string? EnvironmentContext { get; set; }
    [CommandOption("--confirm-passphrase-stdin")]
    public bool ConfirmPassphraseStdin { get; set; }
    [CommandOption("--confirm-passphrase-file <PATH>")]
    public string? ConfirmPassphraseFile { get; set; }
    [CommandOption("--artifact <ID>")]
    public string? Artifact { get; set; }
    [CommandOption("--output <PATH>")]
    public string? Output { get; set; }
    [CommandOption("--acknowledge-device-only")]
    public bool AcknowledgeDeviceOnly { get; set; }
    [CommandOption("--cipher <ID>")]
    public string? Cipher { get; set; }
    [CommandOption("--kdf <ID>")]
    public string? Kdf { get; set; }

    private bool RequiresEncryption => Mode is "import-upgrade-only" or "inspectable-encrypted";
    private bool HasConfirmation => ConfirmPassphraseStdin || ConfirmPassphraseFile is not null;

    protected override string? ValidateRequired()
    {
        if (base.ValidateRequired() is { } error) return error;
        if (string.IsNullOrEmpty(Definition)) return "definition-required";
        if (string.IsNullOrEmpty(Input)) return "input-required";
        if (string.IsNullOrEmpty(Mode)) return "profile-mode-required";
        if (RequiresEncryption && EnvironmentContext is null) return "environment-context-required";
        return ValidateDestination();
    }

    private string? ValidateDestination()
    {
        if (Mode != "unencrypted-target") return string.IsNullOrEmpty(Store) ? "store-required" : null;
        return string.IsNullOrEmpty(Artifact) || string.IsNullOrEmpty(Output) ? "restricted-target-required" : null;
    }

    protected override string? ValidateValues() => base.ValidateValues()
        ?? ValidatePolicy()
        ?? ValidatePaths()
        ?? ValidateConfirmation(ConfirmPassphraseStdin, ConfirmPassphraseFile)
        ?? ValidateStdin(Input, PassphraseStdin ? "-" : null, ConfirmPassphraseStdin ? "-" : null)
        ?? ValidateCredentials();

    private string? ValidatePolicy()
    {
        if (Cipher is not null && Cipher != ProfileContainerPolicy.ContentAlgorithm
            || Kdf is not null && Kdf != ProfileContainerPolicy.KeyAlgorithm) return "profile-policy-unsupported";
        if (!RequiresEncryption && Mode is not ("compare-only" or "unencrypted-target")) return "profile-mode-invalid";
        return EnvironmentContext is { Length: 0 or > 256 } ? "environment-context-invalid" : null;
    }

    private string? ValidatePaths()
    {
        if (Definition == "-" || Store == "-") return "profile-local-input-required";
        if (Output == "-") return "restricted-stdout";
        if (Mode != "unencrypted-target")
            return Output is not null || Artifact is not null ? "profile-target-inapplicable" : null;
        if (Store is not null) return "profile-store-inapplicable";
        return Artifact is not null && !IsIdentifier(Artifact) ? "artifact-invalid" : null;
    }

    private string? ValidateCredentials()
    {
        if (!RequiresEncryption && HasCredentials) return "profile-credentials-inapplicable";
        if (RequiresEncryption && !HasCredentials) return "passphrase-input-required";
        if (HasPassphrase != HasConfirmation)
            return HasPassphrase ? "passphrase-confirmation-required" : "passphrase-confirmation-inapplicable";
        return Device && !HasPassphrase && !AcknowledgeDeviceOnly ? "device-only-acknowledgement-required" : null;
    }

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        {
            Store = Store,
            Definition = Definition,
            Input = Input,
            ProfileMode = Mode,
            Artifact = Artifact,
            Output = Output,
            AcknowledgeDeviceOnly = AcknowledgeDeviceOnly,
            EnvironmentContext = EnvironmentContext,
            PassphraseConfirmationInput = ConfirmPassphraseStdin ? "-" : ConfirmPassphraseFile
        };
}
