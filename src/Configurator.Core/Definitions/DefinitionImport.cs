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
            var compiled = DefinitionImportProjection.Compile(definition, artifactId, new(CancellationToken.None), context);
            return new(compiled.Projection is not null, compiled.Code);
        }
        catch (DefinitionException exception) when (exception.Code == DefinitionDiagnosticCodes.AssessmentLimit)
        {
            return new(supported: false, "inverse-limit");
        }
    }

    public static bool CanImport(PreparationDefinition definition, string artifactId, AnswerSnapshot? context = null) =>
        GetCapability(definition, artifactId, context).StrictAutofillSupported;

    /// <summary>Inspects one ordinary artifact under captured context without initializing imported values or mutating the workspace.</summary>
    public static DefinitionImportAssessment<DefinitionImportReport> Inspect(Definition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return PackInspection(definition, context, InspectCore(definition.Preparation, artifactId, bytes, context, cancellationToken));
    }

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
        var scan = await InspectCoreAsync(packed.Preparation, artifactId, bytes, context, cooperativeYield, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
        return PackInspection(packed, context, scan);
    }

    private static DefinitionImportAssessment<DefinitionImportReport> PackInspection(Definition packed, AnswerSnapshot? context, Inspection scan) =>
        new(new DefinitionImportReport(packed, scan.Facts()), packed.Preparation, scan.Evidence, scan.Refusal, context?.InputRevision);

    /// <summary>Reviews recoverable input without issuing a release-bound report.</summary>
    public static async ValueTask<DefinitionImportAssessment<DefinitionImportFacts>> ReviewAsync(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context, Func<CancellationToken, ValueTask>? cooperativeYield,
        CancellationToken cancellationToken)
    {
        var scan = await InspectCoreAsync(definition, artifactId, bytes, context, cooperativeYield, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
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

    private enum InspectionEffect { Visit, Finding, Compare, ProbeAutofill }

    private readonly record struct InspectionStep(InspectionEffect Effect, DefinitionImportFinding? Finding = null,
        JsonElement Supplied = default, JsonElement Effective = default);

    private sealed class InspectionState(PreparationDefinition definition, string artifactId, DefinitionImportWork work)
    {
        private readonly HashSet<DefinitionDiagnostic> _reported = [];
        private readonly Dictionary<string, FieldDefinition> _fields = definition.Fields.ToDictionary(field => field.Id, StringComparer.Ordinal);
        private readonly string _artifact = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId)?.Id ?? "";

        internal List<DefinitionImportFinding> Findings { get; } = [];
        internal DefinitionImportEvidence? Evidence { get; set; }
        internal bool Inventory { get; set; } = true;
        internal bool Coverage { get; set; } = true;
        internal bool Autofill { get; set; }
        internal bool Retained { get; set; }
        internal string? Refusal { get; set; }

        internal void Add(DefinitionImportFinding finding)
        {
            if (Findings.Count == CompositionLimits.DefaultSequenceEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.AssessmentLimit);
            Findings.Add(finding);
        }

        internal DiagnosticFinding? Describe(DefinitionDiagnostic diagnostic)
        {
            if (!_reported.Add(diagnostic)) return null;
            DefinitionImportFindingKind kind = diagnostic.Severity == DefinitionDiagnosticSeverity.Warning
                ? DefinitionImportFindingKind.Advisory : diagnostic.Code switch
                {
                    "value-required" => DefinitionImportFindingKind.MissingRequired,
                    "value-unobserved" or "condition-unobserved" or "value-partially-observed" or "validation-limit" =>
                        DefinitionImportFindingKind.Unassessed,
                    _ => DefinitionImportFindingKind.InvalidSuppliedValue
                };
            if (kind == DefinitionImportFindingKind.Unassessed) Coverage = false;
            if (diagnostic.Code == "validation-limit") Inventory = false;
            _fields.TryGetValue(diagnostic.FieldId, out FieldDefinition? field);
            IReadOnlyList<DefinitionLocationSegment> segments = diagnostic.Location?.Segments ?? [];
            var safe = new List<string>();
            foreach (DefinitionLocationSegment segment in segments)
            {
                if (segment.Kind != DefinitionLocationSegmentKind.Property) break;
                safe.Add(segment.PropertyName!);
            }
            return new(kind, diagnostic.Code, DefinitionPath.FromSegments(field is null ? [] : [field.Name]), segments,
                field is null ? null : new(field.Id, safe));
        }

        internal void Exhaust()
        {
            Inventory = false;
            Coverage = false;
            Refusal = DefinitionDiagnosticCodes.AssessmentLimit;
        }

        internal Inspection Terminal(string code, DefinitionImportCompatibility compatibility) =>
            new(artifactId: _artifact, code: code, compatibility, completed: false, coverage: false, inventory: true,
                autofill: false, [], work, null, code);

        internal Inspection Complete()
        {
            bool changes = Findings.Any(item => item.Kind is DefinitionImportFindingKind.MissingRequired
                or DefinitionImportFindingKind.InvalidSuppliedValue or DefinitionImportFindingKind.UnrecognizedInput
                or DefinitionImportFindingKind.StructuralOutputChange);
            DefinitionImportCompatibility compatibility = changes ? DefinitionImportCompatibility.ChangesRequired
                : !Coverage || !Inventory ? DefinitionImportCompatibility.Incomplete : DefinitionImportCompatibility.Compatible;
            string code = compatibility switch
            {
                DefinitionImportCompatibility.ChangesRequired => "changes-required",
                DefinitionImportCompatibility.Incomplete => "assessment-incomplete",
                _ => "compatible"
            };
            return new(artifactId: _artifact, code: code, compatibility, completed: true, coverage: Coverage && Inventory,
                inventory: Inventory, autofill: Autofill && Inventory, Findings, work, Evidence, Refusal);
        }
    }

    private sealed record DiagnosticFinding(DefinitionImportFindingKind Kind, string Code, DefinitionPath Root,
        IReadOnlyList<DefinitionLocationSegment> Segments, DefinitionImportSchemaLocation? Schema)
    {
        internal DefinitionImportFinding At(DefinitionImportSourceLocation? source) => new(Kind, Code, source, Schema);
    }

    private static Inspection InspectCore(PreparationDefinition definition, string artifactId, ReadOnlyMemory<byte> bytes,
        AnswerSnapshot? context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        cancellationToken.ThrowIfCancellationRequested();
        var work = new DefinitionImportWork(cancellationToken);
        var scan = new InspectionState(definition, artifactId, work);
        try
        {
            var (projection, code) = DefinitionImportProjection.Compile(definition, artifactId, work, context);
            if (projection is null) return scan.Terminal(code, DefinitionImportCompatibility.Unsupported);
            JsonElement input = Parse(projection.Artifact, bytes, cancellationToken);
            DefinitionImportEvidence evidence = projection.Recover(definition, input, work, Add);
            scan.Evidence = evidence;
            DefinitionValidationResult validation = DefinitionValidationSession.Run(definition, new DefinitionEvaluationInput(evidence.Answers),
                draft: false, cancellationToken, observations: evidence, work: work, diagnosticObserved: Observe);
            using var steps = SettleInspection(scan, definition, evidence, validation);
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case InspectionEffect.Visit: work.Visit(); break;
                    case InspectionEffect.Finding: Add(step.Finding!); break;
                    case InspectionEffect.Compare: scan.Retained = RetainsMembers(step.Supplied, step.Effective, work); break;
                    case InspectionEffect.ProbeAutofill:
                        scan.Autofill = Merge(definition, evidence, EmptyImportAnswers(), null, cancellationToken, work).Succeeded;
                        break;
                }
            }

            void Observe(DefinitionDiagnostic diagnostic)
            {
                if (scan.Describe(diagnostic) is { } finding)
                    Add(finding.At(evidence.Source(finding.Root, finding.Segments, work)));
            }
        }
        catch (DefinitionException exception) when (exception.Code == DefinitionDiagnosticCodes.AssessmentLimit) { scan.Exhaust(); }
        catch (Exception exception) when (InvalidInspectionInput(exception))
        {
            // Containment reason: Reject malformed input without disclosing partial findings.
            return scan.Terminal("input-invalid", DefinitionImportCompatibility.InvalidInput);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return scan.Complete();

        void Add(DefinitionImportFinding finding)
        {
            work.Visit();
            scan.Add(finding);
        }
    }

    private static async ValueTask<Inspection> InspectCoreAsync(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context,
        Func<CancellationToken, ValueTask>? cooperativeYield, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        cancellationToken.ThrowIfCancellationRequested();
        if (cooperativeYield is not null)
        {
            await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        var work = new DefinitionImportWork(cancellationToken, cooperativeYield);
        var scan = new InspectionState(definition, artifactId, work);
        try
        {
            var (projection, code) = await DefinitionImportProjection.CompileAsync(definition, artifactId, work, context)
                .ConfigureAwait(continueOnCapturedContext: false);
            if (projection is null)
                return scan.Terminal(code, DefinitionImportCompatibility.Unsupported);
            JsonElement input = await ParseAsync(projection!.Artifact, bytes, work, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            DefinitionImportEvidence recovered = await projection.RecoverAsync(definition, input, work, Add).ConfigureAwait(continueOnCapturedContext: false);
            scan.Evidence = recovered;
            DefinitionValidationResult validation = await DefinitionValidator.ValidateSuppliedAsync(definition, recovered, work,
                diagnostic => RecordDiagnostic(recovered, diagnostic), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            using var steps = SettleInspection(scan, definition, recovered, validation);
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case InspectionEffect.Visit:
                        await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case InspectionEffect.Finding:
                        await Add(step.Finding!).ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case InspectionEffect.Compare:
                        scan.Retained = await RetainsMembersAsync(step.Supplied, step.Effective, work).ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case InspectionEffect.ProbeAutofill:
                        scan.Autofill = (await MergeAsync(definition, recovered, EmptyImportAnswers(), null, cancellationToken, work)
                            .ConfigureAwait(continueOnCapturedContext: false)).Succeeded;
                        break;
                }
            }
        }
        catch (DefinitionException exception) when (exception.Code == DefinitionDiagnosticCodes.AssessmentLimit)
        {
            scan.Exhaust();
        }
        catch (Exception exception) when (InvalidInspectionInput(exception))
        {
            // Containment reason: Reject an unreadable or malformed assessment input without returning partial compatibility findings.
            return scan.Terminal("input-invalid", DefinitionImportCompatibility.InvalidInput);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return scan.Complete();

        async ValueTask Add(DefinitionImportFinding finding)
        {
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
            scan.Add(finding);
        }
        async ValueTask RecordDiagnostic(DefinitionImportEvidence observed, DefinitionDiagnostic diagnostic)
        {
            if (scan.Describe(diagnostic) is { } finding)
                await Add(finding.At(await observed.SourceAsync(finding.Root, finding.Segments, work)
                    .ConfigureAwait(continueOnCapturedContext: false))).ConfigureAwait(continueOnCapturedContext: false);
        }
    }

    private static bool InvalidInspectionInput(Exception exception) => exception is CompositionException or JsonException
        or DefinitionException or OverflowException or InvalidOperationException or DecoderFallbackException;

    private static AnswerSnapshot EmptyImportAnswers() => new(0, new Dictionary<string, JsonElement>());

    private static IEnumerator<InspectionStep> SettleInspection(InspectionState scan, PreparationDefinition definition,
        DefinitionImportEvidence evidence, DefinitionValidationResult validation)
    {
        foreach (string name in validation.UnresolvedFields)
        {
            yield return new(InspectionEffect.Visit);
            FieldDefinition? field = definition.Fields.FirstOrDefault(item => item.Name == name);
            if (field is null || scan.Findings.Any(item => item.Kind == DefinitionImportFindingKind.Unassessed && item.Schema?.FieldId == field.Id)) continue;
            scan.Coverage = false;
            yield return new(InspectionEffect.Finding, Finding: new(DefinitionImportFindingKind.Unassessed, "condition-unobserved",
                evidence.Source(DefinitionPath.FromSegments([name])), new(field.Id, [])));
        }
        foreach (DefinitionPath path in evidence.Assignments)
        {
            yield return new(InspectionEffect.Visit);
            if (!evidence.TryValue(path, out JsonElement supplied)) continue;
            if (validation.TryGetEffectiveValue(path, out JsonElement effective))
            {
                yield return new(InspectionEffect.Compare, Supplied: supplied, Effective: effective);
                if (scan.Retained) continue;
            }
            // Unresolved activity cannot silently discard represented input.
            scan.Coverage = false;
            yield return new(InspectionEffect.Finding, Finding: new(DefinitionImportFindingKind.Unassessed, "mapping-unresolved",
                evidence.Source(path), DefinitionImportProjection.SchemaLocation(definition, path)));
        }
        scan.Refusal = scan.Findings.Any(item => item.Code == "alias-conflict") ? "alias-conflict"
            : scan.Findings.Any(item => item.Kind == DefinitionImportFindingKind.StructuralOutputChange ||
                item.Code == "input-unrecognized") ? "inverse-unsupported" : null;
        if (scan.Refusal is null) yield return new(InspectionEffect.ProbeAutofill);
    }

    public static DefinitionImportResult Assess(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot current, IReadOnlySet<string>? replaceableDefaults = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        var scan = InspectCore(definition, artifactId, bytes, current, default);
        if (scan.Evidence is null || scan.Refusal is not null) return new(Succeeded: false, null, scan.Refusal ?? scan.Code);
        return Merge(definition, scan.Evidence, current, replaceableDefaults, default);
    }

    private enum MergeEffect { Visit, Snapshot, Validate, Compare }

    private readonly record struct MergeStep(MergeEffect Effect, JsonElement Supplied = default, JsonElement Effective = default);

    private sealed class MergeState
    {
        internal Dictionary<string, JsonElement> Values { get; set; } = null!;
        internal AnswerSnapshot Candidate { get; set; } = null!;
        internal DefinitionValidationResult Validation { get; set; } = null!;
        internal bool Retained { get; set; }
        internal DefinitionImportResult Result { get; set; } = null!;
    }

    internal static DefinitionImportResult Merge(PreparationDefinition definition, DefinitionImportEvidence evidence,
        AnswerSnapshot current, IReadOnlySet<string>? replaceableDefaults, CancellationToken cancellationToken,
        DefinitionImportWork? work = null)
    {
        bool ownsWork = work is null;
        work ??= new(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var merge = new MergeState();
        try
        {
            using var steps = MergeSteps(merge, definition, evidence, current, replaceableDefaults, cancellationToken);
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case MergeEffect.Visit:
                        work.Visit();
                        break;
                    case MergeEffect.Snapshot:
                        merge.Candidate = new(checked(current.InputRevision + 1), merge.Values, current.Omitted);
                        break;
                    case MergeEffect.Validate:
                        merge.Validation = DefinitionValidationSession.Run(definition, new DefinitionEvaluationInput(merge.Candidate),
                            draft: false, cancellationToken, work: work);
                        break;
                    case MergeEffect.Compare:
                        merge.Retained = RetainsMembers(step.Supplied, step.Effective, work);
                        break;
                }
            }
            return merge.Result;
        }
        catch (DefinitionException exception) when (ownsWork && exception.Code == DefinitionDiagnosticCodes.AssessmentLimit)
        {
            return Failed(DefinitionDiagnosticCodes.AssessmentLimit);
        }
        catch (Exception exception) when (InvalidMergeInput(exception))
        {
            // Containment reason: Return a failed import rather than a candidate built from partially decoded values.
            return Failed(DefinitionDiagnosticCodes.InputInvalid);
        }
    }

    internal static async ValueTask<DefinitionImportResult> MergeAsync(PreparationDefinition definition, DefinitionImportEvidence evidence,
        AnswerSnapshot current, IReadOnlySet<string>? replaceableDefaults, CancellationToken cancellationToken,
        DefinitionImportWork? work = null, Func<CancellationToken, ValueTask>? cooperativeYield = null)
    {
        bool ownsWork = work is null;
        work ??= new(cancellationToken, cooperativeYield);
        cancellationToken.ThrowIfCancellationRequested();
        var merge = new MergeState();
        try
        {
            using var steps = MergeSteps(merge, definition, evidence, current, replaceableDefaults, cancellationToken);
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case MergeEffect.Visit:
                        await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case MergeEffect.Snapshot:
                        merge.Candidate = work.CooperativeYield is { } yield
                            ? await AnswerSnapshot.CreateAsync(checked(current.InputRevision + 1), merge.Values, current.Omitted,
                                yield, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)
                            : new(checked(current.InputRevision + 1), merge.Values, current.Omitted);
                        break;
                    case MergeEffect.Validate:
                        merge.Validation = await DefinitionValidator.ValidateImportAsync(definition, merge.Candidate, work, cancellationToken)
                            .ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case MergeEffect.Compare:
                        merge.Retained = await RetainsMembersAsync(step.Supplied, step.Effective, work).ConfigureAwait(continueOnCapturedContext: false);
                        break;
                }
            }
            return merge.Result;
        }
        catch (DefinitionException exception) when (ownsWork && exception.Code == DefinitionDiagnosticCodes.AssessmentLimit)
        {
            return Failed(DefinitionDiagnosticCodes.AssessmentLimit);
        }
        catch (Exception exception) when (InvalidMergeInput(exception))
        {
            // Containment reason: Return a failed import rather than a candidate built from partially decoded values.
            return Failed(DefinitionDiagnosticCodes.InputInvalid);
        }
    }

    private static bool InvalidMergeInput(Exception exception) => exception is CompositionException or JsonException or OverflowException
        or InvalidOperationException or DefinitionException { Code: not DefinitionDiagnosticCodes.AssessmentLimit };

    private static IEnumerator<MergeStep> MergeSteps(MergeState merge, PreparationDefinition definition, DefinitionImportEvidence evidence,
        AnswerSnapshot current, IReadOnlySet<string>? replaceableDefaults, CancellationToken cancellationToken)
    {
            var values = current.Values.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            var imported = new HashSet<string>(StringComparer.Ordinal);
            var assignments = new Dictionary<DefinitionPath, JsonElement>();
            foreach (DefinitionPath path in evidence.Assignments)
            {
                yield return new(MergeEffect.Visit);
                if (!evidence.TryValue(path, out JsonElement value)) continue;
                if (path.Segments.Count == 0)
                    foreach (JsonProperty member in value.EnumerateObject())
                        assignments.Add(DefinitionPath.FromSegments([member.Name]), member.Value);
                else assignments.Add(path, value);
            }
            foreach ((DefinitionPath path, JsonElement answer) in assignments.OrderBy(item => item.Key.ToPointer(), StringComparer.Ordinal))
            {
                yield return new(MergeEffect.Visit);
                string field = path.Segments[0];
                imported.Add(field);
                FieldDefinition? descriptor = definition.Fields.FirstOrDefault(item => item.Name == field);
                foreach (DefinitionPath omitted in current.Omitted)
                {
                    yield return new(MergeEffect.Visit);
                    if (DefinitionImportProjection.IsPrefix(prefix: omitted, path: path))
                    {
                        RefuseConflict(descriptor, path);
                        yield break;
                    }
                    if (DefinitionImportProjection.IsPrefix(prefix: path, path: omitted) && TrySelect(answer, omitted, path.Segments.Count, out _))
                    {
                        RefuseConflict(descriptor, omitted);
                        yield break;
                    }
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
                        RefuseConflict(descriptor, conflictPath);
                        yield break;
                    }
                    values[field] = answer;
                    continue;
                }
                JsonObject root;
                if (!values.TryGetValue(field, out JsonElement existing)) root = new();
                else if (existing.ValueKind == JsonValueKind.Object) root = JsonNode.Parse(existing.GetRawText())!.AsObject();
                else if (replaceable) root = new();
                else
                {
                    RefuseConflict(descriptor, DefinitionPath.FromSegments([field]));
                    yield break;
                }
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
                            RefuseConflict(descriptor, intermediatePath);
                            yield break;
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
                    RefuseConflict(descriptor, leafConflictPath);
                    yield break;
                }
                container[leaf] = JsonNode.Parse(answer.GetRawText());
                values[field] = JsonSerializer.SerializeToElement(root);
            }
            merge.Values = values;
            yield return new(MergeEffect.Snapshot);
            yield return new(MergeEffect.Validate);
            AnswerSnapshot candidate = merge.Candidate;
            DefinitionValidationResult validation = merge.Validation;
            var rejected = validation.Fields.FirstOrDefault(field => imported.Contains(field.Definition.Name) && !field.IsActive);
            if (rejected is not null)
            {
                merge.Result = Failed(DefinitionDiagnosticCodes.ImportFieldInvalid, new(Code: DefinitionDiagnosticCodes.ImportFieldInvalid, FieldId: rejected.Id));
                yield break;
            }
            if (validation.Diagnostics.FirstOrDefault(item => item.Severity == DefinitionDiagnosticSeverity.Error
                && item.Code != "value-required") is { } diagnostic)
            {
                merge.Result = Failed(DefinitionDiagnosticCodes.ImportFieldInvalid, definition.Fields.Any(field => field.Id == diagnostic.FieldId) ? diagnostic : null);
                yield break;
            }
            foreach ((DefinitionPath path, JsonElement value) in assignments)
            {
                if (validation.TryGetEffectiveValue(path, out JsonElement effective))
                {
                    yield return new(MergeEffect.Compare, Supplied: value, Effective: effective);
                    if (merge.Retained) continue;
                }
                FieldDefinition? descriptor = definition.Fields.FirstOrDefault(field => field.Name == path.Segments[0]);
                merge.Result = Failed(DefinitionDiagnosticCodes.ImportFieldInvalid, ConflictDiagnostic(definition, DefinitionDiagnosticCodes.ImportFieldInvalid, descriptor, path, candidate.InputRevision));
                yield break;
            }
            cancellationToken.ThrowIfCancellationRequested();
            merge.Result = new(Succeeded: true, candidate, "import-ready")
            {
                ProvidedFields = Array.AsReadOnly(definition.Fields.Where(field => imported.Contains(field.Name))
                    .Select(field => field.Id).ToArray()),
                Warnings = Array.AsReadOnly(validation.Diagnostics.Where(item => item.Severity == DefinitionDiagnosticSeverity.Warning).ToArray())
            };

            void RefuseConflict(FieldDefinition? field, DefinitionPath conflict) =>
                merge.Result = Failed(DefinitionDiagnosticCodes.AnswerConflict,
                    ConflictDiagnostic(definition, DefinitionDiagnosticCodes.AnswerConflict, field, conflict, current.InputRevision));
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

    private static bool RetainsMembers(JsonElement supplied, JsonElement effective, DefinitionImportWork work)
    {
        using var steps = CompareMembers(supplied, effective);
        while (steps.MoveNext())
        {
            if (!steps.Current) return false;
            work.Visit();
        }
        return true;
    }

    private static async ValueTask<bool> RetainsMembersAsync(JsonElement supplied, JsonElement effective, DefinitionImportWork work)
    {
        using var steps = CompareMembers(supplied, effective);
        while (steps.MoveNext())
        {
            if (!steps.Current) return false;
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        return true;
    }

    // Charge before examining each pair; a mismatch ends comparison without charging later siblings.
    private static IEnumerator<bool> CompareMembers(JsonElement supplied, JsonElement effective)
    {
        yield return true;
        if (supplied.ValueKind == JsonValueKind.Object)
        {
            if (effective.ValueKind != JsonValueKind.Object)
            {
                yield return false;
                yield break;
            }
            foreach (JsonProperty member in supplied.EnumerateObject())
            {
                if (!effective.TryGetProperty(member.Name, out JsonElement child))
                {
                    yield return false;
                    yield break;
                }
                using var steps = CompareMembers(supplied: member.Value, effective: child);
                while (steps.MoveNext()) yield return steps.Current;
            }
            yield break;
        }
        if (supplied.ValueKind == JsonValueKind.Array)
        {
            if (effective.ValueKind != JsonValueKind.Array || supplied.GetArrayLength() != effective.GetArrayLength())
            {
                yield return false;
                yield break;
            }
            foreach (var pair in supplied.EnumerateArray().Zip(effective.EnumerateArray()))
            {
                using var steps = CompareMembers(supplied: pair.First, effective: pair.Second);
                while (steps.MoveNext()) yield return steps.Current;
            }
            yield break;
        }
        if (!JsonElement.DeepEquals(element1: supplied, element2: effective)) yield return false;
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

    private static void CheckParseInput(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        if (bytes.IsEmpty || bytes.Length > CompositionLimits.DefaultAggregateSourceBytes)
            throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static JsonElement Parse(ArtifactDefinition artifact, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        CheckParseInput(bytes, cancellationToken);
        return artifact.Format == DefinitionArtifactFormat.Json
            ? FinishNormalization(NormalizeJson(bytes), cancellationToken)
            : ParseNonJson(artifact, bytes, cancellationToken);
    }

    private static async ValueTask<JsonElement> ParseAsync(ArtifactDefinition artifact, ReadOnlyMemory<byte> bytes,
        DefinitionImportWork work, CancellationToken cancellationToken)
    {
        CheckParseInput(bytes, cancellationToken);
        if (artifact.Format != DefinitionArtifactFormat.Json) return ParseNonJson(artifact, bytes, cancellationToken);
        using JsonDocument parsed = OpenJson(bytes);
        byte[] normalized = work.CooperativeYield is { } cooperativeYield
            ? await DefinitionJson.CanonicalizeAsync(parsed.RootElement, cooperativeYield,
                keyPolicy: CompositionKeyPolicy.Exact, cancellationToken: cancellationToken).ConfigureAwait(continueOnCapturedContext: false)
            : DefinitionJson.Canonicalize(parsed.RootElement, keyPolicy: CompositionKeyPolicy.Exact);
        return FinishNormalization(normalized, cancellationToken);
    }

    private static JsonElement ParseNonJson(ArtifactDefinition artifact, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        if (artifact.Format == DefinitionArtifactFormat.Yaml)
            return FinishNormalization(CompositionNormalizer.WriteJson(CompositionYamlParser.Parse(bytes, CompositionLimits.Default,
                cancellationToken, keyPolicy: CompositionKeyPolicy.Exact), cancellationToken), cancellationToken);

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

    private static byte[] NormalizeJson(ReadOnlyMemory<byte> bytes)
    {
        using JsonDocument parsed = OpenJson(bytes);
        return DefinitionJson.Canonicalize(parsed.RootElement, keyPolicy: CompositionKeyPolicy.Exact);
    }

    private static JsonDocument OpenJson(ReadOnlyMemory<byte> bytes)
    {
        _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetCharCount(bytes.Span);
        return JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = CompositionLimits.DefaultNestingDepth });
    }

    private static JsonElement FinishNormalization(byte[] normalized, CancellationToken cancellationToken)
    {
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
