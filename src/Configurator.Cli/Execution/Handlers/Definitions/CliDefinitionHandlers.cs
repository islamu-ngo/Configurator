using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Artifacts.Composition;
using Configurator.Core;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using static Configurator.Cli.Execution.Handlers.CliDefinitionAuthoring;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliDefinitionHandlers
{
    internal static async Task<CliCommandResult> RunAsync(Func<Task<CliCommandResult>> execute, CliOutcomeLedger ledger)
    {
        try { return await execute().ConfigureAwait(continueOnCapturedContext: false); }
        catch (AuthoringProjectException exception) { return ledger.Preserve(ProjectFailure(exception)); }
        catch (DefinitionFileException exception) { return ledger.Preserve(CliResults.Failure(CliExitCode.Data, code: exception.Code, path: "/source")); }
        catch (DefinitionSchemaImportException exception)
        {
            var diagnostics = new[] { new CliMachineDiagnostic(Code: exception.Code, Path: "/schema", Severity: "error") }
                .Concat(exception.Transformations.Select(CliDefinitionInitializationHandler.TransformationDiagnostic)).ToArray();
            return new()
            {
                Exit = CliExitCode.Data,
                Diagnostics = diagnostics,
                Readiness = new("incomplete", missingKeys: ["schema-review-required"], blockedKeys: [])
            };
        }
        catch (DefinitionException exception)
        {
            return DefinitionFailure(exception);
        }
        catch (DecoderFallbackException) { return CliResults.Failure(CliExitCode.Data, code: "definition-source-invalid", path: "/source"); }
    }

    private static CliCommandResult ProjectFailure(AuthoringProjectException exception)
    {
        string code = exception.Code switch
        {
            CompositionFailureCode.SourceChanged => "definition-source-changed",
            CompositionFailureCode.UnsupportedFilesystem => "definition-project-unsupported-filesystem",
            CompositionFailureCode.SourceConflict => "definition-project-source-conflict",
            CompositionFailureCode.LimitExceeded => "definition-project-limit-exceeded",
            CompositionFailureCode.UnsafePath or CompositionFailureCode.UnsafeEntry or CompositionFailureCode.PathCollision
                => "definition-project-unsafe-path",
            _ => "definition-project-invalid"
        };
        CliCommandResult failure = CliResults.Failure(CliExitCode.Data, code: code, path: "/source");
        if (exception.Span is { } span)
            failure = failure with
            {
                Diagnostics = [new(Code: code, Path: "/source", Severity: "error")
                { Source = CliMachineSourceLocation.FromSpan("", span) }]
            };
        return failure;
    }

    private static CliCommandResult DefinitionFailure(DefinitionException exception)
    {
        DefinitionAuthoringDiagnostic diagnostic = DefinitionAuthoringDiagnostic.FromException(exception);
        CliMachineSourceLocation? source = diagnostic.SourceSpan is { } span && diagnostic.SchemaPath is { } path
            ? CliMachineSourceLocation.FromSpan(path, span) : null;
        return CliResults.Failure(CliExitCode.Data, code: diagnostic.Code, path: "/source") with
        {
            Diagnostics =
            [
                new(Code: diagnostic.Code, Path: "/source", Severity: "error")
                {
                    Line = diagnostic.Line,
                    Column = diagnostic.Column,
                    ByteOffset = diagnostic.ByteOffset,
                    Source = source
                }
            ]
        };
    }

    private static async Task<(string Path, CliDefinitionSource Input)> LoadAsync(
        DefinitionSourceRequest command, CliExecution invocation, CancellationToken token)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        string path = await files.DiscoverSourceAsync(root: command.Root ?? ".", source: command.Source, token)
            .ConfigureAwait(continueOnCapturedContext: false);
        var input = await CliDefinitionSource.LoadAsync(files, invocation.Io.MaximumBytes, path, acceptRuntime: false, token)
            .ConfigureAwait(continueOnCapturedContext: false);
        token.ThrowIfCancellationRequested();
        return (path, input);
    }

    private static async Task<(string Path, CliDefinitionSource Input, string Anchor)> VerifyAsync(
        DefinitionAnchorRequest command, CliExecution invocation, CancellationToken token)
    {
        (string path, CliDefinitionSource input) = await LoadAsync(command, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        string anchor = Anchor(path, input.Definition.Revision);
        await VerifyAnchorAsync(invocation.Io.AuthoringFiles, invocation.Io.MaximumBytes, anchor, input.Definition, required: false, token)
            .ConfigureAwait(continueOnCapturedContext: false);
        if (command.Against is not null)
            await VerifyAnchorAsync(invocation.Io.AuthoringFiles, invocation.Io.MaximumBytes, command.Against, input.Definition, required: true, token)
                .ConfigureAwait(continueOnCapturedContext: false);
        return (path, input, anchor);
    }

    internal static async Task<CliCommandResult> InspectAsync(DefinitionPageRequest command, CliExecution invocation, CancellationToken token)
    {
        var source = await LoadAsync(command, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        return CliDefinitionDiscovery.Inspect(source.Input.Definition, command, invocation, token);
    }

    internal static async Task<CliCommandResult> DescribeAsync(DefinitionPageRequest command, CliExecution invocation, CancellationToken token)
    {
        var source = await LoadAsync(command, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        return CliDefinitionDiscovery.Describe(source.Input.Definition, command, invocation, token);
    }

    internal static async Task<CliCommandResult> CheckAsync(DefinitionAnchorRequest command, CliExecution invocation, CancellationToken token)
    {
        var source = await VerifyAsync(command, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        Definition definition = source.Input.Definition;
        return Receipt("compiled-definition", yaml: false, definition.CanonicalBytes, status: "none", digest: definition.Digest.Value, intent: "input");
    }

    internal static async Task<CliCommandResult> LintAsync(DefinitionLintRequest command, CliExecution invocation, CancellationToken token)
    {
        var source = await VerifyAsync(command, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        return CliDefinitionLintHandler.Execute(source.Input.Definition, command, token);
    }

    internal static async Task<CliCommandResult> BuildAsync(DefinitionBuildRequest command, CliExecution invocation, CancellationToken token)
    {
        var source = await VerifyAsync(command, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        return await CompileAsync(command, invocation, invocation.Ledger, source.Input, source: source.Path,
            destination: command.Output ?? source.Anchor, token).ConfigureAwait(continueOnCapturedContext: false);
    }

    internal static async Task<CliCommandResult> ReviseAsync(DefinitionReviseRequest command, CliExecution invocation, CancellationToken token)
    {
        var source = await LoadAsync(command, invocation, token).ConfigureAwait(continueOnCapturedContext: false);
        return await ReviseAsync(command, invocation, invocation.Ledger, source.Input, source: source.Path,
            anchor: Anchor(source.Path, source.Input.Definition.Revision), token).ConfigureAwait(continueOnCapturedContext: false);
    }


    private static async Task<CliCommandResult> ReviseAsync(DefinitionReviseRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, CliDefinitionSource input, string source, string anchor, CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        ReadOnlyMemory<byte> bytes = input.Bytes;
        bool yaml = input.Yaml;
        Definition definition = input.Definition;
        string priorPath = command.Against ?? anchor;
        if (!await files.ExistsAsync(priorPath, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)) throw new DefinitionFileException("definition-anchor-missing");
        using CliInputBuffer priorInput = await files.ReadAsync(priorPath, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        Definition prior = DefinitionCodec.ParseJson(priorInput.Bytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (prior.FamilyId != definition.FamilyId || prior.Revision != definition.Revision)
            throw new DefinitionFileException("definition-anchor-identity");
        await VerifyAnchorAsync(files, maximumBytes, anchor, prior, @required: false, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (prior.Digest == definition.Digest) return Receipt("authoring-source", yaml, bytes, status: "none", digest: definition.Digest.Value);
        if (definition.Revision == long.MaxValue) throw new DefinitionFileException("definition-revision-overflow");
        if (string.IsNullOrEmpty(command.Output)) return CliResults.Failure(CliExitCode.Usage, "output-required");
        RejectSourceDestination(source: source, destination: command.Output);
        if (IsYaml(command.Output) != yaml) return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
        (ReadOnlyMemory<byte> revised, Definition revisedDefinition) = Revise(input, source: source, output: command.Output, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        CliCommandResult revisedResult = Receipt("authoring-source", yaml, revised, status: "not-attempted", digest: revisedDefinition.Digest.Value);
        ledger.Plan(revisedResult);
        using ICliPublicFilePreparation candidate = files.PrepareCreate(command.Output, revised, maximumBytes, acceptIdentical: false);
        return await PublishAsync([candidate], revisedResult, ledger,
            ct => input.RecheckAsync(files, source, maximumBytes, ct), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static (ReadOnlyMemory<byte> Source, Definition Revised) Revise(CliDefinitionSource input, string source,
        string output, CancellationToken cancellationToken)
    {
        long revision = input.Definition.Revision + 1;
        if (input.Project is { } project)
        {
            if (Path.GetDirectoryName(Path.GetFullPath(output)) != Path.GetDirectoryName(Path.GetFullPath(source)))
                throw new DefinitionFileException("definition-project-output-directory");
            return project.Revise(revision, cancellationToken);
        }

        ReadOnlyMemory<byte> revised = DefinitionAuthoringIdentityEditor.UpdateRevision(input.Bytes, input.Yaml, revision);
        return (revised, DefinitionAuthoringCompiler.Compile(Parse(revised, input.Yaml, cancellationToken)));
    }

    private static async Task<CliCommandResult> CompileAsync(DefinitionBuildRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, CliDefinitionSource input, string source, string destination, CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        Definition definition = input.Definition;
        RejectSourceDestination(source: source, destination: destination);
        if (command.IdMap is not null)
        {
            RejectSourceDestination(source: source, destination: command.IdMap);
            if (Path.GetFullPath(command.IdMap) == Path.GetFullPath(destination))
                throw new DefinitionFileException("definition-output-conflict");
        }
        var artifacts = new List<CliMachineArtifact>
        {
            CliResults.Artifact(kind: "compiled-definition", mediaType: "application/json", definition.CanonicalBytes.Span,
                sensitivity: "public", pathIntent: "output", writeStatus: "not-attempted")
        };
        byte[]? map = null;
        if (command.IdMap is not null)
        {
            JsonObject mapping = new();
            foreach (string field in definition.Preparation.Configuration.Properties.Keys.Order(StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                mapping[field] = DefinitionProfile.FieldId(field).ToString();
            }
            map = Encoding.UTF8.GetBytes(mapping.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            artifacts.Add(CliResults.Artifact(kind: "logical-id-map", mediaType: "application/json", map, sensitivity: "public", pathIntent: "output", writeStatus: "not-attempted"));
        }
        CliCommandResult result = CliResults.Success(artifacts) with { DefinitionDigest = definition.Digest.Value, Preparation = "ready" };
        ledger.Plan(result);
        using ICliPublicFilePreparation canonical = files.PrepareCreate(destination, definition.CanonicalBytes, maximumBytes, acceptIdentical: true);
        using ICliPublicFilePreparation? idMap = command.IdMap is null ? null : files.PrepareCreate(command.IdMap, map!, maximumBytes, acceptIdentical: true);
        return await PublishAsync(idMap is null ? [canonical] : [canonical, idMap], result, ledger,
            input.Project is null ? null : ct => input.RecheckAsync(files, source, maximumBytes, ct), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    /// <summary>
    /// Publishes the definition-bound answer schema as a public template. Only the admitted public definition is
    /// read, so the output can be shared with editors without exposing answers.
    /// </summary>
    internal static async Task<CliCommandResult> AnswerSchemaAsync(AnswerSchemaRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = Encoding.UTF8.GetBytes(DefinitionAnswerSchemaGenerator.Generate(definition, command.Tag));
        CliCommandResult result = CliResults.Success([CliResults.Artifact(kind: "answer-schema", mediaType: "application/schema+json", bytes,
            sensitivity: "public", pathIntent: CliResults.PathIntent(command.Output), writeStatus: command.DryRun ? "planned" : "not-attempted")]) with
        { DefinitionDigest = definition.Digest.Value, Preparation = "ready", TagView = command.Tag };
        if (command.DryRun) return result;
        ledger.Plan(result);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.PublicTemplate,
            bytes, invocation.Io.MaximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false), result);
    }

    private static async ValueTask VerifyAnchorAsync(ICliAuthoringFiles files, int maximumBytes,
        string anchor, Definition definition, bool required,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!await files.ExistsAsync(anchor, cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
        {
            if (required) throw new DefinitionFileException("definition-anchor-missing");
            return;
        }
        using CliInputBuffer input = await files.ReadAsync(anchor, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        Definition prior = DefinitionCodec.ParseJson(input.Bytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (prior.FamilyId != definition.FamilyId || prior.Revision != definition.Revision || prior.Digest != definition.Digest)
            throw new DefinitionFileException("definition-revision-conflict");
    }

    private static string Anchor(string source, long revision) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!,
        "dist", "configurator", "revisions", revision.ToString(CultureInfo.InvariantCulture) + ".json");
}
