namespace Configurator.Terminal.Hosting;

using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal static class TerminalProgram
{
    internal const string Usage = """
        configurator-terminal --definition <local.json|local.yaml>
        configurator-terminal --definition <local.env.schema> --format env-schema --dialect <compose|docker-run>
        configurator-terminal --registry <local-directory> --family <guid> [--app-version <version>]
        No answer values are accepted on the command line. Output is protected and create-only.
        """;

    internal static async Task<int> RunAsync(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments is ["--help"])
        {
            await Console.Out.WriteLineAsync(Usage).ConfigureAwait(continueOnCapturedContext: false);
            return 0;
        }
        if (!TerminalDefinitionSelection.TryParse(arguments, out var selection))
            return Fail(64, "terminal-definition-selection-required");
        if (Console.IsInputRedirected || Console.IsOutputRedirected || Console.IsErrorRedirected)
            return Fail(4, "interactive-terminal-required");
        using var cancellation = new CancellationTokenSource();
        try
        {
            using var session = new PresentationSession(new StrongReferenceMessenger());
            using var admission = selection!.EnvSchemaDialect is null ? null : new EnvSchemaWorkspaceAdmission();
            var (definition, schema) = await ReadSelectionAsync(selection, admission, cancellation).ConfigureAwait(continueOnCapturedContext: false);
            cancellation.Token.ThrowIfCancellationRequested();
            if (schema is not null)
            {
                return schema switch
                {
                    EnvSchemaWorkspaceOpened opened => new TerminalApplication(session, null, opened.Workspace).Run(),
                    EnvSchemaWorkspaceRefused refused =>
                        Fail(65, string.Join("\n", refused.DiagnosticCodes.DefaultIfEmpty("env-schema-refused"))),
                    _ => Fail(65, "env-schema-refused")
                };
            }
            return new TerminalApplication(session, definition).Run();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return 130; }
        catch (DefinitionException exception) { return Fail(65, exception.Code); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            // Containment reason: Translate terminal startup faults to a fixed diagnostic and exit code rather than emitting raw exceptions.
            return Fail(70, "terminal-start-failed");
        }
    }

    private static async Task<(Definition? Definition, EnvSchemaWorkspaceOutcome? Schema)> ReadSelectionAsync(
        TerminalDefinitionSelection selection, EnvSchemaWorkspaceAdmission? admission, CancellationTokenSource cancellation)
    {
        ConsoleCancelEventHandler cancel = (_, context) =>
        {
            context.Cancel = true;
            cancellation.Cancel();
        };
        // On Unix, Console.CancelKeyPress initializes the terminal before Terminal.Gui owns it.
        if (OperatingSystem.IsWindows()) Console.CancelKeyPress += cancel;
        try
        {
            using PosixSignalRegistration? interrupt = OperatingSystem.IsWindows() ? null
                : PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
                {
                    context.Cancel = true;
                    cancellation.Cancel();
                });
            return admission is null
                ? (await selection.LoadAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: false), null)
                : (null, await selection.OpenSchemaAsync(admission, cancellation.Token).ConfigureAwait(continueOnCapturedContext: false));
        }
        finally { if (OperatingSystem.IsWindows()) Console.CancelKeyPress -= cancel; }
    }

    private static int Fail(int exitCode, string diagnostic)
    {
        try { Console.Error.WriteLine(diagnostic); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Containment reason: Return the intended exit code even if the diagnostic stream is unavailable.
        }
        return exitCode;
    }
}
