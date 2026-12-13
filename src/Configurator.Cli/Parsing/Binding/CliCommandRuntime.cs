using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Binding;

internal sealed class CliCommandRuntime(CliExecution execution, CliPreflight preflight)
{
    internal CliCommandResult? Result { get; private set; }
    internal CliReceiptContext Receipt { get; private set; } = preflight.Route;
    internal bool ArtifactOnStdout { get; private set; }

    internal async Task<int> ExecuteAsync<TSettings>(string family, string operation, TSettings settings,
        IRemainingArguments remaining, Func<TSettings, CliExecution, CancellationToken, Task<CliCommandResult>> execute,
        bool supportsPaging, CancellationToken cancellationToken) where TSettings : CliCommandSettings
    {
        settings.Machine |= preflight.Machine;
        string? error = remaining.Raw.Count > 0 || remaining.Parsed.Count > 0 ? "arguments-invalid" : settings.ValidateInput();
        if (error is null)
        {
            Receipt = CliReceiptBinding.Bind(family: family, operation: operation, settings);
            ArtifactOnStdout = settings is ICliOutputSettings { Output: "-" };
            if (Receipt.HasPaging && !supportsPaging) error = "detail-read-only-required";
            else if (settings is IEnvSchemaLocalSettings { SourceFormat: not null } local && !CliLocalBinding.IsValid(local))
                error = "local-input-selection";
        }
        if (error is not null) Result = CliResults.Failure(CliExitCode.Usage, error);
        else
        {
            cancellationToken.ThrowIfCancellationRequested();
            execution.Ledger.Bind(Receipt);
            Result = await execute(settings, execution, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        return (int)Result.Exit;
    }
}
