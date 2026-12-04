namespace Configurator.Terminal;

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

    internal static int Run(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments is ["--help"])
        {
            Console.Out.WriteLine(Usage);
            return 0;
        }
        if (!TerminalDefinitionSelection.TryParse(arguments, out var selection))
            return Fail(64, "terminal-definition-selection-required");
        if (Console.IsInputRedirected || Console.IsOutputRedirected || Console.IsErrorRedirected)
            return Fail(4, "interactive-terminal-required");
        try
        {
            using var session = new PresentationSession(new StrongReferenceMessenger());
            if (selection!.EnvSchemaDialect is not null)
            {
                using var admission = new EnvSchemaWorkspaceAdmission();
                return selection.OpenSchema(admission) switch
                {
                    EnvSchemaWorkspaceOutcome.Opened opened => new TerminalApplication(session, null, opened.Workspace).Run(),
                    EnvSchemaWorkspaceOutcome.Refused refused =>
                        Fail(65, string.Join("\n", refused.DiagnosticCodes.DefaultIfEmpty("env-schema-refused"))),
                    _ => Fail(65, "env-schema-refused")
                };
            }
            Definition definition = selection.Load();
            return new TerminalApplication(session, definition).Run();
        }
        catch (DefinitionException exception) { return Fail(65, exception.Code); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return Fail(70, "terminal-start-failed");
        }
    }

    private static int Fail(int exitCode, string diagnostic)
    {
        try { Console.Error.WriteLine(diagnostic); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return exitCode;
    }
}
