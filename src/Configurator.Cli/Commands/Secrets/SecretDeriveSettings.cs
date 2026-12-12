using Configurator.Core.Definitions;
using Spectre.Console.Cli;

namespace Configurator.Cli.Commands;

internal sealed class SecretDeriveSettings : SecretSettings
{
    [CommandOption("--secret-input-file <PATH>")]
    public string? SecretInputFile { get; set; }
    [CommandOption("--secret-input-stdin")]
    public bool SecretInputStdin { get; set; }

    protected override string? ValidateValues()
    {
        if (base.ValidateValues() is { } error) return error;
        if (SecretInputFile is null && !SecretInputStdin) return "secret-input-required";
        if (SecretInputFile is not null && SecretInputStdin) return "secret-input-conflict";
        if (SecretInputFile is "" or "-") return "secret-input-file-invalid";
        return Input == "-" && SecretInputStdin ? "stdin-conflict" : null;
    }

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with { SecretInput = SecretInputStdin ? "-" : SecretInputFile };
}
