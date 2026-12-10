using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using Configurator.Core.Environment;

namespace Configurator.Cli;


internal static class CliArtifactHandlers
{
    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        if (command.SourceFormat is not null)
            return await CliLocalPreparation.ExecuteAsync(command, invocation, ledger, cancellationToken);
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, cancellationToken);
        if (command.Operation is "bundle-check" or "bundle-create")
            return await BundleAsync(command, invocation, definition, ledger, cancellationToken);
        ArtifactDefinition? artifact = definition.Preparation.Artifacts.FirstOrDefault(item => item.Id == command.Artifact);
        if (artifact is null)
            return CliResults.Failure(CliExitCode.Validation, code: "artifact-unknown", path: "/artifact");
        if (command.Format is not null && artifact.Format.ToToken() != command.Format)
            return CliResults.Failure(CliExitCode.Usage, code: "artifact-format-mismatch", path: "/artifact");
        if (artifact.ApplySemantics == DefinitionTargetUpdateMode.Import && command.Operation == "create")
            return CliResults.Failure(CliExitCode.Blocked, code: "import-command-required", path: "/artifact");

        if (command.Operation is "check-existing" or "prefill")
            return await AssessExistingAsync(command, invocation, definition, artifact, ledger, cancellationToken);
        if (command.Operation == "compare")
            return await CompareAsync(command, invocation, definition, artifact, cancellationToken);

        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation,
            path: command.Answers ?? command.Input!, revision: command.InputRevision, cancellationToken);
        if (command.Operation == "import")
        {
            if (artifact.ApplySemantics != DefinitionTargetUpdateMode.Import
                || !definition.Preparation.Fields.Any(field => field.Id == command.RevisionField && field.Type == "string")
                || !CopiesRevision(definition, artifactId: artifact.Id,
                    @field: definition.Preparation.Fields.Single(field => field.Id == command.RevisionField).Name))
                return CliResults.Failure(CliExitCode.Blocked, "revision-projection-required");
            string revisionName = definition.Preparation.Fields.Single(field => field.Id == command.RevisionField).Name;
            if (answers.Values.TryGetValue(revisionName, out JsonElement supplied)
                && (supplied.ValueKind != JsonValueKind.String || supplied.GetString() != command.ExpectedRevision))
                return CliResults.Failure(CliExitCode.Validation, code: "revision-conflict", path: "/input");
            if (answers.Omitted.Any(path => path.Segments.Count == 1 && path.Segments[0] == revisionName))
                return CliResults.Failure(CliExitCode.Validation, code: "revision-conflict", path: "/input");
            var values = answers.Values.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            values[revisionName] = JsonSerializer.SerializeToElement(command.ExpectedRevision);
            answers = new(answers.InputRevision, values, answers.Omitted);
        }

        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, answers, cancellationToken);
        if (command.Operation == "import" && !validation.Fields.Any(field =>
            field.Id == command.RevisionField && field.IsActive && field.IsProvided && !field.HasError))
            return CliResults.Failure(CliExitCode.Blocked, "revision-projection-required");
        CliMachineCoverage coverage = new(
            coveredKeys: validation.Fields.Where(field => field.IsActive && field.IsProvided && !field.HasError).Select(field => field.Id),
            missingKeys: validation.Fields.Where(field => field.IsRequired && (!field.IsProvided || field.HasError)).Select(field => field.Id));
        if (!validation.IsReady)
        {
            bool missingOnly = validation.Diagnostics.All(item =>
                item.Severity == DefinitionDiagnosticSeverity.Warning || item.Code == "value-required");
            var readiness = new CliMachineReadiness("incomplete",
                missingKeys: coverage.MissingKeys.Count > 0 ? coverage.MissingKeys : ["input-invalid"], blockedKeys: []);
            return new(missingOnly ? CliExitCode.Incomplete : CliExitCode.Validation,
                validation.Diagnostics.Select(CliResults.Diagnostic).ToArray(),
                [], coverage, readiness)
            { DefinitionDigest = definition.Digest.Value, Preparation = "incomplete" };
        }
        DefinitionArtifactResult composed = DefinitionArtifactComposer.Compose(definition.Preparation, artifact.Id, answers, cancellationToken);
        if (!composed.Succeeded)
            return CliResults.Failure(CliExitCode.Validation, code: "artifact-composition-failed", path: "/input");
        using DefinitionArtifact output = composed.Artifact!;
        ReadOnlyMemory<byte> outputBytes = output.Bytes;
        try
        {
            if (command.Answers is not null && !await EquivalentInputAsync(
                invocation, command.Input!, artifact, outputBytes, cancellationToken))
                return CliResults.Failure(CliExitCode.Data, code: "artifact-projection-mismatch", path: "/input");
            if (command.Operation == "diff")
            {
                if (command.Answers is not null)
                {
                    bool equal = await EquivalentInputAsync(invocation, command.Baseline!, artifact, outputBytes, cancellationToken);
                    var compared = new CliMachineCoverage(coveredKeys: equal ? [artifact.Id] : [], missingKeys: equal ? [] : [artifact.Id]);
                    return CliResults.Success(coverage: compared);
                }
                AnswerSnapshot baseline = await CliIoOperations.AnswersAsync(invocation, command.Baseline!, command.InputRevision, cancellationToken);
                DefinitionArtifactResult previous = DefinitionArtifactComposer.Compose(definition.Preparation, artifact.Id, baseline, cancellationToken);
                if (!previous.Succeeded)
                    return CliResults.Failure(CliExitCode.Validation, code: "baseline-invalid", path: "/baseline");
                using DefinitionArtifact prior = previous.Artifact!;
                ReadOnlyMemory<byte> priorBytes = prior.Bytes;
                try
                {
                    bool same = priorBytes.Span.SequenceEqual(outputBytes.Span);
                    var facts = new CliMachineCoverage(coveredKeys: same ? [artifact.Id] : [], missingKeys: same ? [] : [artifact.Id]);
                    return CliResults.Success(coverage: facts);
                }
                finally { Clear(priorBytes); }
            }
            if (command.Operation == "coverage")
                return CliResults.Success(coverage: coverage);

            bool write = command.Operation is "create" or "import";
            var hostReadiness = new CliMachineReadiness("incomplete", missingKeys: ["host-validation-required"], blockedKeys: []);
            CliCommandResult result = CliResults.Success([new CliMachineArtifact(Kind: "definition-artifact", MediaType: output.MediaType,
                Digest: output.Digest.Value, Sensitivity: "restricted", coverage, hostReadiness,
                PathIntent: write ? CliResults.PathIntent(command.Output) : "input",
                WriteStatus: write ? command.DryRun ? "planned" : "not-attempted" : "none") { Id = artifact.Id }], coverage, hostReadiness)
                with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = "ready",
                Diagnostics = validation.Diagnostics.Select(CliResults.Diagnostic).ToArray()
            };
            if (command.Output == "-") return CliResults.Failure(CliExitCode.Blocked, code: "restricted-stdout", path: "/output");
            if (!write || command.DryRun) return result;
            ledger.Plan(invocation, command, result);
            cancellationToken.ThrowIfCancellationRequested();
            ledger.BeginPublication();
            CliPublicationResult publication = await invocation.Io.Output.WriteArtifactAsync(command.Output!,
                artifact.Format == DefinitionArtifactFormat.Dotenv ? ArtifactKind.Environment : ArtifactKind.Configuration,
                outputBytes, invocation.Io.MaximumBytes, cancellationToken);
            return ledger.Apply(publication, result);
        }
        finally { Clear(outputBytes); }
    }

    private static async Task<CliCommandResult> CompareAsync(CliCommand command, CliInvocation invocation,
        Definition definition, ArtifactDefinition artifact, CancellationToken cancellationToken)
    {
        AnswerSnapshot? context = command.Answers is null ? null
            : await CliIoOperations.AnswersAsync(invocation, path: command.Answers, revision: command.InputRevision, cancellationToken);
        using CliInputBuffer source = await CliIoOperations.ReadAsync(invocation, command.Input!, cancellationToken);
        using DefinitionImportAssessment<DefinitionImportReport> assessment = DefinitionImport.Inspect(definition, artifact.Id, source.Bytes,
            context, cancellationToken);
        DefinitionImportReport report = assessment.Report;
        string compatibility = report.Compatibility switch
        {
            DefinitionImportCompatibility.Compatible => "compatible",
            DefinitionImportCompatibility.ChangesRequired => "changes-required",
            DefinitionImportCompatibility.Incomplete => "incomplete",
            DefinitionImportCompatibility.Unsupported => "unsupported",
            DefinitionImportCompatibility.InvalidInput => "invalid-input",
            _ => throw new InvalidOperationException("assessment-classification")
        };
        CliExitCode exit = report.Compatibility switch
        {
            DefinitionImportCompatibility.InvalidInput => CliExitCode.Data,
            DefinitionImportCompatibility.Unsupported => CliExitCode.Blocked,
            DefinitionImportCompatibility.ChangesRequired => CliExitCode.Validation,
            _ when !report.CoverageComplete || !report.InventoryComplete => CliExitCode.Incomplete,
            DefinitionImportCompatibility.Incomplete => CliExitCode.Incomplete,
            _ => CliExitCode.Success
        };
        CliMachineFinding[] findings = report.Findings.Select(finding => new CliMachineFinding(
            Classification: finding.Kind switch
            {
                DefinitionImportFindingKind.MissingRequired => "missing-required",
                DefinitionImportFindingKind.InvalidSuppliedValue => "invalid-supplied-value",
                DefinitionImportFindingKind.UnrecognizedInput => "unrecognized-input",
                DefinitionImportFindingKind.StructuralOutputChange => "structural-output-change",
                DefinitionImportFindingKind.Unassessed => "unassessed",
                DefinitionImportFindingKind.ContextDerivedValue => "context-derived-value",
                DefinitionImportFindingKind.Advisory => "advisory",
                _ => throw new InvalidOperationException("assessment-finding")
            }, Code: finding.Code,
            finding.Source is { } location ? new(Array.AsReadOnly(location.Ordinals.ToArray())) : null,
            finding.Schema is { } schema ? new(schema.FieldId, BoundedSchemaPath(schema.RelativePath)) : null))
            .OrderBy(item => item.Classification, StringComparer.Ordinal)
            .ThenBy(item => item.Code, StringComparer.Ordinal)
            .ThenBy(item => JsonSerializer.Serialize(item.Schema, CliJsonContext.Default.CliMachineFindingSchema), StringComparer.Ordinal)
            .ThenBy(item => JsonSerializer.Serialize(item.Source, CliJsonContext.Default.CliMachineFindingSource), StringComparer.Ordinal)
            .ToArray();
        return new(exit, report.ExecutionCompleted ? [] : [new(Code: report.Code, Path: "/input", Severity: "error")],
            [], CliResults.EmptyCoverage(), new("unassessed", missingKeys: [], blockedKeys: []))
        {
            DefinitionDigest = report.DefinitionDigest,
            Completion = report.ExecutionCompleted ? "completed" : "failed",
            Preparation = "not-evaluated",
            Assessment = new(DefinitionDigest: report.DefinitionDigest, ArtifactId: artifact.Id, Compatibility: compatibility,
                Coverage: report.CoverageComplete ? "complete" : "incomplete", Inventory: report.InventoryComplete ? "complete" : "stopped",
                Autofill: report.AutofillEligible ? "eligible" : "ineligible", report.RetainedFindingCount, report.TotalFindingCount)
            { Findings = Array.AsReadOnly(findings) }
        };
    }

    // Long declared paths navigate to a safe enclosing schema, never a private imported key.
    private static ReadOnlyCollection<string> BoundedSchemaPath(IReadOnlyList<string> path)
    {
        var result = new List<string>();
        int characters = 0;
        foreach (string segment in path.Take(32))
        {
            if (segment.Length > 256 - characters) break;
            characters += segment.Length;
            result.Add(segment);
        }
        return result.AsReadOnly();
    }

    private static async Task<CliCommandResult> AssessExistingAsync(CliCommand command, CliInvocation invocation,
        Definition definition, ArtifactDefinition artifact, CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        AnswerSnapshot current = command.Answers is null
            ? new(long.Parse(command.InputRevision, CultureInfo.InvariantCulture),
                new Dictionary<string, JsonElement>(StringComparer.Ordinal))
            : await CliIoOperations.AnswersAsync(invocation, path: command.Answers, revision: command.InputRevision, cancellationToken);
        using CliInputBuffer source = await CliIoOperations.ReadAsync(invocation, command.Input!, cancellationToken);
        using DefinitionImportAssessment<DefinitionImportReport> assessment = DefinitionImport.Inspect(definition, artifact.Id, source.Bytes,
            current, cancellationToken);
        DefinitionImportResult result = assessment.AssessAutofill(current, cancellationToken: cancellationToken);
        if (!result.Succeeded)
            return CliResults.Failure(result.Code == "answer-conflict" ? CliExitCode.Validation
                : result.Code == "inverse-unsupported" || result.Code == "import-unsupported"
                    ? CliExitCode.Blocked : CliExitCode.Data, code: result.Code, path: "/input");

        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, result.Answers!, cancellationToken);
        var coverage = new CliMachineCoverage(
            coveredKeys: validation.Fields.Where(field => field.IsActive && field.IsProvided && !field.HasError)
                .Select(field => field.Id),
            missingKeys: validation.Fields.Where(field => field.IsRequired && (!field.IsProvided || field.HasError))
                .Select(field => field.Id));
        var readiness = validation.IsReady ? CliResults.Ready()
            : new CliMachineReadiness("incomplete", missingKeys: coverage.MissingKeys, blockedKeys: []);
        if (command.Operation == "check-existing")
            return CliResults.Success(coverage: coverage, readiness: readiness) with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = validation.IsReady ? "ready" : "incomplete"
            };

        if (command.Output == "-")
            return CliResults.Failure(CliExitCode.Blocked, code: "restricted-stdout", path: "/output");
        byte[] bytes = AnswerSnapshotCodec.Serialize(result.Answers!);
        try
        {
            CliCommandResult receipt = CliResults.Success([CliResults.Artifact(kind: "answer-snapshot", mediaType: "application/json", bytes,
                sensitivity: "restricted", pathIntent: CliResults.PathIntent(command.Output),
                writeStatus: command.DryRun ? "planned" : "not-attempted", coverage, readiness)], coverage, readiness)
                with
            { DefinitionDigest = definition.Digest.Value, Preparation = validation.IsReady ? "ready" : "incomplete" };
            if (command.DryRun) return receipt;
            ledger.Plan(invocation, command, receipt);
            cancellationToken.ThrowIfCancellationRequested();
            ledger.BeginPublication();
            return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.Configuration, bytes,
                invocation.Io.MaximumBytes, cancellationToken), receipt);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static async Task<CliCommandResult> BundleAsync(CliCommand command, CliInvocation invocation,
        Definition definition, CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        string[] ids = command.Artifacts!;
        if (definition.Preparation.Artifacts.Any(item => ids.Contains(item.Id, StringComparer.Ordinal)
            && item.ApplySemantics == DefinitionTargetUpdateMode.Import))
            return CliResults.Failure(CliExitCode.Blocked, code: "import-command-required", path: "/artifacts");
        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation, command.Input!, command.InputRevision, cancellationToken);
        if (command.Operation == "bundle-create" && command.Draft)
            return await DraftBundleAsync(command, invocation, definition, ids, answers, ledger, cancellationToken);

        using DefinitionBundleResult bundle = DefinitionBundleComposer.Compose(definition.Preparation, ids, answers, cancellationToken);
        if (!bundle.Succeeded)
            return new(CliExitCode.Validation,
                bundle.Diagnostics.Select(CliResults.Diagnostic).ToArray(),
                [], CliResults.EmptyCoverage(), new("incomplete", missingKeys: ["input-invalid"], blockedKeys: []))
            { DefinitionDigest = definition.Digest.Value, Preparation = "incomplete" };

        bool inspectedOnly = command.Operation == "bundle-check" || command.DryRun;
        var planned = CliResults.Success(bundle.Artifacts.Select(artifact =>
            new CliMachineArtifact(Kind: "definition-artifact", MediaType: artifact.MediaType, Digest: artifact.Digest.Value, Sensitivity: "restricted",
                CliResults.EmptyCoverage(), CliResults.Ready(), PathIntent: CliResults.PathIntent(command.Output),
                WriteStatus: command.Operation == "bundle-check" ? "none" : command.DryRun ? "planned" : "not-attempted")
            { Id = artifact.ArtifactId }).ToArray(),
            new(coveredKeys: bundle.Artifacts.Select(item => item.ArtifactId), missingKeys: []),
            new("incomplete", missingKeys: ["host-validation-required"], blockedKeys: [])) with
        {
            DefinitionDigest = definition.Digest.Value,
            Preparation = "ready",
            Diagnostics = bundle.Diagnostics.Select(CliResults.Diagnostic).ToArray()
        };
        if (inspectedOnly) return planned;
        ledger.Plan(invocation, command, planned);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteBundleAsync(bundle.Artifacts, command.Output!,
            invocation.Io.MaximumBytes, ledger.Record, cancellationToken), planned, blockedRejections: true);
    }

    private static async Task<CliCommandResult> DraftBundleAsync(CliCommand command, CliInvocation invocation,
        Definition definition, string[] ids, AnswerSnapshot answers, CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        using DefinitionDraftBundleResult draftBundle = DefinitionDraftArtifactComposer.ComposeBundle(definition.Preparation, ids, answers, cancellationToken);
        if (!draftBundle.Succeeded)
            return new(CliExitCode.Validation,
                draftBundle.Diagnostics.Select(CliResults.Diagnostic).ToArray(),
                [], CliResults.EmptyCoverage(), new("incomplete", missingKeys: ["input-invalid"], blockedKeys: []))
            { DefinitionDigest = definition.Digest.Value, Preparation = "incomplete" };

        Dictionary<string, string[]> deferredByArtifact = draftBundle.Completions
            .GroupBy(item => item.ArtifactId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => string.IsNullOrEmpty(item.FieldPath) ? "/" : item.FieldPath)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.Ordinal);
        bool hasDeferred = draftBundle.Completions.Count > 0;
        CliMachineDiagnostic[] diagnostics = draftBundle.Completions
            .Select(item => string.IsNullOrEmpty(item.FieldPath) ? "/" : item.FieldPath)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(path => new CliMachineDiagnostic(Code: "secret-deferred", Path: path, Severity: "warning"))
            .Concat(draftBundle.Diagnostics.Select(CliResults.Diagnostic))
            .ToArray();
        string[] usableIds = draftBundle.Artifacts
            .Where(artifact => !deferredByArtifact.ContainsKey(artifact.ArtifactId))
            .Select(artifact => artifact.ArtifactId)
            .ToArray();
        string[] deferredArtifactIds = draftBundle.Artifacts
            .Where(artifact => deferredByArtifact.ContainsKey(artifact.ArtifactId))
            .Select(artifact => artifact.ArtifactId)
            .ToArray();
        CliMachineArtifact[] plannedArtifacts = draftBundle.Artifacts.Select(artifact =>
        {
            bool deferred = deferredByArtifact.TryGetValue(artifact.ArtifactId, out string[]? deferredFields);
            return new CliMachineArtifact(Kind: "definition-artifact", MediaType: artifact.MediaType, Digest: artifact.Digest.Value, Sensitivity: "restricted",
                deferred ? new CliMachineCoverage([], deferredFields!) : CliResults.EmptyCoverage(),
                deferred ? new CliMachineReadiness("incomplete", missingKeys: ["secret-deferred"], blockedKeys: []) : CliResults.Ready(),
                PathIntent: CliResults.PathIntent(command.Output),
                WriteStatus: command.DryRun ? "planned" : "not-attempted")
            {
                Id = artifact.ArtifactId,
                Completeness = deferred ? "deferred" : "complete",
                DeferredFieldCount = deferred ? deferredFields!.Length : 0
            };
        }).ToArray();

        string[] missingReasons = hasDeferred
            ? ["secret-deferred", "host-validation-required"]
            : ["host-validation-required"];
        var planned = new CliCommandResult(CliExitCode.Success, diagnostics, plannedArtifacts,
            new CliMachineCoverage(coveredKeys: usableIds, missingKeys: deferredArtifactIds),
            new CliMachineReadiness("incomplete", missingKeys: missingReasons, blockedKeys: []))
        {
            DefinitionDigest = definition.Digest.Value,
            Preparation = hasDeferred ? "incomplete" : "ready"
        };
        if (command.DryRun) return planned;
        ledger.Plan(invocation, command, planned);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteBundleAsync(draftBundle.Artifacts, command.Output!,
            invocation.Io.MaximumBytes, ledger.Record, cancellationToken), planned, blockedRejections: true);
    }

    private static async Task<bool> EquivalentInputAsync(CliInvocation invocation, string path,
        ArtifactDefinition artifact, ReadOnlyMemory<byte> expected, CancellationToken cancellationToken)
    {
        using CliInputBuffer candidate = await CliIoOperations.ReadAsync(invocation, path, cancellationToken);
        return await EquivalentAsync(artifact, source: candidate.Bytes, expected: expected, cancellationToken);
    }

    private static void Clear(ReadOnlyMemory<byte> bytes)
    {
        if (MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> segment))
            CryptographicOperations.ZeroMemory(segment.AsSpan());
    }

    private static bool CopiesRevision(Definition definition, string artifactId, string field)
    {
        using JsonDocument document = JsonDocument.Parse(definition.CanonicalBytes);
        JsonElement projection = document.RootElement.GetProperty("artifacts").EnumerateArray()
            .First(item => item.GetProperty("id").GetString() == artifactId).GetProperty("projection");
        if (projection.GetProperty("op").GetString() == "copy" && !projection.TryGetProperty("when", out _))
        {
            JsonElement rootReference = projection.GetProperty("reference");
            return rootReference.GetProperty("scope").GetString() == "root" && rootReference.GetProperty("path").GetString() == "";
        }
        // An unconditional top-level copy ensures the option is actually emitted.
        return projection.GetProperty("op").GetString() == "object"
            && projection.GetProperty("members").EnumerateObject().Any(member =>
                member.Value.GetProperty("op").GetString() == "copy"
                && member.Value.GetProperty("reference").GetProperty("scope").GetString() == "root"
                && member.Value.GetProperty("reference").GetProperty("path").GetString() == DefinitionPath.FromSegments([field]).ToPointer()
                && !member.Value.TryGetProperty("when", out _))
            && !projection.TryGetProperty("when", out _);
    }

    private static async Task<bool> EquivalentAsync(ArtifactDefinition artifact, ReadOnlyMemory<byte> source,
        ReadOnlyMemory<byte> expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string format = artifact.Format.ToToken();
        if (format == "markdown") return source.Span.SequenceEqual(expected.Span);
        if (format == "dotenv")
        {
            EnvironmentDestinationDialect dialect = artifact.EnvironmentDialect ?? EnvironmentDestinationDialect.DockerRun;
            DotenvParseResult candidate = DotenvCodec.Parse(source, dialect, cancellationToken: cancellationToken);
            DotenvParseResult reference = DotenvCodec.Parse(expected, dialect, cancellationToken: cancellationToken);
            if (!candidate.Succeeded || !reference.Succeeded) throw new JsonException();
            return candidate.Document!.Entries
                .OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => (entry.Key, entry.Value))
                .SequenceEqual(reference.Document!.Entries.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                    .Select(entry => (entry.Key, entry.Value)));
        }
        if (format == "json")
        {
            using JsonDocument candidate = JsonDocument.Parse(source, new JsonDocumentOptions { MaxDepth = 32 });
            using JsonDocument reference = JsonDocument.Parse(expected, new JsonDocumentOptions { MaxDepth = 32 });
            int nodes = 0;
            int characters = 0;
            Check(candidate.RootElement);
            return JsonElement.DeepEquals(element1: candidate.RootElement, element2: reference.RootElement);

            void Check(JsonElement value)
            {
                if (++nodes > 65_536) throw new JsonException();
                switch (value.ValueKind)
                {
                    case JsonValueKind.Object:
                        var names = new HashSet<string>(StringComparer.Ordinal);
                        foreach (JsonProperty property in value.EnumerateObject())
                        {
                            if (!names.Add(property.Name) || names.Count > 4096) throw new JsonException();
                            Charge(property.Name);
                            Check(property.Value);
                        }
                        break;
                    case JsonValueKind.Array:
                        if (value.GetArrayLength() > 4096) throw new JsonException();
                        foreach (JsonElement child in value.EnumerateArray()) Check(child);
                        break;
                    case JsonValueKind.String: Charge(value.GetString()!); break;
                    default: Charge(value.GetRawText()); break;
                }
            }
            void Charge(string value)
            {
                characters += value.Length;
                if (value.Length > 65_536 || characters > 1024 * 1024) throw new JsonException();
            }
        }
        var compiler = new CompositionCompiler();
        CompositionSource candidateSource = format == "yaml"
            ? new CompositionYamlSource(source) : new CompositionJsonSource(source);
        CompositionSource referenceSource = format == "yaml"
            ? new CompositionYamlSource(expected) : new CompositionJsonSource(expected);
        CompositionResult candidateResult = await compiler.CompileAsync(candidateSource, cancellationToken);
        CompositionResult referenceResult = await compiler.CompileAsync(referenceSource, cancellationToken);
        if (!candidateResult.Succeeded || !referenceResult.Succeeded) throw new JsonException();
        return JsonElement.DeepEquals(element1: candidateResult.Artifact!.Value, element2: referenceResult.Artifact!.Value);
    }
}

