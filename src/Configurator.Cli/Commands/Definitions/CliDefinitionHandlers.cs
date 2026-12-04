using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Artifacts.Composition;
using Configurator.Core;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;

namespace Configurator.Cli;

internal static class CliDefinitionHandlers
{
    private static readonly string[] SourceNames = ["configurator.yaml", "configurator.yml", "configurator.json"];
    private static readonly string[] SecretTerms = ["TOKEN", "PASSWORD", "SECRET", "CREDENTIAL", "PRIVATE_KEY", "API_KEY", "CONNECTION_STRING"];
    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (command.SourceFormat is not null)
                return await CliLocalPreparation.ExecuteAsync(command, invocation, ledger, cancellationToken);
            if (command.Operation == "init") return await InitializeAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(false);
            if (command.Operation == "answer-schema") return await AnswerSchemaAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(false);
            if (command.Operation == "diff") return await DiffAsync(command, invocation, cancellationToken).ConfigureAwait(false);
            if (command.Operation == "test") return await TestAsync(command, invocation, cancellationToken).ConfigureAwait(false);
            ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
            int maximumBytes = invocation.Io.MaximumBytes;
            string source = await files.DiscoverSourceAsync(command.Root ?? ".", command.Source, cancellationToken).ConfigureAwait(false);
            var input = await CliDefinitionSource.LoadAsync(files, maximumBytes, source, false, cancellationToken).ConfigureAwait(false);
            ReadOnlyMemory<byte> bytes = input.Bytes;
            bool yaml = input.Yaml;
            Definition definition = input.Definition;
            cancellationToken.ThrowIfCancellationRequested();
            if (command.Operation == "inspect")
                return Inspect(definition, command, invocation, cancellationToken);
            if (command.Operation == "describe")
                return Describe(definition, command, invocation, cancellationToken);
            string anchor = Anchor(source, definition.Revision);
            if (command.Operation == "revise")
            {
                string priorPath = command.Against ?? anchor;
                if (!await files.ExistsAsync(priorPath, cancellationToken).ConfigureAwait(false)) throw new DefinitionFileException("definition-anchor-missing");
                using CliInputBuffer priorInput = await files.ReadAsync(priorPath, maximumBytes, cancellationToken).ConfigureAwait(false);
                Definition prior = DefinitionCodec.ParseJson(priorInput.Bytes);
                cancellationToken.ThrowIfCancellationRequested();
                if (prior.FamilyId != definition.FamilyId || prior.Revision != definition.Revision)
                    throw new DefinitionFileException("definition-anchor-identity");
                await VerifyAnchorAsync(files, maximumBytes, anchor, prior, false, cancellationToken).ConfigureAwait(false);
                if (prior.Digest == definition.Digest) return Receipt("authoring-source", yaml, bytes, "none", definition.Digest.Value);
                if (definition.Revision == long.MaxValue) throw new DefinitionFileException("definition-revision-overflow");
                if (string.IsNullOrEmpty(command.Output)) return CliResults.Failure(CliExitCode.Usage, "output-required");
                RejectSourceDestination(source, command.Output);
                if (IsYaml(command.Output) != yaml) return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
                ReadOnlyMemory<byte> revised;
                Definition revisedDefinition;
                if (input.Project is { } project)
                {
                    if (Path.GetDirectoryName(Path.GetFullPath(command.Output)) != Path.GetDirectoryName(Path.GetFullPath(source)))
                        throw new DefinitionFileException("definition-project-output-directory");
                    (revised, revisedDefinition) = project.Revise(definition.Revision + 1, cancellationToken);
                }
                else
                {
                    revised = DefinitionAuthoringIdentityEditor.UpdateRevision(bytes, yaml, definition.Revision + 1);
                    revisedDefinition = DefinitionAuthoringCompiler.Compile(Parse(revised, yaml, cancellationToken));
                }
                cancellationToken.ThrowIfCancellationRequested();
                CliCommandResult revisedResult = Receipt("authoring-source", yaml, revised, "not-attempted", revisedDefinition.Digest.Value);
                ledger.Plan(invocation, command, revisedResult);
                using ICliPublicFilePreparation candidate = files.PrepareCreate(command.Output, revised, maximumBytes, false);
                return await PublishAsync([candidate], revisedResult, ledger,
                    ct => input.RecheckAsync(files, source, maximumBytes, ct), cancellationToken).ConfigureAwait(false);
            }
            await VerifyAnchorAsync(files, maximumBytes, anchor, definition, false, cancellationToken).ConfigureAwait(false);
            if (command.Against is not null) await VerifyAnchorAsync(files, maximumBytes, command.Against, definition, true, cancellationToken).ConfigureAwait(false);
            if (command.Operation == "check")
                return Receipt("compiled-definition", false, definition.CanonicalBytes, "none", definition.Digest.Value, "input");
            if (command.Operation == "lint")
                return Lint(definition, command.Quality, command.Strict, cancellationToken);
            string destination = command.Output ?? anchor;
            RejectSourceDestination(source, destination);
            if (command.IdMap is not null)
            {
                RejectSourceDestination(source, command.IdMap);
                if (Path.GetFullPath(command.IdMap) == Path.GetFullPath(destination))
                    throw new DefinitionFileException("definition-output-conflict");
            }
            var artifacts = new List<CliMachineArtifact>
            {
                CliResults.Artifact("compiled-definition", "application/json", definition.CanonicalBytes.Span,
                    "public", "output", "not-attempted")
            };
            byte[]? map = null;
            if (command.IdMap is not null)
            {
                JsonObject mapping = new();
                foreach (string field in definition.Preparation.Configuration.Properties.Keys.Order(StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    mapping[field] = DefinitionProfile.FieldId(field);
                }
                map = Encoding.UTF8.GetBytes(mapping.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
                artifacts.Add(CliResults.Artifact("logical-id-map", "application/json", map, "public", "output", "not-attempted"));
            }
            CliCommandResult result = CliResults.Success(artifacts) with { DefinitionDigest = definition.Digest.Value, Preparation = "ready" };
            ledger.Plan(invocation, command, result);
            using ICliPublicFilePreparation canonical = files.PrepareCreate(destination, definition.CanonicalBytes, maximumBytes, true);
            using ICliPublicFilePreparation? idMap = command.IdMap is null ? null : files.PrepareCreate(command.IdMap, map!, maximumBytes, true);
            return await PublishAsync(idMap is null ? [canonical] : [canonical, idMap], result, ledger,
                input.Project is null ? null : ct => input.RecheckAsync(files, source, maximumBytes, ct), cancellationToken).ConfigureAwait(false);
        }
        catch (AuthoringProjectCaptureException exception)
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
            CliCommandResult failure = CliResults.Failure(CliExitCode.Data, code, "/source");
            if (exception.Span is { } span)
                failure = failure with
                {
                    Diagnostics = [new(code, "/source", "error")
                    { Source = new("", span.DocumentIndex, span.StartLine, span.StartColumn, span.EndLine, span.EndColumn) }]
                };
            return ledger.Preserve(failure);
        }
        catch (DefinitionFileException exception) { return ledger.Preserve(CliResults.Failure(CliExitCode.Data, exception.Code, "/source")); }
        catch (DefinitionSchemaImportException exception)
        {
            var diagnostics = new[] { new CliMachineDiagnostic(exception.Code, "/schema", "error") }
                .Concat(exception.Transformations.Select(TransformationDiagnostic)).ToArray();
            return new(CliExitCode.Data, diagnostics, [], CliResults.EmptyCoverage(), new("incomplete", ["schema-review-required"], []));
        }
        catch (DefinitionException exception)
        {
            DefinitionAuthoringDiagnostic diagnostic = exception.ToAuthoringDiagnostic();
            CliMachineSourceLocation? source = diagnostic.SourceSpan is { } span && diagnostic.SchemaPath is { } path
                ? new(path, span.DocumentIndex, span.StartLine, span.StartColumn, span.EndLine, span.EndColumn) : null;
            return CliResults.Failure(CliExitCode.Data, diagnostic.Code, "/source") with
            {
                Diagnostics =
                [
                    new(diagnostic.Code, "/source", "error")
                    {
                        Line = diagnostic.Line,
                        Column = diagnostic.Column,
                        ByteOffset = diagnostic.ByteOffset,
                        Source = source
                    }
                ]
            };
        }
        catch (DecoderFallbackException) { return CliResults.Failure(CliExitCode.Data, "definition-source-invalid", "/source"); }
    }

    private static CliCommandResult Inspect(Definition definition, CliCommand command, CliInvocation invocation,
        CancellationToken cancellationToken)
    {
        var inventory = new List<CliMachineWorkflowItem>();
        int options = 0, actions = 0, suggestions = 0;
        if (definition.Preparation.Presentation?.OutputSelector is { } selector)
        {
            for (int index = 0; index < selector.Options.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DefinitionOutputOption option = selector.Options[index];
                string path = "/presentation/outputSelector/options/" + index.ToString(CultureInfo.InvariantCulture);
                inventory.Add(new("option", path, path, false)
                {
                    OptionId = option.Value,
                    SourcePointer = SchemaPointer(selector.Location),
                    ArtifactCount = option.ArtifactIds.Count
                });
                options = checked(options + 1);
                for (int actionIndex = 0; actionIndex < option.NextActions.Count; actionIndex++)
                {
                    DefinitionOutputNextAction action = option.NextActions[actionIndex];
                    string actionPath = path + "/nextActions/" + actionIndex.ToString(CultureInfo.InvariantCulture);
                    inventory.Add(new("next-action", actionPath, actionPath, action.ProposedWhen is not null)
                    {
                        OptionId = option.Value,
                        TargetOption = action.TargetOption,
                        Priority = action.Priority
                    });
                    actions = checked(actions + 1);
                }
            }
        }
        var pending = new Stack<(DefinitionNode Node, string Path)>();
        pending.Push((definition.Preparation.Configuration, "/configuration"));
        while (pending.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (current.Node.PresentationMetadata.SuggestedSource is { } source)
            {
                string path = current.Path + "/x-configurator/suggestedFrom";
                inventory.Add(new("suggestion", path, path, source.When is not null)
                {
                    SourcePointer = SchemaPointer(source.Location),
                    TargetPointer = current.Path
                });
                suggestions = checked(suggestions + 1);
            }
            foreach ((string name, DefinitionNode child) in current.Node.Properties)
                pending.Push((child, current.Path + "/properties/" + Escape(name)));
            if (current.Node.Items is { } items) pending.Push((items, current.Path + "/items"));
            if (current.Node.AdditionalProperties is { } map) pending.Push((map, current.Path + "/additionalProperties"));
            for (int index = 0; index < current.Node.Variants.Count; index++)
                pending.Push((current.Node.Variants[index], current.Path + "/oneOf/" + index.ToString(CultureInfo.InvariantCulture)));
        }
        CliMachineWorkflowItem[] ordered = inventory.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        string digest = ArtifactDigest.Compute(Encoding.UTF8.GetBytes("workflow\0" + definition.Digest.Value)).Value;
        if (command.Offset > 0 && command.ExpectedDetailDigest != digest
            || command.ExpectedDetailDigest is not null && command.ExpectedDetailDigest != digest)
            return CliResults.Failure(CliExitCode.Data, "workflow-digest-mismatch", "/source");
        if (command.Offset > ordered.Length)
            return CliResults.Failure(CliExitCode.Data, "workflow-offset-invalid", "/source");
        var page = new CliMachineWorkflow(
            command.Offset,
            command.Limit,
            ordered.Length,
            digest,
            options,
            actions,
            suggestions,
            ordered.Skip(command.Offset).Take(command.Limit).ToArray());
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CliCommandResult result = CliResults.Success() with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = "ready",
                Workflow = page
            };
            // The normal serializer is the sole wire-size oracle, including framing and envelope overhead.
            if (JsonSerializer.SerializeToUtf8Bytes(page, CliJsonContext.Default.CliMachineWorkflow).Length <= 8192
                && CliMachineOutput.Serialize(command, result, int.MaxValue).Length <= invocation.Io.MaximumOutputBytes)
                return result;
            if (page.ReturnedCount <= 1)
                return CliResults.Failure(CliExitCode.Data, "workflow-item-unencodable", "/source");
            page = page with { Items = page.Items.SkipLast(1).ToArray() };
        }

        static string Escape(string token) => token.Replace("~", "~0", StringComparison.Ordinal)
            .Replace("/", "~1", StringComparison.Ordinal);
        static string SchemaPointer(DefinitionPath path) => "/configuration"
            + string.Concat(path.Segments.Select(segment => "/properties/" + Escape(segment)));
    }

    private static CliCommandResult Describe(Definition definition, CliCommand command, CliInvocation invocation,
        CancellationToken cancellationToken)
    {
        IReadOnlySet<string>? selected = command.Tag is { } tag ? DefinitionTagView.Select(definition.Preparation, tag) : null;
        var fields = new List<CliMachineFieldDescription>(definition.Preparation.Fields.Count);
        DefinitionOutputReachIndex reach = definition.Preparation.OutputReach;
        foreach (FieldDefinition field in definition.Preparation.Fields)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (selected is not null && !selected.Contains(field.Name)) continue;
            DefinitionNode node = definition.Preparation.Configuration.Properties[field.Name];
            string pointer = "/configuration/properties/" + field.Name.Replace("~", "~0", StringComparison.Ordinal)
                .Replace("/", "~1", StringComparison.Ordinal);
            bool conditionalActivation = node.Keywords.TryGetProperty("x-configurator", out JsonElement ext)
                && ext.ValueKind == JsonValueKind.Object && ext.TryGetProperty("applicableWhen", out _);
            bool conditionalRequirement = (ext.ValueKind == JsonValueKind.Object && ext.TryGetProperty("requiredWhen", out _))
                || definition.Preparation.Configuration.Keywords.TryGetProperty("if", out _)
                || definition.Preparation.Configuration.Keywords.TryGetProperty("dependentRequired", out _);
            string? acquisition = node.Secret is { } secret
                ? secret.Acquisition switch
                {
                    DefinitionSecretAcquisition.Local => "local",
                    DefinitionSecretAcquisition.Existing => "existing",
                    DefinitionSecretAcquisition.Issuer => "issuer",
                    _ => null
                }
                : null;
            fields.Add(new CliMachineFieldDescription(
                field.Id,
                pointer,
                node.JsonType,
                node.IsNullable,
                field.Required,
                CliResults.Lower(field.Sensitivity),
                CliResults.Lower(field.Disclosure),
                node.Secret is not null,
                conditionalActivation,
                conditionalRequirement,
                node.OptionMetadata.Count > 0,
                CliResults.Lower(reach.GetReach(DefinitionPath.FromSegments([field.Name]))))
            {
                Acquisition = acquisition
            });
        }

        string digest = ArtifactDigest.Compute(Encoding.UTF8.GetBytes("describe\0" + definition.Digest.Value
            + (command.Tag is null ? "" : "\0tag\0" + command.Tag))).Value;
        if (command.Offset > 0 && command.ExpectedDetailDigest != digest
            || command.ExpectedDetailDigest is not null && command.ExpectedDetailDigest != digest)
            return CliResults.Failure(CliExitCode.Data, "describe-digest-mismatch", "/source");
        if (command.Offset > fields.Count)
            return CliResults.Failure(CliExitCode.Data, "describe-offset-invalid", "/source");

        int limit = Math.Clamp(command.Limit, 1, 16);
        string[] artifactIds = definition.Preparation.Artifacts.Select(static item => item.Id).ToArray();
        var page = new CliMachineDefinitionDescription(
            definition.FamilyId.ToString("D"),
            definition.Revision,
            definition.Digest.Value,
            definition.ApplicationId,
            DefinitionProfile.Id,
            definition.Preparation.RequiredCapabilities,
            artifactIds,
            definition.Preparation.Locales,
            definition.ApplicationVersions,
            definition.EntryPoints,
            command.Offset,
            limit,
            fields.Count,
            digest,
            fields.Skip(command.Offset).Take(limit).ToArray())
        { Tag = command.Tag };

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CliCommandResult result = CliResults.Success() with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = "ready",
                DefinitionDescription = page
            };
            if (JsonSerializer.SerializeToUtf8Bytes(page, CliJsonContext.Default.CliMachineDefinitionDescription).Length <= 8192
                && CliMachineOutput.Serialize(command, result, int.MaxValue).Length <= invocation.Io.MaximumOutputBytes)
                return result;
            if (page.ReturnedCount <= 1)
                return CliResults.Failure(CliExitCode.Data, "describe-item-unencodable", "/source");
            page = page with { Fields = page.Fields.SkipLast(1).ToArray() };
        }
    }

    /// <summary>
    /// Publishes the definition-bound answer schema as a public template. Only the admitted public definition is
    /// read, so the output can be shared with editors without exposing answers.
    /// </summary>
    private static async Task<CliCommandResult> AnswerSchemaAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = Encoding.UTF8.GetBytes(DefinitionAnswerSchemaGenerator.Generate(definition, command.Tag));
        CliCommandResult result = CliResults.Success([CliResults.Artifact("answer-schema", "application/schema+json", bytes,
            "public", CliResults.PathIntent(command.Output), command.DryRun ? "planned" : "not-attempted")]) with
        { DefinitionDigest = definition.Digest.Value, Preparation = "ready", TagView = command.Tag };
        if (command.DryRun) return result;
        ledger.Plan(invocation, command, result);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.PublicTemplate,
            bytes, invocation.Io.MaximumBytes, cancellationToken).ConfigureAwait(false), result);
    }

    private static CliCommandResult Lint(Definition definition, bool quality, bool strict, CancellationToken cancellationToken)
    {
        var diagnostics = new List<CliMachineDiagnostic>();
        var pending = new Stack<(DefinitionNode Node, string Path)>();
        pending.Push((definition.Preparation.Configuration, "/configuration"));
        bool limited = false;
        while (pending.TryPop(out var current) && !limited)
        {
            cancellationToken.ThrowIfCancellationRequested();
            JsonElement keywords = current.Node.Keywords;
            if (keywords.TryGetProperty("default", out _)) Warn("default-is-descriptive", current.Path + "/default");
            if (keywords.TryGetProperty("format", out JsonElement format) && !DefinitionFormatValidator.IsKnown(format.GetString()!))
                Warn("format-is-advisory", current.Path + "/format");
            foreach ((string name, DefinitionNode child) in current.Node.Properties.Reverse())
                pending.Push((child, current.Path + "/properties/" + name.Replace("~", "~0", StringComparison.Ordinal)
                    .Replace("/", "~1", StringComparison.Ordinal)));
            if (current.Node.Items is { } items) pending.Push((items, current.Path + "/items"));
            if (current.Node.AdditionalProperties is { } map) pending.Push((map, current.Path + "/additionalProperties"));
            for (int index = current.Node.Variants.Count - 1; index >= 0; index--)
                pending.Push((current.Node.Variants[index], current.Path + "/oneOf/" + index.ToString(CultureInfo.InvariantCulture)));
        }
        if (quality)
            foreach (DefinitionQualityAdvisory advisory in DefinitionQualityLinter.Lint(definition.Preparation, cancellationToken))
                Warn(advisory.Code, advisory.SchemaPath);
        for (int index = 0; index < definition.Preparation.Artifacts.Count && !limited; index++)
        {
            ArtifactDefinition artifact = definition.Preparation.Artifacts[index];
            string path = "/artifacts/" + index.ToString(CultureInfo.InvariantCulture);
            if (artifact.ApplySemantics == DefinitionTargetUpdateMode.Unspecified) Warn("target-update-unspecified", path + "/targetUpdateMode");
            if (artifact.Restart == DefinitionRestartRequirement.Unspecified) Warn("restart-unspecified", path + "/restartRequirement");
        }
        bool strictFailure = !limited && strict && diagnostics.Count > 0;
        return Receipt("compiled-definition", false, definition.CanonicalBytes, "none", definition.Digest.Value, "input") with
        {
            Exit = limited || strictFailure ? CliExitCode.Data : CliExitCode.Success,
            Diagnostics = diagnostics.OrderBy(item => item.Source?.SchemaPath, StringComparer.Ordinal)
                .ThenBy(item => item.Code, StringComparer.Ordinal).ToArray(),
            Readiness = limited ? new("incomplete", ["lint-report-limit"], [])
                : strictFailure ? new("incomplete", ["lint-strict-warnings"], [])
                : CliResults.Ready(),
            Preparation = limited || strictFailure ? "incomplete" : "ready"
        };

        void Warn(string code, string path)
        {
            if (limited) return;
            if (diagnostics.Count == 4095)
            {
                diagnostics.Add(new("lint-report-limit", "/source", "error"));
                limited = true;
                return;
            }
            while (!definition.Preparation.SourceMap.TryGetSpan(path, out _))
            {
                int separator = path.LastIndexOf('/');
                if (separator < 0) break;
                path = path[..separator];
            }
            CliMachineSourceLocation? source = definition.Preparation.SourceMap.TryGetSpan(path, out var span)
                ? new(path, span.DocumentIndex, span.StartLine, span.StartColumn, span.EndLine, span.EndColumn) : null;
            diagnostics.Add(new(code, "/source", "warning") { Source = source });
        }
    }

    private static async Task<CliCommandResult> InitializeAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        string root = command.Root ?? ".";
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        if (command.FromEnvSchema is { } envSchema)
            return await InitializeEnvironmentAsync(command, invocation, ledger, envSchema, root, cancellationToken)
                .ConfigureAwait(false);
        if (command.ForkFrom is not null)
        {
            if (command.Output is null || command.FromSchema is not null || command.FromEnvExample is not null)
                return CliResults.Failure(CliExitCode.Usage, "definition-fork-options");
            using CliInputBuffer original = await files.ReadAsync(command.ForkFrom, maximumBytes, cancellationToken).ConfigureAwait(false);
            bool yaml = IsYaml(command.ForkFrom);
            if (command.Format is not null && command.Format != (yaml ? "yaml" : "json") || IsYaml(command.Output) != yaml)
                return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
            RejectSourceDestination(command.ForkFrom, command.Output, false);
            byte[] fork = DefinitionAuthoringIdentityEditor.Fork(original.Bytes, yaml, Guid.NewGuid());
            Definition definition = DefinitionAuthoringCompiler.Compile(Parse(fork, yaml, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            CliCommandResult forkResult = Receipt("authoring-source", yaml, fork, "not-attempted", definition.Digest.Value);
            ledger.Plan(invocation, command, forkResult);
            using ICliPublicFilePreparation preparedFork = files.PrepareCreate(command.Output, fork, maximumBytes, false);
            return await PublishAsync([preparedFork], forkResult, ledger, cancellationToken).ConfigureAwait(false);
        }
        if (command.ProjectId is null || command.ProjectName is null || command.ApplicationVersion is null)
            return CliResults.Failure(CliExitCode.Usage, "definition-project-metadata-required");
        if (command.FromSchema is not null && command.FromEnvExample is not null)
            return CliResults.Failure(CliExitCode.Usage, "definition-scaffold-conflict");
        if (command.AcceptBoundedSemantics && command.FromSchema is null)
            return CliResults.Failure(CliExitCode.Usage, "definition-schema-required");
        string format = command.Format ?? (command.Output is null || IsYaml(command.Output) ? "yaml" : "json");
        if (format is not ("yaml" or "json")) return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
        string output = command.Output ?? Path.Combine(root, format == "yaml" ? "configurator.yaml" : "configurator.json");
        if (command.Output is null)
            foreach (string name in SourceNames)
                if (await files.ExistsAsync(Path.Combine(root, name), cancellationToken).ConfigureAwait(false))
                    throw new DefinitionFileException("definition-output-conflict");
        if (IsYaml(output) != (format == "yaml")) return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
        JsonObject configuration = new() { ["type"] = "object", ["properties"] = new JsonObject(), ["additionalProperties"] = false };
        IReadOnlyList<DefinitionSchemaTransformation> transformations = [];
        if (command.FromSchema is not null)
        {
            DefinitionSchemaImportResult imported = await DefinitionSchemaSourceFiles.ImportAsync(files, maximumBytes,
                command.FromSchema, command.AcceptBoundedSemantics, cancellationToken).ConfigureAwait(false);
            configuration = JsonNode.Parse(imported.Configuration.GetRawText())!.AsObject();
            transformations = imported.Transformations;
        }
        else if (command.FromEnvExample is not null)
        {
            using CliInputBuffer example = await files.ReadAsync(command.FromEnvExample, maximumBytes, cancellationToken).ConfigureAwait(false);
            configuration["properties"] = EnvironmentKeys(example.Bytes, cancellationToken);
        }
        JsonObject source = new()
        {
            ["$schema"] = DefinitionAuthoringCodec.SchemaId,
            ["identity"] = new JsonObject { ["familyId"] = Guid.NewGuid().ToString("D"), ["revision"] = 1 },
            ["project"] = new JsonObject { ["id"] = command.ProjectId, ["name"] = command.ProjectName },
            ["applicationVersions"] = new JsonArray(command.ApplicationVersion),
            ["configuration"] = configuration,
            ["outputs"] = new JsonObject
            {
                [command.FromEnvExample is null ? "config.json" : ".env"] = new JsonObject { ["format"] = command.FromEnvExample is null ? "json" : "dotenv" }
            }
        };
        if (command.FromEnvExample is not null)
        {
            var bindings = new JsonObject();
            foreach ((string name, _) in configuration["properties"]!.AsObject())
                bindings[name] = new JsonObject
                {
                    ["scope"] = "root",
                    ["path"] = DefinitionPath.FromSegments([name]).ToPointer()
                };
            source["outputs"]![".env"]!["bindings"] = bindings;
        }
        byte[] bytes = Serialize(source, format == "yaml", cancellationToken);
        Definition compiled = DefinitionAuthoringCompiler.Compile(Parse(bytes, format == "yaml", cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        CliCommandResult result = Receipt("authoring-source", format == "yaml", bytes, "not-attempted", compiled.Digest.Value) with
        { Diagnostics = transformations.Select(TransformationDiagnostic).ToArray() };
        ledger.Plan(invocation, command, result);
        using ICliPublicFilePreparation preparedSource = files.PrepareCreate(output, bytes, maximumBytes, false);
        return await PublishAsync([preparedSource], result, ledger, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<CliCommandResult> InitializeEnvironmentAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, string sourcePath, string root, CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        bool yaml = command.Format == "yaml" || command.Format is null && (command.Output is null || IsYaml(command.Output));
        string destination = command.Output ?? Path.Combine(root, yaml ? "configurator.yaml" : "configurator.json");
        RejectSourceDestination(sourcePath, destination, false);
        if (await files.ExistsAsync(destination, cancellationToken).ConfigureAwait(false))
            throw new DefinitionFileException("definition-output-conflict");

        string fullDestination = Path.GetFullPath(destination);
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (SourceNames.Any(name => name.Equals(Path.GetFileName(fullDestination), comparison)))
        {
            string directory = Path.GetDirectoryName(fullDestination)!;
            foreach (string name in SourceNames)
            {
                string sibling = Path.Combine(directory, name);
                if (sibling.Equals(fullDestination, comparison)) continue;
                RejectSourceDestination(sourcePath, sibling, false);
                if (await files.ExistsAsync(sibling, cancellationToken).ConfigureAwait(false))
                    throw new DefinitionFileException("definition-output-conflict");
            }
        }

        using CliInputBuffer input = await files.ReadAsync(sourcePath, maximumBytes, cancellationToken).ConfigureAwait(false);
        string dialect = command.EnvironmentDialect!;
        EnvSchemaImportResult imported = EnvSchemaReader.Import(input.Bytes,
            new(dialect == "compose" ? EnvironmentDestinationDialect.Compose : EnvironmentDestinationDialect.DockerRun,
                command.OnUnsupported == "manual-secret" ? EnvSchemaUnsupportedPolicy.ManualSecret : EnvSchemaUnsupportedPolicy.Fail,
                EnvSchemaMetadata.Direct),
            cancellationToken);
        if (imported.LocatedTransformations.Count > 4096
            || imported.Diagnostics.Any(diagnostic => diagnostic.Code == "env-schema-limit"))
            return CliResults.Failure(CliExitCode.Data, "env-schema-limit", "/env-schema");
        var report = new CliMachineEnvSchemaReport(dialect, Array.AsReadOnly(imported.LocatedTransformations.Select(row =>
            new CliMachineEnvSchemaTransformation(row.Entry.Code, row.Entry.Classification,
                row.Position.ItemOrdinal == 0 ? "/header" : FormattableString.Invariant($"/items/{row.Position.ItemOrdinal}"),
                new(row.Position.DocumentOrdinal, row.Position.Line, row.Position.Column,
                    Math.Max(row.Position.Column + 1, row.Position.EndColumn)))).ToArray()));
        if (imported.Candidate is not { } candidate)
        {
            CliCommandResult refusal = CliResults.Failure(CliExitCode.Data, "definition-env-schema-refused", "/env-schema")
                with
            {
                EnvSchemaReport = report,
                Preparation = "incomplete",
                Diagnostics = imported.Diagnostics.Select(item => new CliMachineDiagnostic(item.Code, "/env-schema", "error")
                {
                    Line = item.Path.Line,
                    Column = item.Path.Column
                }).ToArray()
            };
            try { _ = CliMachineOutput.Serialize(command, refusal, invocation.Io.MaximumOutputBytes); }
            catch (IOException) { return ReportDoesNotFit(); }
            return refusal;
        }

        JsonObject source = new()
        {
            ["$schema"] = DefinitionAuthoringCodec.SchemaId,
            ["identity"] = new JsonObject { ["familyId"] = Guid.NewGuid().ToString("D"), ["revision"] = 1 },
            ["project"] = new JsonObject { ["id"] = command.ProjectId, ["name"] = command.ProjectName },
            ["applicationVersions"] = new JsonArray(command.ApplicationVersion),
            ["configuration"] = JsonNode.Parse(candidate.Configuration.GetRawText()),
            ["outputs"] = JsonNode.Parse(candidate.Outputs.GetRawText())
        };
        byte[] bytes = Serialize(source, yaml, cancellationToken);
        if (bytes.Length > maximumBytes)
            throw new DefinitionFileException("definition-source-bound");
        Definition compiled = DefinitionAuthoringCompiler.Compile(Parse(bytes, yaml, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        CliCommandResult result = Receipt("authoring-source", yaml, bytes, "not-attempted", compiled.Digest.Value)
            with
        { EnvSchemaReport = report };
        // The planner sizes the complete report with the operational receipt reserve. The report is not inline diagnostics.
        try { ledger.Plan(invocation, command, result); }
        catch (IOException) { return ReportDoesNotFit(); }
        using ICliPublicFilePreparation prepared = files.PrepareCreate(destination, bytes, maximumBytes, false);
        return await PublishAsync([prepared], result, ledger, cancellationToken).ConfigureAwait(false);

        static CliCommandResult ReportDoesNotFit() =>
            CliResults.Failure(CliExitCode.Io, "definition-env-schema-report-bound", "/env-schema");
    }

    private static CliMachineDiagnostic TransformationDiagnostic(DefinitionSchemaTransformation transformation)
    {
        string location = "/schema/documents/" + transformation.DocumentOrdinal.ToString(CultureInfo.InvariantCulture)
            + transformation.Location;
        // The machine envelope bounds diagnostic pointers; retain the nearest representable schema ancestor.
        while (location.Length > 256 || location.Any(char.IsControl))
            location = location[..location.LastIndexOf('/')];
        return new(transformation.Code.ToLowerInvariant(), location, transformation.Classification switch
        {
            "unsupported" => "error",
            "advisory" or "discarded" => "warning",
            _ => "info"
        });
    }

    private static Task<CliCommandResult> PublishAsync(ICliPublicFilePreparation[] prepared, CliCommandResult result,
        CliOutcomeLedger ledger, CancellationToken cancellationToken) =>
        PublishAsync(prepared, result, ledger, null, cancellationToken);

    private static async Task<CliCommandResult> PublishAsync(ICliPublicFilePreparation[] prepared,
        CliCommandResult result, CliOutcomeLedger ledger, Func<CancellationToken, ValueTask>? recheck,
        CancellationToken cancellationToken)
    {
        bool cleanupFailed = false;
        try
        {
            foreach (ICliPublicFilePreparation artifact in prepared)
                await artifact.StageAsync(cancellationToken).ConfigureAwait(false);
            if (recheck is not null) await recheck(cancellationToken).ConfigureAwait(false);
            for (int index = 0; index < prepared.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ledger.Record(index, "unknown");
                try { ledger.Record(index, await prepared[index].CommitAsync(cancellationToken).ConfigureAwait(false) ? "written" : "none"); }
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
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { cleanupFailed = true; }
            }
            ledger.Cleanup(cleanupFailed ? "failed" : "completed");
        }
        return ledger.Preserve(cleanupFailed ? CliResults.Failure(CliExitCode.Io, "definition-cleanup-failed", "/source") : result);
    }

    private static JsonObject EnvironmentKeys(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fields = new JsonObject();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        string text = new UTF8Encoding(false, true).GetString(bytes.Span);
        foreach (string line in text.Split('\n'))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            int equals = trimmed.IndexOf('=');
            string key = equals < 0 ? "" : trimmed[..equals];
            if (key.StartsWith("export ", StringComparison.Ordinal)) key = key[7..];
            if (key.Length is < 1 or > 128 || !(char.IsAsciiLetter(key[0]) || key[0] == '_')
                || key.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_')
                || !keys.Add(key) || keys.Count > 1024)
                throw new DefinitionFileException("definition-env-example-invalid");
            bool secret = SecretTerms.Any(term => key.Contains(term, StringComparison.OrdinalIgnoreCase));
            fields[key] = new JsonObject
            {
                ["type"] = "string",
                ["x-configurator"] = new JsonObject { ["sensitivity"] = secret ? "secret" : "sensitive" }
            };
        }
        return fields;
    }

    private static byte[] Serialize(JsonObject source, bool yaml, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!yaml) return Encoding.UTF8.GetBytes(source.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        using JsonDocument document = JsonDocument.Parse(source.ToJsonString());
        var text = new StringBuilder();
        WriteYaml(document.RootElement, text, 0, cancellationToken);
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static void WriteYaml(JsonElement value, StringBuilder text, int indentation, CancellationToken cancellationToken)
    {
        foreach (JsonProperty property in value.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            text.Append(' ', indentation).Append(JsonSerializer.Serialize(property.Name)).Append(':');
            if (property.Value.ValueKind == JsonValueKind.Object && property.Value.EnumerateObject().Any())
            {
                text.Append('\n');
                WriteYaml(property.Value, text, indentation + 2, cancellationToken);
            }
            else text.Append(' ').Append(property.Value.GetRawText()).Append('\n');
        }
    }

    private static async ValueTask VerifyAnchorAsync(ICliAuthoringFiles files, int maximumBytes,
        string anchor, Definition definition, bool required,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!await files.ExistsAsync(anchor, cancellationToken).ConfigureAwait(false))
        {
            if (required) throw new DefinitionFileException("definition-anchor-missing");
            return;
        }
        using CliInputBuffer input = await files.ReadAsync(anchor, maximumBytes, cancellationToken).ConfigureAwait(false);
        Definition prior = DefinitionCodec.ParseJson(input.Bytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (prior.FamilyId != definition.FamilyId || prior.Revision != definition.Revision || prior.Digest != definition.Digest)
            throw new DefinitionFileException("definition-revision-conflict");
    }

    private static void RejectSourceDestination(string source, string destination, bool rejectDiscoveryCandidates = true)
    {
        if (destination == "-") throw new DefinitionFileException("definition-local-file-required");
        string path = Path.GetFullPath(destination);
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (path.Equals(Path.GetFullPath(source), comparison)
            || rejectDiscoveryCandidates && SourceNames.Any(name => name.Equals(Path.GetFileName(path), comparison)))
            throw new DefinitionFileException("definition-output-source-conflict");
    }

    private static async Task<CliCommandResult> DiffAsync(CliCommand command, CliInvocation invocation,
        CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        Definition baseline = (await CliDefinitionSource.LoadAsync(files, maximumBytes, command.Against!, true, cancellationToken).ConfigureAwait(false)).Definition;
        string candidatePath = await files.DiscoverSourceAsync(command.Root ?? ".", command.Source, cancellationToken).ConfigureAwait(false);
        Definition candidate = (await CliDefinitionSource.LoadAsync(files, maximumBytes, candidatePath, true, cancellationToken).ConfigureAwait(false)).Definition;

        DefinitionRevisionComparisonReport report = DefinitionRevisionComparison.Compare(baseline, candidate, cancellationToken);
        int behavioralCount = 0;
        int displayOnlyCount = 0;
        foreach (DefinitionRevisionChange item in report.Changes)
        {
            if (item.Impact == DefinitionRevisionImpactKind.Behavioral) behavioralCount++;
            else displayOnlyCount++;
        }

        const int maxItems = 256;
        CliMachineRevisionChange[] changes = report.Changes
            .Take(maxItems)
            .Select(change => new CliMachineRevisionChange(
                change.Impact == DefinitionRevisionImpactKind.Behavioral ? "behavioral" : "display-only",
                change.Category,
                change.Path.Length <= 256 ? change.Path : change.Path[..256],
                change.Detail is { Length: > 0 } detail
                    ? detail.Length <= 96 ? detail : detail[..96]
                    : null))
            .ToArray();

        var machineDiff = new CliMachineRevisionDiff(
            report.BaselineFamilyId.ToString("D"),
            report.BaselineRevision,
            report.BaselineDigest,
            report.CandidateFamilyId.ToString("D"),
            report.CandidateRevision,
            report.CandidateDigest,
            report.SameFamily,
            report.CanonicalIdentical,
            report.HasBehavioralChanges,
            report.HasDisplayOnlyChanges,
            behavioralCount,
            displayOnlyCount,
            report.Changes.Count,
            report.Changes.Count > maxItems,
            changes);

        return CliResults.Success() with
        {
            DefinitionDigest = candidate.Digest.Value,
            Preparation = "not-evaluated",
            RevisionDiff = machineDiff
        };
    }

    private static async Task<CliCommandResult> TestAsync(CliCommand command, CliInvocation invocation,
        CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        string sourcePath = await files.DiscoverSourceAsync(command.Root ?? ".", command.Source, cancellationToken).ConfigureAwait(false);
        Definition definition = (await CliDefinitionSource.LoadAsync(files, maximumBytes, sourcePath, true, cancellationToken).ConfigureAwait(false)).Definition;

        using CliInputBuffer fixtureInput = await files.ReadAsync(command.Fixtures!, maximumBytes, cancellationToken).ConfigureAwait(false);
        DefinitionFixtureDocument suite = DefinitionFixtureDocument.ParseJson(fixtureInput.Bytes);
        cancellationToken.ThrowIfCancellationRequested();

        DefinitionFixtureRunReport report = DefinitionFixtureRunner.Run(definition, suite, cancellationToken);
        CliMachineFixtureCase[] cases = report.Results
            .Select(result => new CliMachineFixtureCase(
                result.CaseId,
                result.Kind,
                result.Outcome switch
                {
                    DefinitionFixtureCaseOutcome.Passed => "passed",
                    DefinitionFixtureCaseOutcome.PassedExpectedRefusal => "passed-expected-refusal",
                    _ => "failed"
                },
                result.ExpectedRefusal,
                result.FailureCode,
                result.ObservedDiagnosticCodes.Take(32).ToArray(),
                result.ObservedArtifactIds.Take(64).ToArray()))
            .ToArray();

        var machineReport = new CliMachineFixtureReport(
            report.DefinitionDigest,
            report.FixtureDigest,
            report.EngineVersion,
            report.Scope,
            report.ClaimBoundary,
            report.Passed,
            report.TotalCases,
            report.PassedCases,
            report.FailedCases,
            report.ExpectedRefusalCases,
            cases);

        if (report.Passed)
        {
            return CliResults.Success() with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = "not-evaluated",
                FixtureReport = machineReport
            };
        }

        CliMachineDiagnostic[] diagnostics = report.Results
            .Select((item, index) => (item, index))
            .Where(pair => pair.item.Outcome == DefinitionFixtureCaseOutcome.Failed)
            .Select(pair => new CliMachineDiagnostic(
                pair.item.FailureCode ?? "fixture-case-failed",
                "/cases/" + pair.index.ToString(CultureInfo.InvariantCulture),
                "error"))
            .ToArray();

        return new(CliExitCode.Validation, diagnostics, [], CliResults.EmptyCoverage(),
            new("incomplete", ["fixture-failed"], []))
        {
            DefinitionDigest = definition.Digest.Value,
            Preparation = "not-evaluated",
            FixtureReport = machineReport
        };
    }

    private static string Anchor(string source, long revision) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!,
        "dist", "configurator", "revisions", revision.ToString(CultureInfo.InvariantCulture) + ".json");
    private static DefinitionAuthoringDocument Parse(ReadOnlyMemory<byte> bytes, bool yaml, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DefinitionAuthoringDocument document = yaml ? DefinitionAuthoringCodec.ParseYaml(bytes) : DefinitionAuthoringCodec.ParseJson(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }
    private static bool IsYaml(string path) => Path.GetExtension(path).ToLowerInvariant() is ".yaml" or ".yml";
    private static CliCommandResult Receipt(string kind, bool yaml, ReadOnlyMemory<byte> bytes, string status, string digest, string intent = "output") =>
        CliResults.Success([CliResults.Artifact(kind, yaml ? "application/yaml" : "application/json", bytes.Span, "public", intent, status)])
            with
        { DefinitionDigest = digest, Preparation = "ready" };
}
