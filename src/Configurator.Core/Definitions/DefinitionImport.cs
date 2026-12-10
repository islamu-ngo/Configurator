namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;
using Configurator.Core.Environment;

public static class DefinitionImport
{
    public static DefinitionEditableProjection CaptureEditableScope(PreparationDefinition definition, string artifactId,
        AnswerSnapshot answers, CancellationToken cancellationToken = default) =>
        DefinitionEditableProjection.Capture(definition, artifactId, answers, cancellationToken);

    /// <summary>Resolves strict inverse support under the captured answers; deployment destinations require explicit context.</summary>
    public static DefinitionImportCapability GetCapability(PreparationDefinition definition, string artifactId,
        AnswerSnapshot? context = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        try
        {
            var compiled = DefinitionImportWork.CompleteSynchronously(
                DefinitionImportProjection.CompileAsync(definition, artifactId, new(CancellationToken.None), context));
            return new(compiled.Projection is not null, compiled.Code);
        }
        catch (DefinitionImportLimitException) { return new(supported: false, "inverse-limit"); }
    }

    public static bool CanImport(PreparationDefinition definition, string artifactId, AnswerSnapshot? context = null) =>
        GetCapability(definition, artifactId, context).StrictAutofillSupported;

    /// <summary>Inspects one ordinary artifact under captured context without initializing imported values or mutating the workspace.</summary>
    public static DefinitionImportAssessment<DefinitionImportReport> Inspect(Definition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context = null, CancellationToken cancellationToken = default) =>
        DefinitionImportWork.CompleteSynchronously(InspectPackedAsync(definition, artifactId, bytes, context, null, cancellationToken));

    /// <summary>Yields before inspection and in bounded traversal, normalization and materialization slices; completed callbacks keep execution synchronous.</summary>
    public static ValueTask<DefinitionImportAssessment<DefinitionImportReport>> InspectAsync(Definition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, Func<CancellationToken, ValueTask> cooperativeYield,
        AnswerSnapshot? context = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cooperativeYield);
        return InspectPackedAsync(definition, artifactId, bytes, context, cooperativeYield, cancellationToken);
    }

    private static async ValueTask<DefinitionImportAssessment<DefinitionImportReport>> InspectPackedAsync(Definition packed, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context, Func<CancellationToken, ValueTask>? cooperativeYield,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(packed);
        var scan = await InspectCoreAsync(packed.Preparation, artifactId, bytes, context, cooperativeYield, cancellationToken);
        var report = new DefinitionImportReport(packed, scan.Facts());
        return new(report, packed.Preparation, scan.Evidence, scan.Refusal, context?.InputRevision);
    }

    /// <summary>Reviews recoverable input without issuing a release-bound report.</summary>
    public static async ValueTask<DefinitionImportAssessment<DefinitionImportFacts>> ReviewAsync(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context, Func<CancellationToken, ValueTask>? cooperativeYield,
        CancellationToken cancellationToken)
    {
        var scan = await InspectCoreAsync(definition, artifactId, bytes, context, cooperativeYield, cancellationToken);
        return new(scan.Facts(), definition, scan.Evidence, scan.Refusal, context?.InputRevision);
    }

    private sealed class Inspection(string artifactId, string code, DefinitionImportCompatibility compatibility,
        bool completed, bool coverage, bool inventory, bool autofill, List<DefinitionImportFinding> findings,
        DefinitionImportWork work, DefinitionImportEvidence? evidence, string? refusal)
    {
        internal DefinitionImportFacts Facts() => new(artifactId: artifactId, code: code, compatibility, completed: completed, coverage: coverage, inventory: inventory,
            autofill: autofill, findings, workUnits: work.Units, inverseNodes: work.InverseNodes, validationNodes: work.ValidationNodes);
        internal string Code => code;
        internal DefinitionImportEvidence? Evidence => evidence;
        internal string? Refusal => refusal;
    }

    private static async ValueTask<Inspection> InspectCoreAsync(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context,
        Func<CancellationToken, ValueTask>? cooperativeYield, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        cancellationToken.ThrowIfCancellationRequested();
        if (cooperativeYield is not null)
        {
            await cooperativeYield(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        var work = new DefinitionImportWork(cancellationToken, cooperativeYield);
        var findings = new List<DefinitionImportFinding>();
        var reportedDiagnostics = new HashSet<DefinitionDiagnostic>();
        var fieldsById = definition.Fields.ToDictionary(field => field.Id, StringComparer.Ordinal);
        string publicArtifact = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId)?.Id ?? "";
        DefinitionImportEvidence? evidence = null;
        bool inventory = true;
        bool coverage = true;
        bool autofill = false;
        string? refusal = null;
        try
        {
            var (projection, code) = await DefinitionImportProjection.CompileAsync(definition, artifactId, work, context);
            if (projection is null)
                return Terminal(code, DefinitionImportCompatibility.Unsupported);
            JsonElement input = await ParseAsync(projection!.Artifact, bytes, work, cancellationToken);
            DefinitionImportEvidence recovered = await projection.RecoverAsync(definition, input, work, Add);
            evidence = recovered;
            DefinitionValidationResult validation = await DefinitionValidator.ValidateSuppliedAsync(definition, evidence, work,
                diagnostic => RecordDiagnostic(recovered, diagnostic), cancellationToken);
            foreach (string name in validation.UnresolvedFields)
            {
                await work.VisitAsync();
                FieldDefinition? field = definition.Fields.FirstOrDefault(item => item.Name == name);
                if (field is null || findings.Any(item => item.Kind == DefinitionImportFindingKind.Unassessed && item.Schema?.FieldId == field.Id)) continue;
                coverage = false;
                await Add(new(DefinitionImportFindingKind.Unassessed, "condition-unobserved",
                    evidence.Source(DefinitionPath.FromSegments([name])), new(field.Id, [])));
            }
            foreach (DefinitionPath path in evidence.Assignments)
            {
                await work.VisitAsync();
                if (!evidence.TryValue(path, out JsonElement supplied)) continue;
                if (validation.TryGetEffectiveValue(path, out JsonElement effective) && await RetainsMembersAsync(supplied: supplied, effective: effective, work)) continue;
                // Unresolved activity cannot silently discard represented input.
                coverage = false;
                await Add(new(DefinitionImportFindingKind.Unassessed, "mapping-unresolved",
                    evidence.Source(path), DefinitionImportProjection.SchemaLocation(definition, path)));
            }
            refusal = StructuralRefusal();
            if (refusal is null)
                autofill = (await MergeAsync(definition, evidence, new(0, new Dictionary<string, JsonElement>()), null,
                    cancellationToken, work)).Succeeded;
        }
        catch (DefinitionImportLimitException)
        {
            inventory = false;
            coverage = false;
            refusal = "assessment-limit";
        }
        catch (Exception exception) when (exception is CompositionException or JsonException or DefinitionException
            or OverflowException or InvalidOperationException or DecoderFallbackException)
        {
            // Containment reason: Reject an unreadable or malformed assessment input without returning partial compatibility findings.
            return Terminal("input-invalid", DefinitionImportCompatibility.InvalidInput);
        }
        cancellationToken.ThrowIfCancellationRequested();
        bool changes = findings.Any(item => item.Kind is DefinitionImportFindingKind.MissingRequired
            or DefinitionImportFindingKind.InvalidSuppliedValue or DefinitionImportFindingKind.UnrecognizedInput
            or DefinitionImportFindingKind.StructuralOutputChange);
        DefinitionImportCompatibility compatibility = changes ? DefinitionImportCompatibility.ChangesRequired
            : !coverage || !inventory ? DefinitionImportCompatibility.Incomplete : DefinitionImportCompatibility.Compatible;
        string resultCode = compatibility switch
        {
            DefinitionImportCompatibility.ChangesRequired => "changes-required",
            DefinitionImportCompatibility.Incomplete => "assessment-incomplete",
            _ => "compatible"
        };
        return new(artifactId: publicArtifact, code: resultCode, compatibility, completed: true, coverage: coverage && inventory, inventory: inventory,
            autofill: autofill && inventory, findings, work, evidence, refusal);

        async ValueTask Add(DefinitionImportFinding finding)
        {
            await work.VisitAsync();
            if (findings.Count == CompositionLimits.DefaultSequenceEntries) throw new DefinitionImportLimitException();
            findings.Add(finding);
        }
        async ValueTask RecordDiagnostic(DefinitionImportEvidence observed, DefinitionDiagnostic diagnostic)
        {
            if (!reportedDiagnostics.Add(diagnostic)) return;
            DefinitionImportFindingKind kind = diagnostic.Severity == DefinitionDiagnosticSeverity.Warning
                ? DefinitionImportFindingKind.Advisory : diagnostic.Code switch
                {
                    "value-required" => DefinitionImportFindingKind.MissingRequired,
                    "value-unobserved" or "condition-unobserved" or "value-partially-observed" or "validation-limit" =>
                        DefinitionImportFindingKind.Unassessed,
                    _ => DefinitionImportFindingKind.InvalidSuppliedValue
                };
            if (kind == DefinitionImportFindingKind.Unassessed) coverage = false;
            if (diagnostic.Code == "validation-limit") inventory = false;
            fieldsById.TryGetValue(diagnostic.FieldId, out FieldDefinition? field);
            var safe = new List<string>();
            foreach (DefinitionLocationSegment segment in diagnostic.Location?.Segments ?? [])
            {
                if (segment.Kind != DefinitionLocationSegmentKind.Property) break;
                safe.Add(segment.PropertyName!);
            }
            await Add(new(kind, diagnostic.Code,
                await observed.SourceAsync(DefinitionPath.FromSegments(field is null ? [] : [field.Name]),
                    diagnostic.Location?.Segments ?? [], work),
                field is null ? null : new(field.Id, safe)));
        }
        string? StructuralRefusal() => findings.Any(item => item.Code == "alias-conflict") ? "alias-conflict"
            : findings.Any(item => item.Kind == DefinitionImportFindingKind.StructuralOutputChange ||
                item.Code == "input-unrecognized") ? "inverse-unsupported" : null;
        Inspection Terminal(string code, DefinitionImportCompatibility compatibility) =>
            new(artifactId: publicArtifact, code: code, compatibility, completed: false, coverage: false, inventory: true, autofill: false, [], work, null, code);
    }

    public static DefinitionImportResult Assess(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot current, IReadOnlySet<string>? replaceableDefaults = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        var scan = DefinitionImportWork.CompleteSynchronously(InspectCoreAsync(definition, artifactId, bytes, current, null, default));
        if (scan.Evidence is null || scan.Refusal is not null) return new(Succeeded: false, null, scan.Refusal ?? scan.Code);
        return DefinitionImportWork.CompleteSynchronously(MergeAsync(definition, scan.Evidence, current, replaceableDefaults, default));
    }

    internal static async ValueTask<DefinitionImportResult> MergeAsync(PreparationDefinition definition, DefinitionImportEvidence evidence,
        AnswerSnapshot current, IReadOnlySet<string>? replaceableDefaults, CancellationToken cancellationToken,
        DefinitionImportWork? work = null, Func<CancellationToken, ValueTask>? cooperativeYield = null)
    {
        bool ownsWork = work is null;
        work ??= new(cancellationToken, cooperativeYield);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var values = current.Values.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            var imported = new HashSet<string>(StringComparer.Ordinal);
            var assignments = new Dictionary<DefinitionPath, JsonElement>();
            foreach (DefinitionPath path in evidence.Assignments)
            {
                await work.VisitAsync();
                if (!evidence.TryValue(path, out JsonElement value)) continue;
                if (path.Segments.Count == 0)
                    foreach (JsonProperty member in value.EnumerateObject())
                        assignments.Add(DefinitionPath.FromSegments([member.Name]), member.Value);
                else assignments.Add(path, value);
            }
            foreach ((DefinitionPath path, JsonElement answer) in assignments.OrderBy(item => item.Key.ToPointer(), StringComparer.Ordinal))
            {
                await work.VisitAsync();
                string field = path.Segments[0];
                imported.Add(field);
                FieldDefinition? descriptor = definition.Fields.FirstOrDefault(item => item.Name == field);
                foreach (DefinitionPath omitted in current.Omitted)
                {
                    await work.VisitAsync();
                    if (DefinitionImportProjection.IsPrefix(prefix: omitted, path: path))
                        return Failed(DefinitionDiagnosticCodes.AnswerConflict, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.AnswerConflict, descriptor, path, current.InputRevision));
                    if (DefinitionImportProjection.IsPrefix(prefix: path, path: omitted) && TrySelect(answer, omitted, path.Segments.Count, out _))
                        return Failed(DefinitionDiagnosticCodes.AnswerConflict, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.AnswerConflict, descriptor, omitted, current.InputRevision));
                }
                bool replaceable = descriptor is not null && replaceableDefaults?.Contains(descriptor.Id) == true;
                if (path.Segments.Count == 1)
                {
                    if (values.TryGetValue(field, out JsonElement previous) &&
                        !JsonElement.DeepEquals(element1: previous, element2: answer) && !replaceable)
                    {
                        DefinitionPath conflictPath = descriptor is not null
                            && previous.ValueKind == JsonValueKind.Object
                            && answer.ValueKind == JsonValueKind.Object
                            ? FirstDifferingDeclaredPath(descriptor.Node, path, previous: previous, answer: answer)
                            : path;
                        return Failed(DefinitionDiagnosticCodes.AnswerConflict, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.AnswerConflict, descriptor, conflictPath, current.InputRevision));
                    }
                    values[field] = answer;
                    continue;
                }
                JsonObject root;
                if (!values.TryGetValue(field, out JsonElement existing)) root = new();
                else if (existing.ValueKind == JsonValueKind.Object) root = JsonNode.Parse(existing.GetRawText())!.AsObject();
                else if (replaceable) root = new();
                else return Failed(DefinitionDiagnosticCodes.AnswerConflict, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.AnswerConflict, descriptor, DefinitionPath.FromSegments([field]), current.InputRevision));
                JsonObject container = root;
                for (int index = 1; index < path.Segments.Count - 1; index++)
                {
                    string segment = path.Segments[index];
                    if (container.TryGetPropertyValue(segment, out JsonNode? child))
                    {
                        if (child is JsonObject mapping) { container = mapping; continue; }
                        if (!replaceable)
                        {
                            DefinitionPath intermediatePath = DefinitionPath.FromSegments(path.Segments.Take(index + 1));
                            return Failed(DefinitionDiagnosticCodes.AnswerConflict, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.AnswerConflict, descriptor, intermediatePath, current.InputRevision));
                        }
                    }
                    var created = new JsonObject();
                    container[segment] = created;
                    container = created;
                }
                string leaf = path.Segments[^1];
                if (container.TryGetPropertyValue(leaf, out JsonNode? prior) &&
                    !JsonElement.DeepEquals(element1: JsonSerializer.SerializeToElement(prior), element2: answer) && !replaceable)
                {
                    DefinitionPath leafConflictPath = path;
                    if (descriptor is not null
                        && prior is JsonObject
                        && answer.ValueKind == JsonValueKind.Object
                        && DefinitionImportProjection.SourceNode(definition.Configuration, path, out _, out _) is { } leafSchema)
                    {
                        leafConflictPath = FirstDifferingDeclaredPath(
                            leafSchema,
                            path,
                            previous: JsonSerializer.SerializeToElement(prior),
                            answer: answer);
                    }
                    return Failed(DefinitionDiagnosticCodes.AnswerConflict, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.AnswerConflict, descriptor, leafConflictPath, current.InputRevision));
                }
                container[leaf] = JsonNode.Parse(answer.GetRawText());
                values[field] = JsonSerializer.SerializeToElement(root);
            }
            AnswerSnapshot candidate = work.CooperativeYield is { } yield
                ? await AnswerSnapshot.CreateAsync(checked(current.InputRevision + 1), values, current.Omitted,
                    yield, cancellationToken)
                : new(checked(current.InputRevision + 1), values, current.Omitted);
            DefinitionValidationResult validation = await DefinitionValidator.ValidateImportAsync(definition, candidate, work, cancellationToken);
            var rejected = validation.Fields.FirstOrDefault(field => imported.Contains(field.Definition.Name) && !field.IsActive);
            if (rejected is not null) return Failed(DefinitionDiagnosticCodes.ImportFieldInvalid, new(Code: DefinitionDiagnosticCodes.ImportFieldInvalid, FieldId: rejected.Id));
            if (validation.Diagnostics.FirstOrDefault(item => item.Severity == DefinitionDiagnosticSeverity.Error
                && item.Code != "value-required") is { } diagnostic)
                return Failed(DefinitionDiagnosticCodes.ImportFieldInvalid, definition.Fields.Any(field => field.Id == diagnostic.FieldId) ? diagnostic : null);
            foreach ((DefinitionPath path, JsonElement value) in assignments)
            {
                if (!validation.TryGetEffectiveValue(path, out JsonElement effective) || !await RetainsMembersAsync(supplied: value, effective: effective, work))
                {
                    FieldDefinition? descriptor = definition.Fields.FirstOrDefault(field => field.Name == path.Segments[0]);
                    return Failed(DefinitionDiagnosticCodes.ImportFieldInvalid, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.ImportFieldInvalid, descriptor, path, candidate.InputRevision));
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new(Succeeded: true, candidate, "import-ready")
            {
                ProvidedFields = Array.AsReadOnly(definition.Fields.Where(field => imported.Contains(field.Name))
                    .Select(field => field.Id).ToArray()),
                Warnings = Array.AsReadOnly(validation.Diagnostics.Where(item => item.Severity == DefinitionDiagnosticSeverity.Warning).ToArray())
            };
        }
        catch (DefinitionImportLimitException) when (ownsWork)
        {
            return Failed(DefinitionDiagnosticCodes.AssessmentLimit);
        }
        catch (Exception exception) when (exception is CompositionException or JsonException or DefinitionException
            or OverflowException or InvalidOperationException)
        {
            // Containment reason: Return a failed import rather than a candidate built from partially decoded values.
            return Failed(DefinitionDiagnosticCodes.InputInvalid);
        }
    }

    private static bool TrySelect(JsonElement value, DefinitionPath path, int start, out JsonElement selected)
    {
        selected = value;
        for (int index = start; index < path.Segments.Count; index++)
        {
            if (selected.ValueKind == JsonValueKind.Object)
            {
                if (!selected.TryGetProperty(path.Segments[index], out selected)) return false;
            }
            else if (selected.ValueKind == JsonValueKind.Array && path.TryGetArrayIndex(index, out int position) &&
                position < selected.GetArrayLength()) selected = selected[position];
            else return false;
        }
        return true;
    }

    private static async ValueTask<bool> RetainsMembersAsync(JsonElement supplied, JsonElement effective, DefinitionImportWork work)
    {
        await work.VisitAsync();
        if (supplied.ValueKind == JsonValueKind.Object)
        {
            if (effective.ValueKind != JsonValueKind.Object) return false;
            foreach (JsonProperty member in supplied.EnumerateObject())
                if (!effective.TryGetProperty(member.Name, out JsonElement child) ||
                    !await RetainsMembersAsync(supplied: member.Value, effective: child, work)) return false;
            return true;
        }
        if (supplied.ValueKind == JsonValueKind.Array)
        {
            if (effective.ValueKind != JsonValueKind.Array || supplied.GetArrayLength() != effective.GetArrayLength()) return false;
            foreach (var pair in supplied.EnumerateArray().Zip(effective.EnumerateArray()))
                if (!await RetainsMembersAsync(supplied: pair.First, effective: pair.Second, work)) return false;
            return true;
        }
        return JsonElement.DeepEquals(element1: supplied, element2: effective);
    }

    internal static bool TryDotenvValue(DefinitionNode field, string text, out JsonElement value)
    {
        value = default;
        if (field.Type == DefinitionNodeType.Text)
        {
            value = JsonSerializer.SerializeToElement(text, CoreJsonContext.Default.String);
            return true;
        }
        if (field.Type == DefinitionNodeType.Boolean && text is "true" or "false")
        {
            value = JsonSerializer.SerializeToElement(text == "true", CoreJsonContext.Default.Boolean);
            return true;
        }
        if (field.Type == DefinitionNodeType.WholeNumber && long.TryParse(text, NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out long integer))
        {
            value = JsonSerializer.SerializeToElement(integer, CoreJsonContext.Default.Int64);
            return value.GetRawText() == text;
        }
        if (field.Type == DefinitionNodeType.Number && decimal.TryParse(text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number))
        {
            value = JsonSerializer.SerializeToElement(number, CoreJsonContext.Default.Decimal);
            return value.GetRawText() == text;
        }
        return false;
    }

    private static async ValueTask<JsonElement> ParseAsync(ArtifactDefinition artifact, ReadOnlyMemory<byte> bytes,
        DefinitionImportWork work, CancellationToken cancellationToken)
    {
        if (bytes.IsEmpty || bytes.Length > CompositionLimits.DefaultAggregateSourceBytes)
            throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
        cancellationToken.ThrowIfCancellationRequested();
        DefinitionArtifactFormat format = artifact.Format;
        if (format == DefinitionArtifactFormat.Dotenv)
        {
            DotenvParseResult parsed = DotenvCodec.Parse(bytes, artifact.EnvironmentDialect!.Value,
                DotenvPurpose.EditableValues, cancellationToken);
            if (!parsed.Succeeded) throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
            var entries = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (DotenvEntry entry in parsed.Document!.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.Value is null || !entries.TryAdd(entry.Key, JsonSerializer.SerializeToElement(entry.Value)))
                    throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
            }
            return JsonSerializer.SerializeToElement(entries);
        }
        byte[] normalized;
        if (format == DefinitionArtifactFormat.Yaml)
            normalized = CompositionNormalizer.WriteJson(CompositionYamlParser.Parse(bytes, CompositionLimits.Default,
                cancellationToken, keyPolicy: CompositionKeyPolicy.Exact), cancellationToken);
        else
        {
            _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetCharCount(bytes.Span);
            using JsonDocument parsed = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = CompositionLimits.DefaultNestingDepth });
            normalized = work.CooperativeYield is { } cooperativeYield
                ? await DefinitionJson.CanonicalizeAsync(parsed.RootElement, cooperativeYield,
                    keyPolicy: CompositionKeyPolicy.Exact, cancellationToken: cancellationToken)
                : DefinitionJson.Canonicalize(parsed.RootElement, keyPolicy: CompositionKeyPolicy.Exact);
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using JsonDocument document = JsonDocument.Parse(normalized);
            return document.RootElement.Clone();
        }
        finally { CryptographicOperations.ZeroMemory(normalized); }
    }

    /// <summary>Creates a schema-safe answer-conflict result bounded strictly to declared schema properties.</summary>
    public static DefinitionImportResult Conflict(PreparationDefinition definition, DefinitionPath path, long inputRevision = 0)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(path);
        FieldDefinition? descriptor = path.Segments.Count == 0
            ? null
            : definition.Fields.FirstOrDefault(field => field.Name == path.Segments[0] || field.Id == path.Segments[0]);
        DefinitionPath normalized = descriptor is not null && path.Segments.Count > 0 && path.Segments[0] != descriptor.Name
            ? DefinitionPath.FromSegments([descriptor.Name, .. path.Segments.Skip(1)])
            : path;
        return Failed(DefinitionDiagnosticCodes.AnswerConflict, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.AnswerConflict, descriptor, normalized, inputRevision));
    }

    private static DefinitionDiagnostic? ConflictDiagnostic(
        PreparationDefinition definition,
        string code,
        FieldDefinition? descriptor,
        DefinitionPath path,
        long inputRevision)
    {
        if (descriptor is null) return null;
        DefinitionImportSchemaLocation? schema = DefinitionImportProjection.SchemaLocation(definition, path);
        if (schema is null || schema.RelativePath.Count == 0)
            return new(Code: code, FieldId: descriptor.Id);
        DefinitionLocationSegment[] segments = schema.RelativePath
            .Select(DefinitionLocationSegment.Property)
            .ToArray();
        return new(code: code, fieldId: descriptor.Id, new DefinitionCorrectionLocation(Math.Max(val1: 0, val2: inputRevision), segments));
    }

    private static DefinitionPath FirstDifferingDeclaredPath(
        DefinitionNode schema,
        DefinitionPath currentPath,
        JsonElement previous,
        JsonElement answer)
    {
        if (schema.Type != DefinitionNodeType.Mapping
            || previous.ValueKind != JsonValueKind.Object
            || answer.ValueKind != JsonValueKind.Object
            || schema.Properties.Count == 0)
        {
            return currentPath;
        }

        foreach (KeyValuePair<string, DefinitionNode> property in schema.Properties.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            bool hasPrevious = previous.TryGetProperty(property.Key, out JsonElement prevChild);
            bool hasAnswer = answer.TryGetProperty(property.Key, out JsonElement ansChild);
            if (!hasPrevious && !hasAnswer) continue;

            DefinitionPath childPath = DefinitionPath.FromSegments([.. currentPath.Segments, property.Key]);
            if (hasPrevious != hasAnswer)
                return childPath;

            if (!JsonElement.DeepEquals(element1: prevChild, element2: ansChild))
                return FirstDifferingDeclaredPath(property.Value, childPath, previous: prevChild, answer: ansChild);
        }

        // Differences inside dynamic maps (additionalProperties) stop strictly at the declared container.
        return currentPath;
    }

    private static DefinitionImportResult Failed(string code, DefinitionDiagnostic? diagnostic = null) =>
        new(Succeeded: false, null, code)
        {
            Diagnostic = diagnostic is null ? null : new DefinitionDiagnostic(Code: diagnostic.Code, FieldId: diagnostic.FieldId),
            Schema = diagnostic is null || diagnostic.FieldId.Length == 0 ? null :
                new(diagnostic.FieldId, (diagnostic.Location?.Segments ?? [])
                    .TakeWhile(segment => segment.Kind == DefinitionLocationSegmentKind.Property)
                    .Select(segment => segment.PropertyName!))
        };
}
