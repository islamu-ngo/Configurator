using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliDefinitionAuthoring
{
    internal static IReadOnlyList<string> SourceNames { get; } = Array.AsReadOnly<string>(["configurator.yaml", "configurator.yml", "configurator.json"]);

    internal static Task<CliCommandResult> PublishAsync(ICliPublicFilePreparation[] prepared, CliCommandResult result,
        CliOutcomeLedger ledger, CancellationToken cancellationToken) =>
        PublishAsync(prepared, result, ledger, null, cancellationToken);

    internal static async Task<CliCommandResult> PublishAsync(ICliPublicFilePreparation[] prepared,
        CliCommandResult result, CliOutcomeLedger ledger, Func<CancellationToken, ValueTask>? recheck,
        CancellationToken cancellationToken)
    {
        bool cleanupFailed = false;
        try
        {
            foreach (ICliPublicFilePreparation artifact in prepared)
                await artifact.StageAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (recheck is not null) await recheck(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            for (int index = 0; index < prepared.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ledger.Record(index, "unknown");
                try { ledger.Record(index, await prepared[index].CommitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false) ? "written" : "none"); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Commit checks cancellation only before its final synchronous rename.
                    ledger.Record(index, "not-attempted");
                    throw;
                }
                catch (DefinitionFileException exception)
                {
                    ledger.Record(index, exception.Code is "definition-output-conflict" or "definition-source-changed" ? "conflict" : "blocked");
                    throw;
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            foreach (ICliPublicFilePreparation artifact in prepared)
            {
                try { artifact.Dispose(); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Containment reason: Record a failed staging disposal without skipping disposal of the remaining files or their ledger update.
                    cleanupFailed = true;
                }
            }
            ledger.Cleanup(cleanupFailed ? "failed" : "completed");
        }
        return ledger.Preserve(cleanupFailed ? CliResults.Failure(CliExitCode.Io, code: "definition-cleanup-failed", path: "/source") : result);
    }

    internal static void RejectSourceDestination(string source, string destination, bool rejectDiscoveryCandidates = true)
    {
        if (destination == "-") throw new DefinitionFileException("definition-local-file-required");
        string path = Path.GetFullPath(destination);
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (path.Equals(Path.GetFullPath(source), comparison)
            || rejectDiscoveryCandidates && SourceNames.Any(name => name.Equals(Path.GetFileName(path), comparison)))
            throw new DefinitionFileException("definition-output-source-conflict");
    }

    internal static DefinitionAuthoringDocument Parse(ReadOnlyMemory<byte> bytes, bool yaml, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DefinitionAuthoringDocument document = yaml ? DefinitionAuthoringCodec.ParseYaml(bytes) : DefinitionAuthoringCodec.ParseJson(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }
    internal static bool IsYaml(string path)
    {
        string extension = Path.GetExtension(path);
        return extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".yml", StringComparison.OrdinalIgnoreCase);
    }
    internal static CliCommandResult Receipt(string kind, bool yaml, ReadOnlyMemory<byte> bytes, string status, string digest, string intent = "output") =>
        CliResults.Success([CliResults.Artifact(kind: kind, mediaType: yaml ? "application/yaml" : "application/json", bytes.Span, sensitivity: "public", pathIntent: intent, writeStatus: status)])
            with
        { DefinitionDigest = digest, Preparation = "ready" };
}
