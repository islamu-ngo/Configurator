namespace Configurator.Core.Artifacts;

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

public static class DefinitionArtifactComposer
{
    private static readonly ActivitySource PreparationDiagnostics = new("Configurator.Core.Preparation");

    /// <summary>
    /// Emits a synchronous point observation through ActivityStarted, with only admitted metadata.
    /// The activity's Parent is the caller's ambient activity; disposal restores it before preparation continues.
    /// Activity duration measures notification overhead, not the named preparation operation.
    /// </summary>
    internal static void ObservePreparation(string name, bool? draft = null, string? artifactId = null)
    {
        using Activity? activity = PreparationDiagnostics.CreateActivity(name, ActivityKind.Internal);
        if (activity is null) return;
        if (draft is { } draftMode) activity.SetTag("draft", draftMode);
        if (artifactId is not null) activity.SetTag("artifact.id", artifactId);
        activity.Start();
    }

    public static DefinitionArtifactResult Compose(
        PreparationDefinition definition, string artifactId, AnswerSnapshot answers,
        CancellationToken cancellationToken = default)
        => ComposeCore(definition, artifactId, answers, draft: false, [], cancellationToken);

    internal static DefinitionArtifactResult ComposeCore(PreparationDefinition definition, string artifactId,
        AnswerSnapshot answers, bool draft, List<DefinitionDraftCompletion> completions,
        CancellationToken cancellationToken = default)
        => new ValidatedComposition(definition, answers, draft, cancellationToken).Compose(artifactId, completions);

    /// <summary>Owns validation for exactly one definition, answer snapshot and mode; callers cannot supply validation.</summary>
    internal sealed class ValidatedComposition
    {
        private readonly object _batch = new();
        private readonly PreparationDefinition _definition;
        private readonly long _inputRevision;
        private readonly bool _draft;
        private readonly CancellationToken _cancellationToken;
        private readonly DefinitionValidationResult _validation;
        private readonly CooperativeYieldGate? _yieldGate;

        internal ValidatedComposition(PreparationDefinition definition, AnswerSnapshot answers, bool draft,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(answers);
            _definition = definition;
            _inputRevision = answers.InputRevision;
            _draft = draft;
            _cancellationToken = cancellationToken;
            _validation = draft ? DefinitionValidator.ValidateDraft(definition, answers, cancellationToken)
                : DefinitionValidator.Validate(definition, answers, cancellationToken);
        }

        internal ValidatedComposition(PreparationDefinition definition, DefinitionEvaluationInput answers,
            CancellationToken cancellationToken)
        {
            _definition = definition;
            _inputRevision = answers.InputRevision;
            _cancellationToken = cancellationToken;
            _validation = DefinitionValidator.Validate(definition, answers, cancellationToken);
        }

        private ValidatedComposition(PreparationDefinition definition, long inputRevision, bool draft,
            DefinitionValidationResult validation, CooperativeYieldGate? yieldGate, CancellationToken cancellationToken)
        {
            _definition = definition;
            _inputRevision = inputRevision;
            _draft = draft;
            _validation = validation;
            _yieldGate = yieldGate;
            _cancellationToken = cancellationToken;
        }

        internal static async ValueTask<ValidatedComposition> CreateAsync(PreparationDefinition definition, AnswerSnapshot answers,
            bool draft, CooperativeYieldGate? yieldGate, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(answers);
            cancellationToken.ThrowIfCancellationRequested();
            DefinitionValidationResult validation = await DefinitionValidator.ValidateCooperativeAsync(
                definition, answers, draft, yieldGate, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            return new ValidatedComposition(definition, answers.InputRevision, draft, validation, yieldGate, cancellationToken);
        }

        internal DefinitionValidationResult Validation => _validation;
        private readonly DefinitionExpressionBudget _expressions = new();

        internal DefinitionArtifactResult Compose(string artifactId, List<DefinitionDraftCompletion> completions)
        {
            var execution = new ProjectionExecution();
            try
            {
                using var steps = Steps(artifactId, completions, execution);
                while (steps.MoveNext())
                    if (steps.Current is { } result) return result;
                throw new InvalidOperationException("artifact-projection-result-missing");
            }
            catch (DefinitionException exception) { return execution.Failure(exception.Code); }
            catch (CompositionException) { return new(null, [new(Code: DefinitionDiagnosticCodes.ArtifactLimit, FieldId: "")]); }
        }

        internal async ValueTask<DefinitionArtifactResult> ComposeAsync(string artifactId, List<DefinitionDraftCompletion> completions)
        {
            var execution = new ProjectionExecution();
            try
            {
                using var steps = Steps(artifactId, completions, execution);
                while (steps.MoveNext())
                {
                    if (steps.Current is { } result) return result;
                    if (_yieldGate is not null) await _yieldGate.StepAsync().ConfigureAwait(continueOnCapturedContext: false);
                }
                throw new InvalidOperationException("artifact-projection-result-missing");
            }
            catch (DefinitionException exception) { return execution.Failure(exception.Code); }
            catch (CompositionException) { return new(null, [new(Code: DefinitionDiagnosticCodes.ArtifactLimit, FieldId: "")]); }
        }

        private IEnumerator<DefinitionArtifactResult?> Steps(string artifactId, List<DefinitionDraftCompletion> completions,
            ProjectionExecution execution) =>
            ComposeValidatedSteps(_batch, _definition, artifactId, _inputRevision, _draft, completions, _validation,
                _expressions, execution, _cancellationToken);

        internal bool IsEligible(string artifactId) => _validation.ConfigurationContext is not { } context
            || context.EligibleArtifactIds.Contains(artifactId, StringComparer.Ordinal);

        internal IReadOnlyList<DefinitionDiagnostic> ValidationDiagnostics => _validation.Diagnostics;
    }

    private sealed class ProjectionExecution
    {
        internal Projection? Projection { get; set; }
        internal DefinitionArtifactResult Failure(string code) =>
            new(null, [new(Code: code, FieldId: Projection?.UnresolvedField ?? "")]);
    }

    // A null step marks the original cooperative checkpoint; a non-null result ends the projection.
    private static IEnumerator<DefinitionArtifactResult?> ComposeValidatedSteps(object batch, PreparationDefinition definition, string artifactId,
        long inputRevision, bool draft, List<DefinitionDraftCompletion> completions,
        DefinitionValidationResult validation, DefinitionExpressionBudget expressionBudget, ProjectionExecution execution,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifactId);
        cancellationToken.ThrowIfCancellationRequested();
        ArtifactDefinition? artifact = definition.Artifacts.SingleOrDefault(item => item.Id == artifactId);
        if (artifact is null)
        {
            yield return execution.Failure(DefinitionDiagnosticCodes.ArtifactUnknown);
            yield break;
        }
        if (!validation.IsReady)
        {
            yield return new(null, validation.Diagnostics);
            yield break;
        }
        if (validation.ConfigurationContext is { } context && !context.EligibleArtifactIds.Contains(artifactId, StringComparer.Ordinal))
        {
            yield return execution.Failure(DefinitionDiagnosticCodes.ArtifactContext);
            yield break;
        }

        {
            // Restricted complete output uses supplied effective answers only. Refuse an
            // undecided protected dependency before evaluating even an ancestor's when.
            foreach (DefinitionPath path in artifact.SecretDependencies)
                if (validation.IsPathUndecided(path) || !validation.TryGetEffectiveValue(path, out _))
                {
                    yield return execution.Failure(draft ? DefinitionDiagnosticCodes.DraftDependencyUnresolved : DefinitionDiagnosticCodes.ExpressionUnavailable);
                    yield break;
                }
            Projection projection = new(definition, artifact, draft, completions, validation,
                CompositionLimits.Default, expressionBudget, cancellationToken);
            execution.Projection = projection;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            ObservePreparation("ProjectionStarted");
#endif
            using var buffer = new ZeroingByteBufferWriter();
            bool include;
            using (var writer = new Utf8JsonWriter(buffer))
            {
                using var projected = projection.Project(artifact.Data.GetProperty("projection"),
                    null, null, null, itemPath: "", outputPath: "", 1, writer, null);
                while (projected.MoveNext() && projected.Current == ProjectionStep.Checkpoint) yield return null;
                include = Included(projected.Current);
            }
            // Disposing the writer commits pending bytes to the in-memory buffer before it is read below.
            if (!include)
            {
                yield return execution.Failure(DefinitionDiagnosticCodes.ArtifactOmitted);
                yield break;
            }
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            ObservePreparation("ProjectionCompleted");
#endif
            cancellationToken.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            ObservePreparation("SerializationStarted");
#endif
            if (buffer.WrittenCount > CompositionLimits.DefaultAggregateSourceBytes)
                throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactLimit);

            if (artifact.Format == DefinitionArtifactFormat.Json)
            {
                cancellationToken.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                ObservePreparation("SerializationCompleted");
#endif
                ObservePreparation("ArtifactComposed", artifactId: artifact.Id);
                byte[]? jsonBytes = buffer.WrittenSpan.ToArray();
                try
                {
                    var completed = new DefinitionArtifactResult(new(batch, artifact, inputRevision, jsonBytes), validation.Diagnostics);
                    jsonBytes = null;
                    yield return completed;
                }
                finally
                {
                    if (jsonBytes is not null)
                        CryptographicOperations.ZeroMemory(jsonBytes);
                }
                yield break;
            }

            using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
            byte[]? bytes = null;
            try
            {
                bytes = artifact.Format switch
                {
                    DefinitionArtifactFormat.Yaml => DefinitionArtifactSerializer.WriteYaml(document.RootElement),
                    DefinitionArtifactFormat.Dotenv => DefinitionArtifactSerializer.WriteDotenv(document.RootElement,
                        artifact, definition.Configuration, draft, completions, cancellationToken),
                    DefinitionArtifactFormat.Markdown => DefinitionArtifactSerializer.WriteMarkdown(document.RootElement),
                    _ => throw new DefinitionException(DefinitionDiagnosticCodes.FormatInvalid)
                };
                if (draft && completions.Count > 0 && artifact.Format == DefinitionArtifactFormat.Dotenv)
                {
                    byte[] original = bytes;
                    bytes = Encoding.UTF8.GetBytes("# Draft: fill deferred secret keys before use.\n" + Encoding.UTF8.GetString(original));
                    CryptographicOperations.ZeroMemory(original);
                }
                if (bytes.Length > CompositionLimits.DefaultAggregateSourceBytes)
                    throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactLimit);
                cancellationToken.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                ObservePreparation("SerializationCompleted");
#endif
                ObservePreparation("ArtifactComposed", artifactId: artifact.Id);
                var completed = new DefinitionArtifactResult(new(batch, artifact, inputRevision, bytes), validation.Diagnostics);
                bytes = null;
                yield return completed;
            }
            finally
            {
                if (bytes is not null)
                    CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }

    private enum ProjectionStep { Checkpoint, Included, Omitted }

    private static bool Included(ProjectionStep step) => step switch
    {
        ProjectionStep.Included => true,
        ProjectionStep.Omitted => false,
        _ => throw new InvalidOperationException("artifact-projection-result-missing")
    };

    /// <summary>One projection streams directly into canonical UTF-8 JSON bytes with bounded yielding and zero intermediate JsonNode allocations.</summary>
    private sealed class Projection
    {
        private readonly PreparationDefinition _definition;
        private readonly ArtifactDefinition _artifact;
        private readonly bool _draft;
        private readonly List<DefinitionDraftCompletion> _completions;
        private readonly DefinitionValidationResult _validation;
        private readonly CompositionLimits _limits;
        private readonly CancellationToken _cancellationToken;
        private readonly CompositionBudget _budget;
        private readonly IReadOnlySet<string> _unknown;
        private readonly HashSet<string> _activeRoots;
        private int _operations;
        private readonly DefinitionExpressionBudget _expressions;

        internal Projection(PreparationDefinition definition, ArtifactDefinition artifact, bool draft,
            List<DefinitionDraftCompletion> completions, DefinitionValidationResult validation,
            CompositionLimits limits, DefinitionExpressionBudget expressionBudget, CancellationToken cancellationToken)
        {
            _expressions = expressionBudget;
            _definition = definition;
            _artifact = artifact;
            _draft = draft;
            _completions = completions;
            _validation = validation;
            _limits = limits;
            _cancellationToken = cancellationToken;
            _budget = new CompositionBudget(limits);
            _unknown = validation.UndecidedRoots;
            _activeRoots = validation.Fields.Where(field => field.IsActive).Select(field => field.Definition.Name)
                .Concat(validation.Values.Keys).ToHashSet(StringComparer.Ordinal);
        }

        internal string UnresolvedField { get; private set; } = "";

        internal IEnumerator<ProjectionStep> Project(JsonElement projection, JsonElement? item, int? index,
            DefinitionNode? itemSchema, string itemPath, string outputPath, int depth,
            Utf8JsonWriter writer, string? pendingPropertyName)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (++_operations > _limits.ParserEvents)
                throw new DefinitionException(DefinitionDiagnosticCodes.ProjectionLimit);
            yield return ProjectionStep.Checkpoint;
            if (projection.TryGetProperty("when", out JsonElement condition))
            {
                bool? matches = DefinitionValidator.EvaluateCondition(condition, _validation.Values, _draft ? _unknown : null, item,
                    deferredLocations: _draft ? _validation.DeferredLocations : null,
                    unresolvedLocations: _draft ? _validation.UndecidedLocations : null,
                    itemLocation: item is null ? null : DefinitionPath.Parse(itemPath), budget: _budget);
                if (matches is null)
                {
                    string? unresolved = DefinitionValidator.References(condition).FirstOrDefault(_unknown.Contains);
                    if (unresolved is null && item is not null)
                    {
                        DefinitionPath location = DefinitionPath.Parse(itemPath);
                        unresolved = location.Segments.Count > 0 ? location.Segments[0] : null;
                    }
                    UnresolvedField = unresolved is null ? "" : _validation.Fields.FirstOrDefault(field => field.Definition.Name == unresolved)?.Id ?? "";
                    throw new DefinitionException(DefinitionDiagnosticCodes.DraftDependencyUnresolved);
                }
                if (matches == false)
                {
                    yield return ProjectionStep.Omitted;
                    yield break;
                }
            }

            switch (projection.GetProperty("op").GetString())
            {
                case "derive":
                    var plan = _artifact.ExpressionAt(projection);
                    foreach (DefinitionPath path in plan.References)
                    {
                        if (_validation.IsPathUndecided(path)) throw new DefinitionException(DefinitionDiagnosticCodes.DraftDependencyUnresolved);
                        if (!_validation.TryGetEffectiveValue(path, out _))
                        {
                            yield return ProjectionStep.Omitted;
                            yield break;
                        }
                    }
                    string derived = plan.Evaluate(path => _validation.TryGetEffectiveValue(path, out var value)
                        ? value : throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionUnavailable), _expressions);
                    WritePendingPropertyName(writer, pendingPropertyName);
                    writer.WriteStringValue(derived);
                    yield return ProjectionStep.Included;
                    break;
                case "omit":
                    yield return ProjectionStep.Omitted;
                    break;
                case "literal":
                    WritePendingPropertyName(writer, pendingPropertyName);
                    using (var literal = WriteCanonicalElement(writer, projection.GetProperty("value"), depth))
                        while (literal.MoveNext()) yield return literal.Current;
                    yield return ProjectionStep.Included;
                    break;
                case "copy":
                    {
                        JsonElement reference = projection.GetProperty("reference");
                        (DefinitionNode Schema, string Path, bool SecretAncestor) selected = Select(reference, itemSchema, itemPath);
                        CheckUnknown(selected.Path);
                        bool present = DefinitionValidator.TryResolveReference(reference, _validation.Values, item, out JsonElement value);
                        if (_draft)
                        {
                            using var copy = CopyField(selected.Schema, present ? value : null, fieldPath: selected.Path, outputPath: outputPath,
                                depth, selected.SecretAncestor, writer, pendingPropertyName, _completions);
                            while (copy.MoveNext()) yield return copy.Current;
                            break;
                        }
                        if (!present)
                        {
                            yield return ProjectionStep.Omitted;
                            break;
                        }
                        WritePendingPropertyName(writer, pendingPropertyName);
                        using (var canonical = WriteCanonicalElement(writer, value, depth))
                            while (canonical.MoveNext()) yield return canonical.Current;
                        yield return ProjectionStep.Included;
                        break;
                    }
                case "index":
                    WritePendingPropertyName(writer, pendingPropertyName);
                    _budget.Node(depth);
                    writer.WriteNumberValue(index!.Value);
                    yield return ProjectionStep.Included;
                    break;
                case "object":
                    {
                        WritePendingPropertyName(writer, pendingPropertyName);
                        _budget.Node(depth);
                        JsonElement members = projection.GetProperty("members");
                        writer.WriteStartObject();
                        int includedMembers = 0;
                        if (DefinitionJson.IsStrictlyOrdinalSorted(members, out _))
                        {
                            foreach (JsonProperty member in members.EnumerateObject())
                            {
                                using var child = Project(member.Value, item, index, itemSchema, itemPath: itemPath,
                                    outputPath: outputPath + "/" + Pointer(member.Name), depth + 1, writer, member.Name);
                                while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                                if (Included(child.Current) && ++includedMembers > CompositionLimits.DefaultMappingEntries)
                                    throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                            }
                        }
                        else
                        {
                            JsonProperty[] sorted = members.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
                            string? previous = null;
                            foreach (JsonProperty member in sorted)
                            {
                                if (previous is not null && string.Equals(a: previous, b: member.Name, StringComparison.Ordinal))
                                    throw new DefinitionException(DefinitionDiagnosticCodes.DuplicateMember);
                                previous = member.Name;
                                using var child = Project(member.Value, item, index, itemSchema, itemPath: itemPath,
                                    outputPath: outputPath + "/" + Pointer(member.Name), depth + 1, writer, member.Name);
                                while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                                if (Included(child.Current) && ++includedMembers > CompositionLimits.DefaultMappingEntries)
                                    throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                            }
                        }
                        writer.WriteEndObject();
                        yield return ProjectionStep.Included;
                        break;
                    }
                case "list":
                    {
                        WritePendingPropertyName(writer, pendingPropertyName);
                        _budget.Node(depth);
                        writer.WriteStartArray();
                        int count = 0;
                        foreach (JsonElement entry in projection.GetProperty("items").EnumerateArray())
                        {
                            using var child = Project(entry, item, index, itemSchema, itemPath: itemPath,
                                outputPath: outputPath + "/" + count.ToString(CultureInfo.InvariantCulture), depth + 1, writer, null);
                            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                            if (Included(child.Current) && ++count > CompositionLimits.DefaultSequenceEntries)
                                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                        }
                        writer.WriteEndArray();
                        yield return ProjectionStep.Included;
                        break;
                    }
                case "repeat":
                    {
                        JsonElement reference = projection.GetProperty("reference");
                        (DefinitionNode Schema, string Path, bool SecretAncestor) selected = Select(reference, itemSchema, itemPath);
                        CheckUnknown(selected.Path);
                        if (!DefinitionValidator.TryResolveReference(reference, _validation.Values, item, out JsonElement source))
                        {
                            yield return ProjectionStep.Omitted;
                            break;
                        }
                        if (source.ValueKind != JsonValueKind.Array) throw new DefinitionException(DefinitionDiagnosticCodes.RepeatSource);
                        WritePendingPropertyName(writer, pendingPropertyName);
                        _budget.Node(depth);
                        writer.WriteStartArray();
                        int position = 0;
                        int count = 0;
                        JsonElement itemProjection = projection.GetProperty("item");
                        foreach (JsonElement entry in source.EnumerateArray())
                        {
                            int itemIndex = position++;
                            using var child = Project(itemProjection, entry, itemIndex, selected.Schema.Items,
                                itemPath: selected.Path + "/" + itemIndex.ToString(CultureInfo.InvariantCulture),
                                outputPath: outputPath + "/" + count.ToString(CultureInfo.InvariantCulture), depth + 1, writer, null);
                            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                            if (Included(child.Current) && ++count > CompositionLimits.DefaultSequenceEntries)
                                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                        }
                        writer.WriteEndArray();
                        yield return ProjectionStep.Included;
                        break;
                    }
                default:
                    throw new DefinitionException(DefinitionDiagnosticCodes.ProjectionOperation);
            }
        }

        private void WritePendingPropertyName(Utf8JsonWriter writer, string? propertyName)
        {
            if (propertyName is null) return;
            _budget.Scalar(propertyName);
            DefinitionJson.ValidateUtf8Scalar(propertyName);
            writer.WritePropertyName(propertyName);
        }

        private IEnumerator<ProjectionStep> WriteCanonicalElement(Utf8JsonWriter writer, JsonElement value, int depth)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            yield return ProjectionStep.Checkpoint;
            _budget.Node(depth);
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    if (DefinitionJson.IsStrictlyOrdinalSorted(value, out int propertyCount))
                    {
                        if (propertyCount > CompositionLimits.DefaultMappingEntries)
                            throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                        writer.WriteStartObject();
                        foreach (JsonProperty property in value.EnumerateObject())
                        {
                            _budget.Scalar(property.Name);
                            DefinitionJson.ValidateUtf8Scalar(property.Name);
                            writer.WritePropertyName(property.Name);
                            using var child = WriteCanonicalElement(writer, property.Value, depth + 1);
                            while (child.MoveNext()) yield return child.Current;
                        }
                        writer.WriteEndObject();
                    }
                    else
                    {
                        JsonProperty[] sorted = value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
                        if (sorted.Length > CompositionLimits.DefaultMappingEntries)
                            throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                        writer.WriteStartObject();
                        string? previous = null;
                        foreach (JsonProperty property in sorted)
                        {
                            if (previous is not null && string.Equals(a: previous, b: property.Name, StringComparison.Ordinal))
                                throw new DefinitionException(DefinitionDiagnosticCodes.DuplicateMember);
                            previous = property.Name;
                            _budget.Scalar(property.Name);
                            DefinitionJson.ValidateUtf8Scalar(property.Name);
                            writer.WritePropertyName(property.Name);
                            using var child = WriteCanonicalElement(writer, property.Value, depth + 1);
                            while (child.MoveNext()) yield return child.Current;
                        }
                        writer.WriteEndObject();
                    }
                    break;
                case JsonValueKind.Array:
                    if (value.GetArrayLength() > CompositionLimits.DefaultSequenceEntries)
                        throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                    writer.WriteStartArray();
                    foreach (JsonElement element in value.EnumerateArray())
                    {
                        using var child = WriteCanonicalElement(writer, element, depth + 1);
                        while (child.MoveNext()) yield return child.Current;
                    }
                    writer.WriteEndArray();
                    break;
                case JsonValueKind.String:
                    string text = value.GetString()!;
                    _budget.Scalar(text);
                    DefinitionJson.ValidateUtf8Scalar(text);
                    writer.WriteStringValue(text);
                    break;
                case JsonValueKind.Number:
                    string raw = value.GetRawText();
                    _budget.Scalar(raw);
                    writer.WriteRawValue(DefinitionJson.CanonicalizeNumber(value, CompositionKeyPolicy.Exact));
                    break;
                case JsonValueKind.True:
                    _budget.Scalar("true");
                    writer.WriteBooleanValue(value: true);
                    break;
                case JsonValueKind.False:
                    _budget.Scalar("false");
                    writer.WriteBooleanValue(value: false);
                    break;
                case JsonValueKind.Null:
                    _budget.Scalar("null");
                    writer.WriteNullValue();
                    break;
                default:
                    throw new DefinitionException(DefinitionDiagnosticCodes.ValueInvalid);
            }
        }

        private (DefinitionNode Schema, string Path, bool SecretAncestor) Select(JsonElement reference,
            DefinitionNode? itemSchema, string itemPath)
        {
            bool relative = reference.GetProperty("scope").GetString() == "item";
            DefinitionNode schema = relative ? itemSchema! : _definition.Configuration;
            bool secret = false;
            if (relative)
            {
                DefinitionNode ancestor = _definition.Configuration;
                foreach (string segment in DefinitionPath.Parse(itemPath).Segments)
                {
                    secret |= FieldDefinition.SensitivityOf(ancestor) == FieldSensitivity.Secret;
                    ancestor = ancestor.Type == DefinitionNodeType.Mapping ? ancestor.Properties[segment] : ancestor.Items!;
                }
            }
            DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
            foreach (string segment in path.Segments)
            {
                secret |= FieldDefinition.SensitivityOf(schema) == FieldSensitivity.Secret;
                schema = schema.Type == DefinitionNodeType.Mapping ? schema.Properties[segment] : schema.Items!;
            }
            return (schema, (relative ? itemPath : "") + path.ToPointer(), secret);
        }

        private void CheckUnknown(string sourcePath)
        {
            if (!_draft) return;
            DefinitionPath path = DefinitionPath.Parse(sourcePath);
            string? unresolved = path.Segments.Count == 0 ? _validation.UnresolvedFields.FirstOrDefault()
                : _validation.UnresolvedFields.Contains(path.Segments[0]) ? path.Segments[0] : null;
            // A nested undecided value blocks only copies that read it or contain it.
            unresolved ??= _validation.UnresolvedLocations.FirstOrDefault(location =>
                DefinitionImportProjection.IsPrefix(prefix: location, path: path) || DefinitionImportProjection.IsPrefix(prefix: path, path: location))
                ?.Segments[0];
            if (unresolved is null) return;
            UnresolvedField = _validation.Fields.FirstOrDefault(field => field.Definition.Name == unresolved)?.Id ?? "";
            throw new DefinitionException(DefinitionDiagnosticCodes.DraftDependencyUnresolved);
        }

        private IEnumerator<ProjectionStep> CopyField(DefinitionNode schema, JsonElement? value, string fieldPath,
            string outputPath, int depth, bool secretAncestor, Utf8JsonWriter writer, string? pendingPropertyName,
            List<DefinitionDraftCompletion> completions, string? completionFieldPath = null,
            string? completionOutputPath = null)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            yield return ProjectionStep.Checkpoint;
            DefinitionPath location = DefinitionPath.Parse(fieldPath);
            if (_validation.ConfigurationContext is { } context && !context.Includes(location.Segments)
                || location.Segments.Count > 0 && !_activeRoots.Contains(location.Segments[0]))
            {
                yield return ProjectionStep.Omitted;
                yield break;
            }
            bool secret = secretAncestor || FieldDefinition.SensitivityOf(schema) == FieldSensitivity.Secret;
            completionFieldPath ??= fieldPath;
            completionOutputPath ??= outputPath;
            if (value is { ValueKind: not JsonValueKind.Null } variantValue && schema.Variants.Count > 0)
            {
                DefinitionNode branch = DefinitionValidator.SelectVariant(schema, variantValue)
                    ?? throw new DefinitionException(DefinitionDiagnosticCodes.ValueVariant);
                using var child = CopyField(branch, value, fieldPath: fieldPath, outputPath: outputPath, depth, secret,
                    writer, pendingPropertyName, completions, completionFieldPath: completionFieldPath, completionOutputPath: completionOutputPath);
                while (child.MoveNext()) yield return child.Current;
                yield break;
            }
            if (secret && !value.HasValue && _validation.DeferredLocations.Contains(location))
            {
                WritePendingPropertyName(writer, pendingPropertyName);
                _budget.Node(depth);
                completions.Add(new(ArtifactId: _artifact.Id, FieldPath: completionFieldPath, OutputPath: completionOutputPath));
                if (schema.Type == DefinitionNodeType.Text || _artifact.Format is DefinitionArtifactFormat.Dotenv or DefinitionArtifactFormat.Markdown)
                    writer.WriteStringValue("");
                else
                    writer.WriteNullValue();
                yield return ProjectionStep.Included;
                yield break;
            }
            if (!value.HasValue)
            {
                yield return ProjectionStep.Omitted;
                yield break;
            }
            if (value.Value.ValueKind == JsonValueKind.Null)
            {
                WritePendingPropertyName(writer, pendingPropertyName);
                using var canonical = WriteCanonicalElement(writer, value.Value, depth);
                while (canonical.MoveNext()) yield return canonical.Current;
                yield return ProjectionStep.Included;
                yield break;
            }
            if (schema.Type == DefinitionNodeType.Mapping)
            {
                WritePendingPropertyName(writer, pendingPropertyName);
                _budget.Node(depth);
                writer.WriteStartObject();
                int writtenEntries = 0;
                if (schema.AdditionalProperties is not { } map)
                {
                    foreach ((string name, DefinitionNode property) in schema.Properties)
                    {
                        bool exists = value.Value.TryGetProperty(name, out JsonElement childValue);
                        string escaped = "/" + Pointer(name);
                        using var child = CopyField(property, exists ? childValue : null,
                            fieldPath: fieldPath + escaped, outputPath: outputPath + escaped, depth + 1, secret,
                            writer, name, completions, completionFieldPath: completionFieldPath + escaped, completionOutputPath: completionOutputPath + escaped);
                        while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                        if (Included(child.Current) && ++writtenEntries > CompositionLimits.DefaultMappingEntries)
                            throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                    }
                }
                else if (schema.Properties.Count == 0 && DefinitionJson.IsStrictlyOrdinalSorted(value.Value, out _))
                {
                    int entry = 0;
                    foreach (JsonProperty property in value.Value.EnumerateObject())
                    {
                        string escaped = "/" + Pointer(property.Name);
                        string ordinal = "/@entry/" + entry.ToString(CultureInfo.InvariantCulture);
                        using var child = CopyField(map, property.Value,
                            fieldPath: fieldPath + escaped, outputPath: outputPath + escaped, depth + 1, secret,
                            writer, property.Name, completions, completionFieldPath: completionFieldPath + ordinal, completionOutputPath: completionOutputPath + ordinal);
                        while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                        if (!Included(child.Current)) _budget.Scalar(property.Name);
                        else if (++writtenEntries > CompositionLimits.DefaultMappingEntries)
                            throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                        entry++;
                    }
                }
                else
                {
                    var mapEntries = new List<(string Name, JsonElement Value, int EntryIndex)>();
                    int entry = 0;
                    bool mapSorted = true;
                    string? previousMap = null;
                    foreach (JsonProperty property in value.Value.EnumerateObject())
                    {
                        if (schema.Properties.ContainsKey(property.Name)) continue;
                        if (previousMap is not null && string.CompareOrdinal(strA: previousMap, strB: property.Name) >= 0)
                            mapSorted = false;
                        previousMap = property.Name;
                        mapEntries.Add((property.Name, property.Value, entry++));
                    }
                    if (!mapSorted)
                        mapEntries.Sort(static (left, right) => StringComparer.Ordinal.Compare(x: left.Name, y: right.Name));

                    List<DefinitionDraftCompletion>? mapCompletions = schema.Properties.Count > 0 ? [] : null;
                    using IEnumerator<KeyValuePair<string, DefinitionNode>> declaredEnumerator = schema.Properties.GetEnumerator();
                    bool hasDeclared = declaredEnumerator.MoveNext();
                    int mapIndex = 0;
                    while (hasDeclared || mapIndex < mapEntries.Count)
                    {
                        bool takeDeclared = hasDeclared && (mapIndex >= mapEntries.Count
                            || StringComparer.Ordinal.Compare(x: declaredEnumerator.Current.Key, y: mapEntries[mapIndex].Name) < 0);
                        if (takeDeclared)
                        {
                            string name = declaredEnumerator.Current.Key;
                            DefinitionNode property = declaredEnumerator.Current.Value;
                            hasDeclared = declaredEnumerator.MoveNext();
                            bool exists = value.Value.TryGetProperty(name, out JsonElement childValue);
                            string escaped = "/" + Pointer(name);
                            using var child = CopyField(property, exists ? childValue : null,
                                fieldPath: fieldPath + escaped, outputPath: outputPath + escaped, depth + 1, secret,
                                writer, name, completions, completionFieldPath: completionFieldPath + escaped, completionOutputPath: completionOutputPath + escaped);
                            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                            if (Included(child.Current) && ++writtenEntries > CompositionLimits.DefaultMappingEntries)
                                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                        }
                        else
                        {
                            (string name, JsonElement entryValue, int entryOrdinal) = mapEntries[mapIndex++];
                            string escaped = "/" + Pointer(name);
                            string ordinal = "/@entry/" + entryOrdinal.ToString(CultureInfo.InvariantCulture);
                            using var child = CopyField(map, entryValue,
                                fieldPath: fieldPath + escaped, outputPath: outputPath + escaped, depth + 1, secret,
                                writer, name, mapCompletions ?? completions, completionFieldPath: completionFieldPath + ordinal, completionOutputPath: completionOutputPath + ordinal);
                            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                            if (!Included(child.Current)) _budget.Scalar(name);
                            else if (++writtenEntries > CompositionLimits.DefaultMappingEntries)
                                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                        }
                    }
                    if (mapCompletions is { Count: > 0 })
                        completions.AddRange(mapCompletions);
                }
                writer.WriteEndObject();
                yield return ProjectionStep.Included;
                yield break;
            }
            if (schema.Type == DefinitionNodeType.Sequence)
            {
                WritePendingPropertyName(writer, pendingPropertyName);
                _budget.Node(depth);
                writer.WriteStartArray();
                int count = 0;
                foreach (JsonElement row in value.Value.EnumerateArray())
                {
                    string ordinal = "/" + count.ToString(CultureInfo.InvariantCulture);
                    using var child = CopyField(schema.Items!, row, fieldPath: fieldPath + ordinal, outputPath: outputPath + ordinal,
                        depth + 1, secret, writer, null, completions, completionFieldPath: completionFieldPath + ordinal, completionOutputPath: completionOutputPath + ordinal);
                    while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
                    if (!Included(child.Current)) writer.WriteNullValue();
                    if (++count > CompositionLimits.DefaultSequenceEntries)
                        throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                }
                writer.WriteEndArray();
                yield return ProjectionStep.Included;
                yield break;
            }
            WritePendingPropertyName(writer, pendingPropertyName);
            using (var canonical = WriteCanonicalElement(writer, value.Value, depth))
                while (canonical.MoveNext()) yield return canonical.Current;
            yield return ProjectionStep.Included;
        }
    }

    private static string Pointer(string name) => name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);
}
