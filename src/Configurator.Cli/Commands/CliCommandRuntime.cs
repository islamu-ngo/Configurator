using Configurator.Cli.Commands;
using Spectre.Console.Cli;

namespace Configurator.Cli;

internal sealed class CliCommandRuntime(CliApplication application, CliInvocation invocation, CliOutcomeLedger ledger)
{
    internal CliCommandResult? Result { get; private set; }
    internal CliCommand? Command { get; private set; }
    internal async Task<int> ExecuteAsync(string family, string operation, ICliCommandSettings settings,
        IRemainingArguments remaining, CancellationToken cancellationToken)
    {
        if (settings is CliCommandSettings typed && invocation.Mode == CliMode.Machine)
            typed.Machine = true;
        CliCommand bound = settings.Bind(family: family, operation: operation, invocation.Mode);
        string? error = remaining.Raw.Count > 0 || remaining.Parsed.Count > 0 ? "arguments-invalid" : settings.ValidateInput();
        Command = error is null ? bound
            : new CliCommand { Family = family, Operation = operation, Machine = bound.Machine };
        Result = error is not null ? CliResults.Failure(CliExitCode.Usage, error)
            : await application.ExecuteAsync(Command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        return (int)Result.Exit;
    }
}
