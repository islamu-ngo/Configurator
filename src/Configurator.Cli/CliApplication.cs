using System.Text;
using System.Text.Json;
using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Cli.Resources;
using Configurator.Core;
using Configurator.Core.Definitions;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Configurator.Cli;


internal sealed class CliApplication
{
    private readonly Func<string, IProfileVaultStore> _profileStore;
    private readonly Func<IOsKeyringProvider> _profileKeyring;
    private readonly Func<bool> _isProtectedWriterAvailable;

    public CliApplication() : this(
        root => new LocalProfileVaultStore(root),
        () => new OsKeyringProvider(),
        () => new ProtectedArtifactWriter().IsAvailable)
    { }

    internal CliApplication(
        Func<string, IProfileVaultStore>? profileStore = null,
        Func<IOsKeyringProvider>? profileKeyring = null,
        Func<bool>? isProtectedWriterAvailable = null)
    {
        _profileStore = profileStore ?? (root => new LocalProfileVaultStore(root));
        _profileKeyring = profileKeyring ?? (() => new OsKeyringProvider());
        _isProtectedWriterAvailable = isProtectedWriterAvailable ?? (() => new ProtectedArtifactWriter().IsAvailable);
    }
    public Task<CliExitCode> RunAsync(CliInvocation invocation, CancellationToken cancellationToken = default) =>
        RunCoreAsync(invocation, null, cancellationToken);

    internal Task<CliExitCode> RejectArgumentsAsync(CliMode mode, CliIo io, CancellationToken cancellationToken) =>
        RunCoreAsync(new CliInvocation([], mode, io), "argument-shape-invalid", cancellationToken);

    private async Task<CliExitCode> RunCoreAsync(CliInvocation invocation, string? argumentError,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        using var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(text)
        });
        var command = new CliCommand
        {
            Family = "doctor",
            Operation = "doctor",
            Machine = invocation.Mode == CliMode.Machine
        };
        CliCommandResult result;
        var ledger = new CliOutcomeLedger();
        try
        {
            CliPreflight preflight = CliArgumentPreflight.Inspect(invocation);
            command = preflight.Command;
            cancellationToken.ThrowIfCancellationRequested();
            if (argumentError is not null || preflight.Error is not null)
                result = CliResults.Failure(CliExitCode.Usage, argumentError ?? preflight.Error!);
            else if (command.Version)
                result = CliDiscoveryHandlers.Version(_isProtectedWriterAvailable());
            else
                (command, result) = await RunSpectreAsync(preflight, invocation, console, ledger, cancellationToken)
                    .ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { result = Cancelled(); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Discard partial console output and map command or framework failures to the CLI's safe result contract.
            text.GetStringBuilder().Clear();
            result = MapFailure(exception);
        }
        if (result.Exit == CliExitCode.Success && cancellationToken.IsCancellationRequested) result = Cancelled();
        result = ledger.Preserve(result);
        if (result.Exit is not (CliExitCode.Cancelled or CliExitCode.Io or CliExitCode.Internal))
            result = CliMachineOutput.ValidateDetail(command, result);
        return await DeliverAsync(invocation, command, result, text, console).ConfigureAwait(continueOnCapturedContext: false);
    }

    private async Task<(CliCommand Command, CliCommandResult Result)> RunSpectreAsync(CliPreflight preflight,
        CliInvocation invocation, IAnsiConsole console, CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        var runtime = new CliCommandRuntime(this, invocation, ledger);
        CliHelpProvider? helpProvider = preflight.Command.Machine ? new() : null;
        int exit = await CliCommandRegistry.Create(runtime, console, helpProvider)
            .RunAsync(preflight.Arguments, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        CliCommand command = runtime.Command ?? preflight.Command;
        CliCommandResult result = helpProvider?.View is { } help ? CliResults.Success() with { Help = help }
            : command.Help && command.Machine ? CliResults.Failure(CliExitCode.Internal, "help-unavailable")
            : runtime.Result ?? (exit == (int)CliExitCode.Cancelled
                ? Cancelled() : CliResults.Success() with { Exit = (CliExitCode)exit });
        return (command, result);
    }

    private static async Task<CliExitCode> DeliverAsync(CliInvocation invocation, CliCommand command,
        CliCommandResult result, StringWriter text, IAnsiConsole console)
    {
        using var delivery = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            // No operation is inside this delivery boundary: once a write starts, never emit a replacement receipt.
            if (command.Machine)
                await invocation.Io.Output.WriteAsync("-", CliMachineOutput.Serialize(command, result, invocation.Io.MaximumOutputBytes),
                    invocation.Io.MaximumOutputBytes, delivery.Token).ConfigureAwait(continueOnCapturedContext: false);
            else if (result.Exit == CliExitCode.Success && result.RawTextOutput is { } rawText)
            {
                byte[] rawBytes = Encoding.UTF8.GetBytes(rawText);
                await invocation.Io.Output.WriteAsync("-", rawBytes, invocation.Io.MaximumBytes, delivery.Token).ConfigureAwait(continueOnCapturedContext: false);
            }
            else
                await WriteTextAsync(invocation, command, result, text, console, delivery.Token)
                    .ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (Exception deliveryFailure) when (ExceptionPolicy.IsRecoverable(deliveryFailure))
        {
            // Containment reason: Turn a failure of either output transport into the I/O exit code after a best-effort diagnostic.
            try
            {
                await invocation.Io.Error.WriteAsync("-", "configurator: result delivery failed\n"u8.ToArray(),
                invocation.Io.MaximumOutputBytes, delivery.Token).ConfigureAwait(continueOnCapturedContext: false);
            }
            catch (Exception diagnosticFailure) when (ExceptionPolicy.IsRecoverable(diagnosticFailure))
            {
                // Containment reason: Keep a broken diagnostic stream from replacing the delivery failure's I/O exit code.
            }
            return CliExitCode.Io;
        }
        return result.Exit;
    }

    private static async Task WriteTextAsync(CliInvocation invocation, CliCommand command, CliCommandResult result,
        StringWriter text, IAnsiConsole console, CancellationToken cancellationToken)
    {
        if (text.GetStringBuilder().Length == 0) CliHumanOutput.Render(console, result, invocation.Culture);
        else if (command is { Family: "definition", Operation: "init", Help: true })
            console.Write(new Text(CliStrings.Get("EnvSchemaInitHelp", invocation.Culture) + "\n"));
        byte[] bytes = Encoding.UTF8.GetBytes(text.ToString());
        ICliWriter writer = command.Output == "-" || result.Exit != CliExitCode.Success
            ? invocation.Io.Error : invocation.Io.Output;
        if (bytes.Length > 0)
            await writer.WriteAsync("-", bytes, invocation.Io.MaximumOutputBytes, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
    }

    internal async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((command.Detail is not null || command.Offset != 0 || command.Limit != 16 || command.ExpectedDetailDigest is not null)
                && !(command.Family == "definition" && command.Operation is "check" or "lint" or "inspect" or "describe"
                    || command.Family == "artifact" && command.Operation is "validate" or "check-existing" or "compare" or "bundle-check"))
                return CliResults.Failure(CliExitCode.Usage, "detail-read-only-required");
            return command.Family switch
            {
                "info" => CliDiscoveryHandlers.Info(_isProtectedWriterAvailable()),
                "schema" => await CliDiscoveryHandlers.SchemaAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
                "catalogue" => await CliCatalogueEnvironmentHandlers.CatalogueAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
                "artifact" => await CliArtifactHandlers.ExecuteAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
                "definition" => await CliDefinitionHandlers.ExecuteAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
                "secret" => await CliSecretHandlers.ExecuteAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
                "profile" => await CliProfileHandlers.ExecuteAsync(command, invocation, ledger,
                    _profileStore, _profileKeyring, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
                "doctor" => CliDiscoveryHandlers.Doctor(command, _isProtectedWriterAvailable()),
                _ => CliResults.Failure(CliExitCode.Usage, "command-unknown")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return Cancelled(); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Translate handler exceptions so machine and human output share the same safe error codes.
            return MapFailure(exception);
        }
    }

    private static CliCommandResult Cancelled() => CliResults.Failure(CliExitCode.Cancelled, "cancelled")
        with
    { Completion = "cancelled" };

    private static CliCommandResult MapFailure(Exception exception) => exception switch
    {
        CommandParseException => CliResults.Failure(CliExitCode.Usage, "arguments-invalid"),
        DefinitionException => CliResults.Failure(CliExitCode.Data, code: "definition-or-answer-invalid", path: "/input"),
        JsonException => CliResults.Failure(CliExitCode.Data, code: "input-document-invalid", path: "/input"),
        IOException or UnauthorizedAccessException => CliResults.Failure(CliExitCode.Io, "io-failed"),
        _ => CliResults.Failure(CliExitCode.Internal, "internal-failed")
    };
}

