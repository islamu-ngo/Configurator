using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Artifacts.Composition;
using Configurator.Core;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using static Configurator.Cli.CliDefinitionAuthoring;

namespace Configurator.Cli;

internal static class CliDefinitionHandlers
{
    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (command.SourceFormat is not null)
                return await CliLocalPreparation.ExecuteAsync(command, invocation, ledger, cancellationToken);
            if (command.Operation == "init") return await CliDefinitionInitializationHandler.ExecuteAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (command.Operation == "answer-schema") return await AnswerSchemaAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (command.Operation == "diff") return await DiffAsync(command, invocation, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (command.Operation == "test") return await CliDefinitionFixtureHandler.ExecuteAsync(command, invocation, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
            int maximumBytes = invocation.Io.MaximumBytes;
            string source = await files.DiscoverSourceAsync(root: command.Root ?? ".", source: command.Source, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            var input = await CliDefinitionSource.LoadAsync(files, maximumBytes, source, acceptRuntime: false, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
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
                CliCommandResult revisedResult = Receipt("authoring-source", yaml, revised, status: "not-attempted", digest: revisedDefinition.Digest.Value);
                ledger.Plan(invocation, command, revisedResult);
                using ICliPublicFilePreparation candidate = files.PrepareCreate(command.Output, revised, maximumBytes, acceptIdentical: false);
                return await PublishAsync([candidate], revisedResult, ledger,
                    ct => input.RecheckAsync(files, source, maximumBytes, ct), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            }
            await VerifyAnchorAsync(files, maximumBytes, anchor, definition, @required: false, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (command.Against is not null) await VerifyAnchorAsync(files, maximumBytes, command.Against, definition, @required: true, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (command.Operation == "check")
                return Receipt("compiled-definition", yaml: false, definition.CanonicalBytes, status: "none", digest: definition.Digest.Value, intent: "input");
            if (command.Operation == "lint")
                return Lint(definition, quality: command.Quality, strict: command.Strict, cancellationToken);
            string destination = command.Output ?? anchor;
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
            ledger.Plan(invocation, command, result);
            using ICliPublicFilePreparation canonical = files.PrepareCreate(destination, definition.CanonicalBytes, maximumBytes, acceptIdentical: true);
            using ICliPublicFilePreparation? idMap = command.IdMap is null ? null : files.PrepareCreate(command.IdMap, map!, maximumBytes, acceptIdentical: true);
            return await PublishAsync(idMap is null ? [canonical] : [canonical, idMap], result, ledger,
                input.Project is null ? null : ct => input.RecheckAsync(files, source, maximumBytes, ct), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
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
            CliCommandResult failure = CliResults.Failure(CliExitCode.Data, code: code, path: "/source");
            if (exception.Span is { } span)
                failure = failure with
                {
                    Diagnostics = [new(Code: code, Path: "/source", Severity: "error")
                    { Source = new("", DocumentIndex: span.DocumentIndex, StartLine: span.StartLine, StartColumn: span.StartColumn, EndLine: span.EndLine, EndColumn: span.EndColumn) }]
                };
            return ledger.Preserve(failure);
        }
        catch (DefinitionFileException exception) { return ledger.Preserve(CliResults.Failure(CliExitCode.Data, code: exception.Code, path: "/source")); }
        catch (DefinitionSchemaImportException exception)
        {
            var diagnostics = new[] { new CliMachineDiagnostic(Code: exception.Code, Path: "/schema", Severity: "error") }
                .Concat(exception.Transformations.Select(CliDefinitionInitializationHandler.TransformationDiagnostic)).ToArray();
            return new(CliExitCode.Data, diagnostics, [], CliResults.EmptyCoverage(), new("incomplete", missingKeys: ["schema-review-required"], blockedKeys: []));
        }
        catch (DefinitionException exception)
        {
            DefinitionAuthoringDiagnostic diagnostic = exception.ToAuthoringDiagnostic();
            CliMachineSourceLocation? source = diagnostic.SourceSpan is { } span && diagnostic.SchemaPath is { } path
                ? new(path, DocumentIndex: span.DocumentIndex, StartLine: span.StartLine, StartColumn: span.StartColumn, EndLine: span.EndLine, EndColumn: span.EndColumn) : null;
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
        catch (DecoderFallbackException) { return CliResults.Failure(CliExitCode.Data, code: "definition-source-invalid", path: "/source"); }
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
                inventory.Add(new(Kind: "option", Id: path, SchemaPointer: path, Conditional: false)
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
                    inventory.Add(new(Kind: "next-action", Id: actionPath, SchemaPointer: actionPath, action.ProposedWhen is not null)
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
                inventory.Add(new(Kind: "suggestion", Id: path, SchemaPointer: path, source.When is not null)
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
            return CliResults.Failure(CliExitCode.Data, code: "workflow-digest-mismatch", path: "/source");
        if (command.Offset > ordered.Length)
            return CliResults.Failure(CliExitCode.Data, code: "workflow-offset-invalid", path: "/source");
        var page = new CliMachineWorkflow(
            Offset: command.Offset,
            Limit: command.Limit,
            Total: ordered.Length,
            digest,
            OptionCount: options,
            NextActionCount: actions,
            SuggestionCount: suggestions,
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
                return CliResults.Failure(CliExitCode.Data, code: "workflow-item-unencodable", path: "/source");
            page = page with { Items = page.Items.SkipLast(1).ToArray() };
        }

        static string Escape(string token) => token.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
            .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);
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
            string pointer = "/configuration/properties/" + field.Name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
                .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);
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
                Id: field.Id,
                SchemaPointer: pointer,
                Kind: node.JsonType,
                Nullable: node.IsNullable,
                Required: field.Required,
                Sensitivity: CliResults.Lower(field.Sensitivity),
                Detail: CliResults.Lower(field.Disclosure),
                PolicyDeclared: node.Secret is not null,
                ConditionalActivation: conditionalActivation,
                ConditionalRequirement: conditionalRequirement,
                HasChoices: node.OptionMetadata.Count > 0,
                CliResults.Lower(reach.GetReach(DefinitionPath.FromSegments([field.Name]))))
            {
                Acquisition = acquisition
            });
        }

        string digest = ArtifactDigest.Compute(Encoding.UTF8.GetBytes("describe\0" + definition.Digest.Value
            + (command.Tag is null ? "" : "\0tag\0" + command.Tag))).Value;
        if (command.Offset > 0 && command.ExpectedDetailDigest != digest
            || command.ExpectedDetailDigest is not null && command.ExpectedDetailDigest != digest)
            return CliResults.Failure(CliExitCode.Data, code: "describe-digest-mismatch", path: "/source");
        if (command.Offset > fields.Count)
            return CliResults.Failure(CliExitCode.Data, code: "describe-offset-invalid", path: "/source");

        int limit = Math.Clamp(value: command.Limit, min: 1, max: 16);
        string[] artifactIds = definition.Preparation.Artifacts.Select(static item => item.Id).ToArray();
        var page = new CliMachineDefinitionDescription(
            definition.FamilyId.ToString("D"),
            definition.Revision,
            DefinitionDigest: definition.Digest.Value,
            ApplicationId: definition.ApplicationId,
            Profile: DefinitionProfile.Id,
            RequiredCapabilities: definition.Preparation.RequiredCapabilities,
            ArtifactIds: artifactIds,
            Locales: definition.Preparation.Locales,
            ApplicationVersions: definition.ApplicationVersions,
            EntryPoints: definition.EntryPoints,
            Offset: command.Offset,
            Limit: limit,
            Total: fields.Count,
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
                return CliResults.Failure(CliExitCode.Data, code: "describe-item-unencodable", path: "/source");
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
            .ConfigureAwait(continueOnCapturedContext: false);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = Encoding.UTF8.GetBytes(DefinitionAnswerSchemaGenerator.Generate(definition, command.Tag));
        CliCommandResult result = CliResults.Success([CliResults.Artifact(kind: "answer-schema", mediaType: "application/schema+json", bytes,
            sensitivity: "public", pathIntent: CliResults.PathIntent(command.Output), writeStatus: command.DryRun ? "planned" : "not-attempted")]) with
        { DefinitionDigest = definition.Digest.Value, Preparation = "ready", TagView = command.Tag };
        if (command.DryRun) return result;
        ledger.Plan(invocation, command, result);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.PublicTemplate,
            bytes, invocation.Io.MaximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false), result);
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
            if (keywords.TryGetProperty("default", out _)) Warn(code: "default-is-descriptive", path: current.Path + "/default");
            if (keywords.TryGetProperty("format", out JsonElement format) && !DefinitionFormatValidator.IsKnown(format.GetString()!))
                Warn(code: "format-is-advisory", path: current.Path + "/format");
            foreach ((string name, DefinitionNode child) in current.Node.Properties.Reverse())
                pending.Push((child, current.Path + "/properties/" + name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
                    .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal)));
            if (current.Node.Items is { } items) pending.Push((items, current.Path + "/items"));
            if (current.Node.AdditionalProperties is { } map) pending.Push((map, current.Path + "/additionalProperties"));
            for (int index = current.Node.Variants.Count - 1; index >= 0; index--)
                pending.Push((current.Node.Variants[index], current.Path + "/oneOf/" + index.ToString(CultureInfo.InvariantCulture)));
        }
        if (quality)
            foreach (DefinitionQualityAdvisory advisory in DefinitionQualityLinter.Lint(definition.Preparation, cancellationToken))
                Warn(code: advisory.Code, path: advisory.SchemaPath);
        for (int index = 0; index < definition.Preparation.Artifacts.Count && !limited; index++)
        {
            ArtifactDefinition artifact = definition.Preparation.Artifacts[index];
            string path = "/artifacts/" + index.ToString(CultureInfo.InvariantCulture);
            if (artifact.ApplySemantics == DefinitionTargetUpdateMode.Unspecified) Warn(code: "target-update-unspecified", path: path + "/targetUpdateMode");
            if (artifact.Restart == DefinitionRestartRequirement.Unspecified) Warn(code: "restart-unspecified", path: path + "/restartRequirement");
        }
        bool strictFailure = !limited && strict && diagnostics.Count > 0;
        return Receipt("compiled-definition", yaml: false, definition.CanonicalBytes, status: "none", digest: definition.Digest.Value, intent: "input") with
        {
            Exit = limited || strictFailure ? CliExitCode.Data : CliExitCode.Success,
            Diagnostics = diagnostics.OrderBy(item => item.Source?.SchemaPath, StringComparer.Ordinal)
                .ThenBy(item => item.Code, StringComparer.Ordinal).ToArray(),
            Readiness = limited ? new("incomplete", missingKeys: ["lint-report-limit"], blockedKeys: [])
                : strictFailure ? new("incomplete", missingKeys: ["lint-strict-warnings"], blockedKeys: [])
                : CliResults.Ready(),
            Preparation = limited || strictFailure ? "incomplete" : "ready"
        };

        void Warn(string code, string path)
        {
            if (limited) return;
            if (diagnostics.Count == 4095)
            {
                diagnostics.Add(new(Code: "lint-report-limit", Path: "/source", Severity: "error"));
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
                ? new(path, DocumentIndex: span.DocumentIndex, StartLine: span.StartLine, StartColumn: span.StartColumn, EndLine: span.EndLine, EndColumn: span.EndColumn) : null;
            diagnostics.Add(new(Code: code, Path: "/source", Severity: "warning") { Source = source });
        }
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

    private static async Task<CliCommandResult> DiffAsync(CliCommand command, CliInvocation invocation,
        CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        Definition baseline = (await CliDefinitionSource.LoadAsync(files, maximumBytes, command.Against!, acceptRuntime: true, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)).Definition;
        string candidatePath = await files.DiscoverSourceAsync(root: command.Root ?? ".", source: command.Source, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        Definition candidate = (await CliDefinitionSource.LoadAsync(files, maximumBytes, candidatePath, acceptRuntime: true, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)).Definition;

        DefinitionRevisionComparisonReport report = DefinitionRevisionComparison.Compare(baseline: baseline, candidate: candidate, cancellationToken);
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
                Impact: change.Impact == DefinitionRevisionImpactKind.Behavioral ? "behavioral" : "display-only",
                Category: change.Category,
                SchemaPath: change.Path.Length <= 256 ? change.Path : change.Path[..256],
                Detail: change.Detail is { Length: > 0 } detail
                    ? detail.Length <= 96 ? detail : detail[..96]
                    : null))
            .ToArray();

        var machineDiff = new CliMachineRevisionDiff(
            report.BaselineFamilyId.ToString("D"),
            report.BaselineRevision,
            BaselineDigest: report.BaselineDigest,
            CandidateFamilyId: report.CandidateFamilyId.ToString("D"),
            report.CandidateRevision,
            report.CandidateDigest,
            SameFamily: report.SameFamily,
            CanonicalIdentical: report.CanonicalIdentical,
            HasBehavioralChanges: report.HasBehavioralChanges,
            HasDisplayOnlyChanges: report.HasDisplayOnlyChanges,
            BehavioralCount: behavioralCount,
            DisplayOnlyCount: displayOnlyCount,
            TotalChanges: report.Changes.Count,
            report.Changes.Count > maxItems,
            changes);

        return CliResults.Success() with
        {
            DefinitionDigest = candidate.Digest.Value,
            Preparation = "not-evaluated",
            RevisionDiff = machineDiff
        };
    }

    private static string Anchor(string source, long revision) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!,
        "dist", "configurator", "revisions", revision.ToString(CultureInfo.InvariantCulture) + ".json");
}
