using Spectre.Console.Cli;

namespace Configurator.Cli.Commands;

internal sealed class ProfileSlotsSettings : ProfileInputSettings
{
    [CommandOption("--action <ACTION>")]
    public string Action { get; set; } = "inspect";
    [CommandOption("--new-passphrase-stdin")]
    public bool NewPassphraseStdin { get; set; }
    [CommandOption("--new-passphrase-file <PATH>")]
    public string? NewPassphraseFile { get; set; }
    [CommandOption("--confirm-passphrase-stdin")]
    public bool ConfirmPassphraseStdin { get; set; }
    [CommandOption("--confirm-passphrase-file <PATH>")]
    public string? ConfirmPassphraseFile { get; set; }
    [CommandOption("--acknowledge-device-only")]
    public bool AcknowledgeDeviceOnly { get; set; }

    private bool HasNewPassphrase => NewPassphraseStdin || NewPassphraseFile is not null;
    private bool HasConfirmation => ConfirmPassphraseStdin || ConfirmPassphraseFile is not null;

    protected override string? ValidateValues()
    {
        if (base.ValidateValues() is { } error) return error;
        if (Action is not ("inspect" or "reseal")) return "profile-action-invalid";
        return ValidatePassphrase(NewPassphraseStdin, NewPassphraseFile)
            ?? ValidateConfirmation(ConfirmPassphraseStdin, ConfirmPassphraseFile)
            ?? ValidateStdin(PassphraseStdin ? "-" : null, NewPassphraseStdin ? "-" : null,
                ConfirmPassphraseStdin ? "-" : null)
            ?? ValidateAction();
    }

    private string? ValidateAction()
    {
        if (Action == "inspect")
            return HasCredentials || HasNewPassphrase || HasConfirmation ? "profile-credentials-inapplicable" : null;
        return ValidateReseal();
    }

    private string? ValidateReseal()
    {
        if (Store is null) return "profile-store-required";
        if (!HasCredentials) return "passphrase-input-required";
        if (Device && HasPassphrase) return "passphrase-input-conflict";
        if (!HasNewPassphrase) return "new-passphrase-input-required";
        return HasConfirmation ? null : "passphrase-confirmation-required";
    }

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        {
            ProfileAction = Action,
            NewPassphraseInput = NewPassphraseStdin ? "-" : NewPassphraseFile,
            AcknowledgeDeviceOnly = AcknowledgeDeviceOnly,
            PassphraseConfirmationInput = ConfirmPassphraseStdin ? "-" : ConfirmPassphraseFile
        };
}
