using System.Text;
using System.Text.Json;
using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Cli.Rendering.Human;
using Configurator.Cli.Rendering.Machine;
using Configurator.Cli.Resources;
using Configurator.Core;
using Configurator.Core.Definitions;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Configurator.Cli.Hosting;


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

    private static IAnsiConsole CreateConsole(StringWriter text) =>
        AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(text)
        });

    private async Task<CliExitCode> RunCoreAsync(CliInvocation invocation, string? argumentError,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        using var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        IAnsiConsole console = CreateConsole(text);
        var preflight = new CliPreflight(new() { Family = "cli", Operation = "help" }, [], invocation.Mode == CliMode.Machine);
        CliCommandResult result;
        var ledger = new CliOutcomeLedger(invocation.Io.MaximumOutputBytes);
        CliCommandRuntime? runtime = null;
        try
        {
            preflight = CliArgumentPreflight.Inspect(invocation);
            cancellationToken.ThrowIfCancellationRequested();
            if (argumentError is not null || preflight.Error is not null)
                result = CliResults.Failure(CliExitCode.Usage, argumentError ?? preflight.Error!);
            else if (preflight.Version)
                result = CliDiscoveryHandlers.Version(_isProtectedWriterAvailable());
            else
            {
                var execution = new CliExecution
                {
                    Io = invocation.Io,
                    Ledger = ledger,
                    ProtectedWriteAvailable = _isProtectedWriterAvailable,
                    ProfileStore = _profileStore,
                    ProfileKeyring = _profileKeyring
                };
                runtime = new CliCommandRuntime(execution, preflight);
                result = await RunSpectreAsync(preflight, runtime, console, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            }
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
        CliReceiptContext receipt = runtime?.Receipt ?? preflight.Route;
        if (result.Exit is not (CliExitCode.Cancelled or CliExitCode.Io or CliExitCode.Internal))
            result = CliMachineOutput.ValidateDetail(receipt, result);
        return await DeliverAsync(invocation, preflight, runtime, receipt, result, text, console).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> RunSpectreAsync(CliPreflight preflight, CliCommandRuntime runtime,
        IAnsiConsole console, CancellationToken cancellationToken)
    {
        CliHelpProvider? helpProvider = preflight.Machine ? new() : null;
        int exit = await CliCommandRegistry.Create(runtime, console, helpProvider)
            .RunAsync(preflight.Arguments, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        CliCommandResult result = helpProvider?.View is { } help ? CliResults.Success() with { Help = help }
            : preflight.Help && preflight.Machine ? CliResults.Failure(CliExitCode.Internal, "help-unavailable")
            : runtime.Result ?? (exit == (int)CliExitCode.Cancelled
                ? Cancelled() : CliResults.Success() with { Exit = (CliExitCode)exit });
        return result;
    }

    private static async Task<CliExitCode> DeliverAsync(CliInvocation invocation, CliPreflight preflight, CliCommandRuntime? runtime, CliReceiptContext receipt,
        CliCommandResult result, StringWriter text, IAnsiConsole console)
    {
        using var delivery = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            // No operation is inside this delivery boundary: once a write starts, never emit a replacement receipt.
            if (preflight.Machine)
                await invocation.Io.Output.WriteAsync("-", CliMachineOutput.Serialize(receipt, result, invocation.Io.MaximumOutputBytes),
                    invocation.Io.MaximumOutputBytes, delivery.Token).ConfigureAwait(continueOnCapturedContext: false);
            else if (result.Exit == CliExitCode.Success && result.RawTextOutput is { } rawText)
            {
                byte[] rawBytes = Encoding.UTF8.GetBytes(rawText);
                await invocation.Io.Output.WriteAsync("-", rawBytes, invocation.Io.MaximumBytes, delivery.Token).ConfigureAwait(continueOnCapturedContext: false);
            }
            else
                await WriteTextAsync(invocation, preflight, runtime?.ArtifactOnStdout == true, result, text, console, delivery.Token)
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

    private static async Task WriteTextAsync(CliInvocation invocation, CliPreflight preflight, bool artifactOnStdout, CliCommandResult result,
        StringWriter text, IAnsiConsole console, CancellationToken cancellationToken)
    {
        if (text.GetStringBuilder().Length == 0) CliHumanOutput.Render(console, result, invocation.Culture);
        else if (preflight is { Route.Family: "definition", Route.Operation: "init", Help: true })
            console.Write(new Text(CliStrings.Get("EnvSchemaInitHelp", invocation.Culture) + "\n"));
        byte[] bytes = Encoding.UTF8.GetBytes(text.ToString());
        ICliWriter writer = artifactOnStdout || result.Exit != CliExitCode.Success
            ? invocation.Io.Error : invocation.Io.Output;
        if (bytes.Length > 0)
            await writer.WriteAsync("-", bytes, invocation.Io.MaximumOutputBytes, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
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

