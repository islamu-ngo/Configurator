namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Secrets;

public static class DefinitionValidator
{
    public static DefinitionValidationResult Validate(PreparationDefinition definition, AnswerSnapshot answers,
        CancellationToken cancellationToken = default) =>
        DefinitionValidationSession.Run(definition, answers, draft: false, cancellationToken);

    internal static DefinitionValidationResult Validate(PreparationDefinition definition, DefinitionEvaluationInput answers,
        CancellationToken cancellationToken = default) =>
        DefinitionValidationSession.Run(definition, answers, draft: false, cancellationToken);

    /// <summary>Defers missing secret leaves only. Supplied invalid values remain blocking.</summary>
    public static DefinitionValidationResult ValidateDraft(PreparationDefinition definition, AnswerSnapshot answers,
        CancellationToken cancellationToken = default) =>
        DefinitionValidationSession.Run(definition, answers, draft: true, cancellationToken);

    internal static ValueTask<DefinitionValidationResult> ValidateSuppliedAsync(PreparationDefinition definition,
        DefinitionImportEvidence evidence, DefinitionImportWork work, Func<DefinitionDiagnostic, ValueTask> diagnosticObserved,
        CancellationToken cancellationToken) =>
        DefinitionValidationSession.RunAsync(definition, evidence.Answers, draft: false, cancellationToken, evidence, work, diagnosticObserved);

    internal static ValueTask<DefinitionValidationResult> ValidateImportAsync(PreparationDefinition definition, AnswerSnapshot answers,
        DefinitionImportWork work, CancellationToken cancellationToken) =>
        DefinitionValidationSession.RunAsync(definition, answers, draft: false, cancellationToken, work: work);

    internal static ValueTask<DefinitionValidationResult> ValidateCooperativeAsync(PreparationDefinition definition, AnswerSnapshot answers,
        bool draft, CooperativeYieldGate? yieldGate, CancellationToken cancellationToken) =>
        DefinitionValidationSession.RunAsync(definition, answers, draft, cancellationToken, yieldGate: yieldGate);

    /// <summary>Resolves only scope-control observations through the ordinary effective-value kernel and shared operation budget.</summary>
    internal static DefinitionValidationResult ObserveScope(PreparationDefinition definition, DefinitionEvaluationInput answers,
        IEnumerable<DefinitionPath> locations, CompositionBudget budget, CancellationToken cancellationToken)
    {
        var observation = new DefinitionConfigurationContext(recipeId: null, scopeId: null, ready: true, [], locations);
        DefinitionValidationResult result = DefinitionValidationSession.Run(definition, answers, draft: false, cancellationToken,
            scopeObservation: observation, sharedBudget: budget);
        if (result.Diagnostics.Any(diagnostic => diagnostic.Code == "validation-limit"))
            throw new CompositionException(CompositionFailureCode.LimitExceeded);
        return result;
    }

    internal static async ValueTask<JsonElement> ElementAsync(JsonNode? value, DefinitionImportWork? work)
    {
        if (work?.CooperativeYield is not { } cooperativeYield) return Element(value, work);
        CancellationToken cancellationToken = work.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        if (value is not (JsonObject or JsonArray)) return Element(value);
        int materializedNodes = 0;
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        using (var nodes = WriteElementSteps(writer, value, cancellationToken))
            while (nodes.MoveNext())
                // Materialization is scheduling work, not another semantic evaluation.
                if (++materializedNodes % 1024 == 0)
                {
                    await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    internal static JsonElement Element(JsonNode? value, DefinitionImportWork? work)
    {
        if (work is null) return Element(value);
        CancellationToken cancellationToken = work.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        if (value is not (JsonObject or JsonArray)) return Element(value);
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        using (var nodes = WriteElementSteps(writer, value, cancellationToken))
            while (nodes.MoveNext()) { }
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private static IEnumerator<bool> WriteElementSteps(Utf8JsonWriter writer, JsonNode? node, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return true;
        switch (node)
        {
            case JsonObject mapping:
                writer.WriteStartObject();
                foreach ((string name, JsonNode? child) in mapping)
                {
                    writer.WritePropertyName(name);
                    using var nodes = WriteElementSteps(writer, child, cancellationToken);
                    while (nodes.MoveNext()) yield return nodes.Current;
                }
                writer.WriteEndObject();
                break;
            case JsonArray sequence:
                writer.WriteStartArray();
                foreach (JsonNode? child in sequence)
                {
                    using var nodes = WriteElementSteps(writer, child, cancellationToken);
                    while (nodes.MoveNext()) yield return nodes.Current;
                }
                writer.WriteEndArray();
                break;
            case null: writer.WriteNullValue(); break;
            default: node.WriteTo(writer); break;
        }
    }

    private static JsonElement Element(JsonNode? value)
    {
        using JsonDocument document = JsonDocument.Parse(value?.ToJsonString() ?? "null");
        return document.RootElement.Clone();
    }

    /// <summary>Checks a supplied value against an already admitted node, including local constraints and secret policy.</summary>
    public static bool ValueValid(DefinitionNode schema, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return ValueValid(schema, value, requireMembers: true);
    }

    /// <summary>
    /// Checks a value against an admitted node. With <paramref name="requireMembers"/> false, an object may omit its
    /// required members: an initial value that opens a container leaves those members as operator obligations.
    /// </summary>
    internal static bool ValueValid(DefinitionNode schema, JsonElement value, bool requireMembers)
    {
        if (!LocalValueValid(schema, value, complete: true)) return false;
        if (value.ValueKind == JsonValueKind.Null) return true;
        if (schema.Variants.Count > 0)
            return SelectVariant(schema, value) is { } branch && ValueValid(branch, value, requireMembers);
        if (schema.Type == DefinitionNodeType.Mapping)
        {
            if (schema.AdditionalProperties is null && value.EnumerateObject().Any(member => !schema.Properties.ContainsKey(member.Name))) return false;
            foreach ((string name, DefinitionNode child) in schema.Properties)
            {
                bool present = value.TryGetProperty(name, out JsonElement supplied);
                if (!present && requireMembers && schema.RequiredSet.Contains(name)
                    || present && !ValueValid(child, supplied, requireMembers)) return false;
            }
            if (schema.AdditionalProperties is { } map)
                foreach (JsonProperty entry in value.EnumerateObject())
                    if (!schema.Properties.ContainsKey(entry.Name) && !ValueValid(map, entry.Value, requireMembers)) return false;
        }
        if (schema.Type == DefinitionNodeType.Sequence)
            foreach (JsonElement item in value.EnumerateArray())
                if (!ValueValid(schema.Items!, item, requireMembers)) return false;
        return true;
    }

    /// <summary>Returns the declared branch selected by a supplied discriminator, without inventing a branch.</summary>
    public static DefinitionNode? SelectVariant(DefinitionNode schema, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(schema);
        if (schema.Discriminator is null || value.ValueKind != JsonValueKind.Object ||
            !value.TryGetProperty(schema.Discriminator, out JsonElement discriminator)) return null;
        return DiscriminatedBranch(schema, discriminator);
    }

    internal static DefinitionNode? DiscriminatedBranch(DefinitionNode schema, JsonElement discriminator) =>
        schema.Variants.FirstOrDefault(branch =>
            JsonElement.DeepEquals(element1: branch.Properties[schema.Discriminator!].Keywords.GetProperty("const"), element2: discriminator));

    internal static async ValueTask<bool> LocalValueValidAsync(DefinitionNode schema, JsonElement value, bool complete = true,
        DefinitionImportWork? work = null)
    {
        if (work?.CooperativeYield is null) return LocalValueValid(schema, value, complete, work);
        using var checks = CheckLocalValue(schema, value, complete);
        while (checks.MoveNext())
        {
            if (checks.Current is { } result) return result;
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        throw new InvalidOperationException("local-validation-result-missing");
    }

    internal static bool LocalValueValid(DefinitionNode schema, JsonElement value, bool complete, DefinitionImportWork? work = null)
    {
        if (work is null && schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence))
            return LocalScalarValueValid(schema, value);
        using var checks = CheckLocalValue(schema, value, complete);
        while (checks.MoveNext())
        {
            if (checks.Current is { } result) return result;
            work?.Visit();
        }
        throw new InvalidOperationException("local-validation-result-missing");
    }

    // A null step charges cooperative work before the check resumes; a bool is the final verdict.
    private static IEnumerator<bool?> CheckLocalValue(DefinitionNode schema, JsonElement value, bool complete)
    {
        yield return null;
        if (!IsNodeValueTypeCompatible(schema, value)) { yield return false; yield break; }
        JsonElement keywords = schema.Keywords;
        if (keywords.TryGetProperty("const", out JsonElement fixedValue) && !JsonElement.DeepEquals(element1: value, element2: fixedValue))
        {
            yield return false;
            yield break;
        }
        if (keywords.TryGetProperty("enum", out JsonElement choices))
        {
            bool found = false;
            foreach (JsonElement choice in choices.EnumerateArray())
            {
                yield return null;
                if (!JsonElement.DeepEquals(element1: value, element2: choice)) continue;
                found = true;
                break;
            }
            if (!found) { yield return false; yield break; }
        }
        if (!LocalScalarConstraintsValid(schema, value, keywords)) { yield return false; yield break; }
        if (value.ValueKind == JsonValueKind.Array && keywords.TryGetProperty("uniqueItems", out JsonElement unique) &&
            unique.GetBoolean())
        {
            var seen = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
            foreach (JsonElement item in value.EnumerateArray())
            {
                yield return null;
                byte[] canonical = DefinitionJson.Canonicalize(item, keyPolicy: CompositionKeyPolicy.Exact);
                string identity;
                try { identity = Convert.ToHexString(SHA256.HashData(canonical)); }
                finally { CryptographicOperations.ZeroMemory(canonical); }
                if (!seen.TryGetValue(identity, out List<JsonElement>? bucket)) seen.Add(identity, bucket = []);
                if (bucket.Any(previous => JsonElement.DeepEquals(element1: previous, element2: item)))
                {
                    yield return false;
                    yield break;
                }
                bucket.Add(item);
            }
        }
        if (complete && value.ValueKind == JsonValueKind.Array)
        {
            if (keywords.TryGetProperty("minItems", out JsonElement minItems) && value.GetArrayLength() < minItems.GetInt32()
                || keywords.TryGetProperty("maxItems", out JsonElement maxItems) && value.GetArrayLength() > maxItems.GetInt32())
            {
                yield return false;
                yield break;
            }
            using var keys = ScanDuplicateKeys(schema, value);
            while (keys.MoveNext())
            {
                if (keys.Current is null) yield return null;
                else if (keys.Current >= 0) { yield return false; yield break; }
            }
        }
        yield return value.ValueKind != JsonValueKind.Object || PropertyCountValid(schema, value.EnumerateObject().Count(), complete);
    }

    internal static bool LocalScalarValueValid(DefinitionNode schema, JsonElement value)
    {
        if (!IsNodeValueTypeCompatible(schema, value)) return false;
        JsonElement keywords = schema.Keywords;
        if (keywords.TryGetProperty("const", out JsonElement fixedValue) && !JsonElement.DeepEquals(element1: value, element2: fixedValue)) return false;
        if (keywords.TryGetProperty("enum", out JsonElement choices))
        {
            bool found = false;
            foreach (JsonElement choice in choices.EnumerateArray())
            {
                if (!JsonElement.DeepEquals(element1: value, element2: choice)) continue;
                found = true;
                break;
            }
            if (!found) return false;
        }
        return LocalScalarConstraintsValid(schema, value, keywords);
    }

    private static bool LocalScalarConstraintsValid(DefinitionNode schema, JsonElement value, JsonElement keywords) =>
        (value.ValueKind != JsonValueKind.String || !StringValueInvalid(schema, value: value, keywords: keywords))
        && (value.ValueKind != JsonValueKind.Number || !NumberValueInvalid(value: value, keywords: keywords));

    private static bool IsNodeValueTypeCompatible(DefinitionNode schema, JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? schema.IsNullable : schema.Type switch
        {
            DefinitionNodeType.Text => value.ValueKind == JsonValueKind.String,
            DefinitionNodeType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            DefinitionNodeType.WholeNumber => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
            DefinitionNodeType.Number => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _),
            DefinitionNodeType.Mapping => value.ValueKind == JsonValueKind.Object,
            DefinitionNodeType.Sequence => value.ValueKind == JsonValueKind.Array,
            _ => false
        };

    private static bool StringValueInvalid(DefinitionNode schema, JsonElement value, JsonElement keywords)
    {
        string text = value.GetString()!;
        if (schema.Secret is { } secret && SecretValueValidator.Validate(secret, text).Count != 0) return true;
        int length = text.EnumerateRunes().Count();
        if (keywords.TryGetProperty("minLength", out JsonElement minimum) && length < minimum.GetInt32()
            || keywords.TryGetProperty("maxLength", out JsonElement maximum) && length > maximum.GetInt32()
            || schema.StartsWith is { } prefix && !text.StartsWith(prefix, StringComparison.Ordinal)
            || schema.EndsWith is { } suffix && !text.EndsWith(suffix, StringComparison.Ordinal)
            || keywords.TryGetProperty("x-configurator", out JsonElement extension)
                && extension.TryGetProperty("notBlank", out JsonElement notBlank) && notBlank.GetBoolean() && string.IsNullOrWhiteSpace(text))
            return true;
        return FormatInvalid(schema, value);
    }

    private static bool NumberValueInvalid(JsonElement value, JsonElement keywords) =>
        !value.TryGetDecimal(out decimal number)
        || keywords.TryGetProperty("minimum", out JsonElement minimum) && number < minimum.GetDecimal()
        || keywords.TryGetProperty("maximum", out JsonElement maximum) && number > maximum.GetDecimal()
        || keywords.TryGetProperty("exclusiveMinimum", out JsonElement exclusiveMinimum) && number <= exclusiveMinimum.GetDecimal()
        || keywords.TryGetProperty("exclusiveMaximum", out JsonElement exclusiveMaximum) && number >= exclusiveMaximum.GetDecimal()
        || keywords.TryGetProperty("multipleOf", out JsonElement multiple) && number % multiple.GetDecimal() != 0;

    internal static bool PropertyCountValid(DefinitionNode schema, int count, bool complete = true) =>
        (!complete || !schema.Keywords.TryGetProperty("minProperties", out JsonElement minimum) || count >= minimum.GetInt32()) &&
        (!schema.Keywords.TryGetProperty("maxProperties", out JsonElement maximum) || count <= maximum.GetInt32());

    internal static int DuplicateIndex(DefinitionNode schema, JsonElement value, DefinitionImportWork? work = null)
    {
        using var keys = ScanDuplicateKeys(schema, value);
        while (keys.MoveNext())
        {
            if (keys.Current is { } index) return index;
            work?.Visit();
        }
        return -1;
    }

    internal static async ValueTask<int> DuplicateIndexAsync(DefinitionNode schema, JsonElement value, DefinitionImportWork? work = null)
    {
        if (work?.CooperativeYield is null) return DuplicateIndex(schema, value, work);
        using var keys = ScanDuplicateKeys(schema, value);
        while (keys.MoveNext())
        {
            if (keys.Current is { } index) return index;
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        return -1;
    }

    // An index identifies a duplicate. Null steps retain the original per-row and per-segment charges.
    private static IEnumerator<int?> ScanDuplicateKeys(DefinitionNode schema, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array) yield break;
        IReadOnlyList<DefinitionPath> paths = DefinitionUniqueKey.Of(schema);
        if (paths.Count == 0) yield break;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var components = new string[paths.Count];
        int index = 0;
        foreach (JsonElement item in value.EnumerateArray())
        {
            yield return null;
            for (int component = 0; component < paths.Count; component++)
            {
                JsonElement key = item;
                foreach (string name in paths[component].Segments)
                {
                    yield return null;
                    if (key.ValueKind != JsonValueKind.Object || !key.TryGetProperty(name, out key)) yield break;
                }
                if (key.ValueKind != JsonValueKind.String) yield break;
                components[component] = key.GetString()!;
            }
            // JSON-encode each component so composite keys cannot collide through separator injection.
            var keyComponents = new JsonArray();
            foreach (string component in components) keyComponents.Add((JsonNode?)JsonValue.Create(component));
            if (!keys.Add(keyComponents.ToJsonString()))
            {
                yield return index;
                yield break;
            }
            index++;
        }
    }

    /// <summary>True when a supplied string violates its asserted format; unknown formats are annotations only.</summary>
    internal static bool FormatInvalid(DefinitionNode schema, JsonElement value) =>
        value.ValueKind == JsonValueKind.String && schema.Keywords.TryGetProperty("format", out JsonElement format)
        && format.ValueKind == JsonValueKind.String
        && (!DefinitionFormatValidator.IsValid(format.GetString()!, value.GetString()!)
            || schema.UrlOptions is { } options && !options.Accepts(value.GetString()!));

    internal static bool ConditionMatches(JsonElement condition, IReadOnlyDictionary<string, JsonElement> values) =>
        EvaluateCondition(condition, values, null) == true;

    internal static bool? EvaluateCondition(JsonElement condition, IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlySet<string>? unresolved, JsonElement? item = null, IReadOnlySet<string>? itemUnknown = null,
        IReadOnlySet<DefinitionPath>? deferredLocations = null, DefinitionPath? itemLocation = null,
        IReadOnlySet<DefinitionPath>? unresolvedLocations = null, CompositionBudget? budget = null,
        IReadOnlySet<DefinitionPath>? invalidLocations = null, DefinitionPath? observationBase = null,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null)
    {
        using var evaluation = EvaluateConditionSteps(condition, values, unresolved, item, itemUnknown,
            deferredLocations, itemLocation, observations, observationBase, invalidLocations,
            unresolvedLocations, budget ?? new(CompositionLimits.Default));
        return DrainCondition(evaluation, work);
    }

    /// <param name="unresolved">Top-level members whose whole value is undecided.</param>
    /// <param name="unresolvedLocations">
    /// Nested values that are undecided; a root reference is undecided only when it overlaps one of them, so a missing
    /// member never hides an answered sibling.
    /// </param>
    internal static async ValueTask<bool?> EvaluateConditionAsync(JsonElement condition, IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlySet<string>? unresolved, JsonElement? item = null, IReadOnlySet<string>? itemUnknown = null,
        IReadOnlySet<DefinitionPath>? deferredLocations = null, DefinitionPath? itemLocation = null,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null,
        DefinitionPath? observationBase = null, IReadOnlySet<DefinitionPath>? invalidLocations = null,
        IReadOnlySet<DefinitionPath>? unresolvedLocations = null, CompositionBudget? budget = null)
    {
        using var evaluation = EvaluateConditionSteps(condition, values, unresolved, item, itemUnknown,
            deferredLocations, itemLocation, observations, observationBase, invalidLocations,
            unresolvedLocations, budget ?? new(CompositionLimits.Default));
        if (work?.CooperativeYield is null) return DrainCondition(evaluation, work);
        while (evaluation.MoveNext())
        {
            if (evaluation.Current != ConditionStep.Checkpoint) return ConditionValue(evaluation.Current);
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        throw new InvalidOperationException("condition-result-missing");
    }

    private static bool? DrainCondition(IEnumerator<ConditionStep> evaluation, DefinitionImportWork? work)
    {
        while (evaluation.MoveNext())
        {
            if (evaluation.Current != ConditionStep.Checkpoint) return ConditionValue(evaluation.Current);
            work?.Visit();
        }
        throw new InvalidOperationException("condition-result-missing");
    }

    private enum ConditionStep { Checkpoint, Unknown, False, True }

    private static ConditionStep ConditionResult(bool? value) => value switch
    {
        true => ConditionStep.True,
        false => ConditionStep.False,
        null => ConditionStep.Unknown
    };

    private static bool? ConditionValue(ConditionStep step) => step switch
    {
        ConditionStep.True => true,
        ConditionStep.False => false,
        ConditionStep.Unknown => null,
        _ => throw new InvalidOperationException("condition-result-missing")
    };

    private static IEnumerator<ConditionStep> EvaluateConditionSteps(JsonElement condition,
        IReadOnlyDictionary<string, JsonElement> values, IReadOnlySet<string>? unresolved,
        JsonElement? item, IReadOnlySet<string>? itemUnknown, IReadOnlySet<DefinitionPath>? deferredLocations,
        DefinitionPath? itemLocation, DefinitionImportEvidence? observations, DefinitionPath? observationBase,
        IReadOnlySet<DefinitionPath>? invalidLocations, IReadOnlySet<DefinitionPath>? unresolvedLocations,
        CompositionBudget budget)
    {
        return Evaluate(condition);

        IEnumerator<ConditionStep> Evaluate(JsonElement node)
        {
            yield return Charge();
            string operation = node.GetProperty("op").GetString()!;
            if (operation is "all" or "any" or "not")
            {
                bool? combined = operation == "all";
                foreach (JsonElement operand in node.GetProperty("operands").EnumerateArray())
                {
                    using var child = Evaluate(operand);
                    while (child.MoveNext() && child.Current == ConditionStep.Checkpoint)
                        yield return ConditionStep.Checkpoint;
                    bool? result = ConditionValue(child.Current);
                    if (operation == "not")
                    {
                        yield return ConditionResult(!result);
                        yield break;
                    }
                    combined = operation == "all" ? combined & result : combined | result;
                    if (combined == (operation == "any")) break;
                }
                yield return ConditionResult(combined);
                yield break;
            }

            JsonElement reference = node.GetProperty("reference");
            bool? present = Read(reference, operation, out JsonElement value);
            if (operation == "exists" || present is null)
            {
                yield return ConditionResult(present);
                yield break;
            }
            if (node.TryGetProperty("otherReference", out JsonElement otherReference))
            {
                bool? otherPresent = Read(otherReference, operation, out JsonElement other);
                yield return ConditionResult(otherPresent is null ? null : present == true && otherPresent == true && (operation switch
                {
                    "equalsRef" => JsonElement.DeepEquals(element1: value, element2: other),
                    "notEqualsRef" => !JsonElement.DeepEquals(element1: value, element2: other),
                    "ltRef" or "lteRef" => Compare(left: value, right: other, operation),
                    _ => throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperation)
                }));
                yield break;
            }
            if (present != true)
            {
                yield return ConditionStep.False;
                yield break;
            }

            switch (operation)
            {
                case "in":
                case "contains":
                    using (var membership = operation == "in" ? Contains(node.GetProperty("values"), value)
                        : Contains(value, node.GetProperty("value")))
                        while (membership.MoveNext()) yield return membership.Current;
                    break;
                case "containsAny":
                case "containsAll":
                    using (var membership = CompareMembership(value, node, all: operation == "containsAll"))
                        while (membership.MoveNext()) yield return membership.Current;
                    break;
                default:
                    yield return ConditionResult(operation switch
                    {
                        "equals" => JsonElement.DeepEquals(element1: value, element2: node.GetProperty("value")),
                        "notEquals" => !JsonElement.DeepEquals(element1: value, element2: node.GetProperty("value")),
                        "gt" or "gte" or "lt" or "lte" => Compare(left: value, right: node.GetProperty("value"), operation),
                        _ => throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperation)
                    });
                    break;
            }
        }

        bool? Read(JsonElement operand, string operation, out JsonElement resolved)
        {
            resolved = default;
            DefinitionPath path = DefinitionPath.Parse(operand.GetProperty("path").GetString()!);
            bool itemScoped = operand.GetProperty("scope").GetString() == "item";
            IReadOnlySet<string>? unknown = itemScoped ? itemUnknown : unresolved;
            if (unknown is not null && (path.Segments.Count == 0 ? unknown.Count != 0 : unknown.Contains(path.Segments[0])))
                return null;
            if (itemScoped && itemLocation is null)
                return TryResolveReference(operand, values, item, out resolved);
            DefinitionPath? prefix = itemScoped ? itemLocation : observationBase;
            DefinitionPath concrete = prefix is null ? path : DefinitionPath.FromSegments(prefix.Segments.Concat(path.Segments));
            if (Overlaps(invalidLocations, concrete) || Overlaps(unresolvedLocations, concrete)
                || Overlaps(deferredLocations, concrete)) return null;
            if (observations is not null && (observations.State(concrete) == DefinitionImportObservationState.Unobserved
                || operation != "exists" && !observations.Complete(concrete))) return null;
            return TryResolveReference(operand, values, item, out resolved);
        }

        static bool Overlaps(IReadOnlySet<DefinitionPath>? paths, DefinitionPath path) =>
            paths?.Any(candidate => DefinitionImportProjection.IsPrefix(prefix: candidate, path: path)
                || DefinitionImportProjection.IsPrefix(prefix: path, path: candidate)) == true;

        ConditionStep Charge()
        {
            budget.Node(1);
            return ConditionStep.Checkpoint;
        }

        IEnumerator<ConditionStep> Contains(JsonElement sequence, JsonElement literal)
        {
            if (sequence.ValueKind == JsonValueKind.Array)
                foreach (JsonElement candidate in sequence.EnumerateArray())
                {
                    yield return Charge();
                    if (!JsonElement.DeepEquals(element1: candidate, element2: literal)) continue;
                    yield return ConditionStep.True;
                    yield break;
                }
            yield return ConditionStep.False;
        }

        IEnumerator<ConditionStep> CompareMembership(JsonElement value, JsonElement node, bool all)
        {
            if (value.ValueKind != JsonValueKind.Array)
            {
                yield return ConditionStep.False;
                yield break;
            }
            foreach (JsonElement literal in node.GetProperty("values").EnumerateArray())
            {
                yield return Charge();
                using var candidates = Contains(value, literal);
                while (candidates.MoveNext() && candidates.Current == ConditionStep.Checkpoint)
                    yield return ConditionStep.Checkpoint;
                if (ConditionValue(candidates.Current) == all) continue;
                yield return ConditionResult(!all);
                yield break;
            }
            yield return ConditionResult(all);
        }

        static bool Compare(JsonElement left, JsonElement right, string operation) =>
            left.ValueKind == JsonValueKind.Number && right.ValueKind == JsonValueKind.Number
            && left.TryGetDecimal(out decimal a) && right.TryGetDecimal(out decimal b)
            && operation switch
            {
                "gt" => a > b,
                "gte" => a >= b,
                "lt" or "ltRef" => a < b,
                "lte" or "lteRef" => a <= b,
                _ => throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperation)
            };
    }

    internal static bool TryResolveReference(JsonElement reference, IReadOnlyDictionary<string, JsonElement> values,
        JsonElement? item, out JsonElement value)
    {
        DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
        int start = 0;
        if (reference.GetProperty("scope").GetString() == "item")
        {
            if (item is null) { value = default; return false; }
            value = item.Value;
        }
        else if (path.Segments.Count == 0)
        {
            var root = new JsonObject();
            foreach ((string name, JsonElement supplied) in values)
                root.Add(name, JsonNode.Parse(supplied.GetRawText()));
            value = JsonSerializer.SerializeToElement(root, CoreJsonContext.Default.JsonObject);
            return true;
        }
        else
        {
            if (!values.TryGetValue(path.Segments[0], out value)) return false;
            start = 1;
        }
        for (int index = start; index < path.Segments.Count; index++)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                if (!value.TryGetProperty(path.Segments[index], out value)) return false;
            }
            else if (value.ValueKind == JsonValueKind.Array && path.TryGetArrayIndex(index, out int position)
                && position < value.GetArrayLength()) value = value[position];
            else { value = default; return false; }
        }
        return true;
    }

    internal static IEnumerable<string> References(JsonElement condition)
        => ScopedReferences(condition, "root");

    internal static IEnumerable<string> SchemaReferences(DefinitionNode schema, string scope, DefinitionImportWork? work = null)
    {
        if (work is not null)
        {
            var charged = new List<string>();
            using var steps = ScanChargedReferences(schema, scope, charged);
            while (steps.MoveNext()) work.Visit();
            return DistinctReferences(charged);
        }
        if (schema.GetCachedReferences(scope) is { } cached) return cached;
        var references = new List<string>();
        foreach (JsonElement condition in NodeConditions(schema))
            references.AddRange(ScopedReferences(condition, scope));
        using var children = EnumerateReferenceChildren(schema, scope);
        while (children.MoveNext())
            references.AddRange(SchemaReferences(children.Current, scope));
        string[] result = DistinctReferences(references);
        schema.CacheReferences(scope, result);
        return result;
    }

    internal static async ValueTask<IEnumerable<string>> SchemaReferencesAsync(DefinitionNode schema, string scope,
        DefinitionImportWork? work = null)
    {
        if (work?.CooperativeYield is null) return SchemaReferences(schema, scope, work);
        var references = new List<string>();
        using var steps = ScanChargedReferences(schema, scope, references);
        while (steps.MoveNext()) await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        return DistinctReferences(references);
    }

    private static IEnumerator<bool> ScanChargedReferences(DefinitionNode schema, string scope, List<string> references)
    {
        yield return true;
        foreach (JsonElement condition in NodeConditions(schema))
            foreach (DefinitionPath path in ConditionReferencePaths(condition, scope))
            {
                yield return true;
                if (path.Segments.Count != 0) references.Add(path.Segments[0]);
            }
        using var children = EnumerateReferenceChildren(schema, scope);
        while (children.MoveNext())
        {
            using var steps = ScanChargedReferences(children.Current, scope, references);
            while (steps.MoveNext()) yield return steps.Current;
        }
    }

    private static IEnumerator<DefinitionNode> EnumerateReferenceChildren(DefinitionNode schema, string scope)
    {
        foreach (DefinitionNode child in schema.Properties.Values) yield return child;
        foreach (DefinitionNode variant in schema.Variants) yield return variant;
        if (schema.AdditionalProperties is { } additional) yield return additional;
        if (scope == "root" && schema.Items is { } items) yield return items;
    }

    private static string[] DistinctReferences(List<string> references) =>
        references.Count == 0 ? [] : references.Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// The node's own collection conditions: <c>applicableWhen</c> decides whether it is collected and
    /// <c>requiredWhen</c> whether it must be supplied. Both read other answers, so both order evaluation.
    /// </summary>
    internal static IReadOnlyList<JsonElement> NodeConditions(DefinitionNode node)
    {
        if (!node.Keywords.TryGetProperty("x-configurator", out JsonElement extension)) return [];
        var conditions = new List<JsonElement>(2);
        if (extension.TryGetProperty("applicableWhen", out JsonElement applicable)) conditions.Add(applicable);
        if (extension.TryGetProperty("requiredWhen", out JsonElement requirement)) conditions.Add(requirement);
        return conditions;
    }

    /// <summary>Full scoped reference paths of one condition tree, for ordering nested siblings.</summary>
    internal static IReadOnlyList<DefinitionPath> ConditionReferencePaths(JsonElement condition, string scope) =>
        EnumerateConditionReferences(condition)
            .Where(reference => reference.GetProperty("scope").GetString() == scope)
            .Select(reference => DefinitionPath.Parse(reference.GetProperty("path").GetString()!)).ToArray();

    internal static IReadOnlyList<JsonElement> EnumerateConditionReferences(JsonElement condition)
    {
        var references = new List<JsonElement>();
        Collect(condition);
        return references;

        void Collect(JsonElement node)
        {
            if (node.TryGetProperty("reference", out JsonElement reference)) references.Add(reference);
            if (node.TryGetProperty("otherReference", out JsonElement other)) references.Add(other);
            if (node.TryGetProperty("operands", out JsonElement operands))
                foreach (JsonElement operand in operands.EnumerateArray())
                    Collect(operand);
        }
    }

    /// <summary>
    /// Full root-scoped reference paths declared anywhere in a schema subtree, including list items, so a
    /// mapping can resolve the siblings its descendants depend on before evaluating them.
    /// </summary>
    internal static IReadOnlyList<DefinitionPath> SchemaReferencePaths(DefinitionNode schema, DefinitionImportWork? work = null)
    {
        if (work is null && schema.GetCachedRootReferencePaths() is { } cached) return cached;
        var paths = new List<DefinitionPath>();
        using var nodes = EnumerateRootReferenceNodes(schema);
        while (nodes.MoveNext())
        {
            work?.Visit();
            AddRootReferencePaths(paths, nodes.Current);
        }
        DefinitionPath[] result = paths.ToArray();
        if (work is null) schema.CacheRootReferencePaths(result);
        return result;
    }

    internal static async ValueTask<IReadOnlyList<DefinitionPath>> SchemaReferencePathsAsync(DefinitionNode schema,
        DefinitionImportWork? work)
    {
        if (work?.CooperativeYield is null) return SchemaReferencePaths(schema, work);
        var paths = new List<DefinitionPath>();
        using var nodes = EnumerateRootReferenceNodes(schema);
        while (nodes.MoveNext())
        {
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
            AddRootReferencePaths(paths, nodes.Current);
        }
        return paths.ToArray();
    }

    private static IEnumerator<DefinitionNode> EnumerateRootReferenceNodes(DefinitionNode schema)
    {
        var pending = new Stack<DefinitionNode>();
        pending.Push(schema);
        while (pending.TryPop(out DefinitionNode? node))
        {
            yield return node;
            foreach (DefinitionNode child in node.Properties.Values) pending.Push(child);
            foreach (DefinitionNode variant in node.Variants) pending.Push(variant);
            if (node.Items is not null) pending.Push(node.Items);
            if (node.AdditionalProperties is not null) pending.Push(node.AdditionalProperties);
        }
    }

    private static void AddRootReferencePaths(List<DefinitionPath> paths, DefinitionNode node)
    {
        foreach (JsonElement condition in NodeConditions(node))
            paths.AddRange(ConditionReferencePaths(condition, "root"));
    }

    /// <summary>Names of mapping members at <paramref name="location"/> that a member's subtree depends on.</summary>
    internal static IEnumerable<string> SiblingDependencies(IEnumerable<DefinitionPath> references,
        IReadOnlyList<string> location, string member, DefinitionNode scope) =>
        references.Where(path => path.Segments.Count > location.Count
                && path.Segments.Take(location.Count).SequenceEqual(location, StringComparer.Ordinal)
                && path.Segments[location.Count] != member && scope.Properties.ContainsKey(path.Segments[location.Count]))
            .Select(path => path.Segments[location.Count]).Distinct(StringComparer.Ordinal);

    internal static IEnumerable<string> ScopedReferences(JsonElement condition, string scope) =>
        ConditionReferencePaths(condition, scope).Where(path => path.Segments.Count != 0)
            .Select(path => path.Segments[0]).ToArray();

    internal static ValueTask<bool?> EvaluateGuardAsync(JsonElement guard, JsonObject values, IReadOnlySet<string> unknown,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null,
        DefinitionPath? observationBase = null, IReadOnlySet<DefinitionPath>? invalidLocations = null) =>
        EvaluateGuardAsync(guard, GuardValues(values), unknown, observations, work, observationBase, invalidLocations);

    internal static bool? EvaluateGuard(JsonElement guard, JsonObject values, IReadOnlySet<string> unknown,
        DefinitionPath observationBase, IReadOnlySet<DefinitionPath> invalidLocations, DefinitionImportEvidence? observations,
        DefinitionImportWork? work) =>
        EvaluateGuard(guard, GuardValues(values), unknown, observationBase, invalidLocations, observations, work);

    private static Dictionary<string, JsonElement> GuardValues(JsonObject values) =>
        values.ToDictionary(property => property.Key, property => Element(property.Value), StringComparer.Ordinal);

    internal static bool? EvaluateGuard(JsonElement guard, IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlySet<string> unknown, DefinitionPath? observationBase = null, IReadOnlySet<DefinitionPath>? invalidLocations = null,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null) =>
        EvaluateCondition(BuildGuardCondition(guard), values, unknown, invalidLocations: invalidLocations, observationBase: observationBase,
            observations: observations, work: work);

    internal static ValueTask<bool?> EvaluateGuardAsync(JsonElement guard, IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlySet<string> unknown, DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null,
        DefinitionPath? observationBase = null, IReadOnlySet<DefinitionPath>? invalidLocations = null) =>
        EvaluateConditionAsync(BuildGuardCondition(guard), values, unknown, observations: observations, work: work,
            observationBase: observationBase, invalidLocations: invalidLocations);

    private static JsonElement BuildGuardCondition(JsonElement guard)
    {
        var operands = new JsonArray();
        JsonObject Reference(string name) => new()
        {
            ["scope"] = "root",
            ["path"] = DefinitionPath.FromSegments([name]).ToPointer()
        };
        if (guard.TryGetProperty("required", out var required))
            foreach (JsonElement name in required.EnumerateArray())
                operands.Add((JsonNode)new JsonObject { ["op"] = "exists", ["reference"] = Reference(name.GetString()!) });
        if (guard.TryGetProperty("properties", out var properties))
            foreach (JsonProperty property in properties.EnumerateObject())
            {
                bool constant = property.Value.TryGetProperty("const", out var expected);
                var assertion = new JsonObject
                {
                    ["op"] = constant ? "equals" : "in",
                    ["reference"] = Reference(property.Name),
                    [constant ? "value" : "values"] = JsonNode.Parse(
                        (constant ? expected : property.Value.GetProperty("enum")).GetRawText())
                };
                operands.Add((JsonNode)new JsonObject
                {
                    ["op"] = "any",
                    ["operands"] = new JsonArray(
                    new JsonObject
                    {
                        ["op"] = "not",
                        ["operands"] = new JsonArray(
                        new JsonObject { ["op"] = "exists", ["reference"] = Reference(property.Name) })
                    }, assertion)
                });
            }
        return Element(new JsonObject { ["op"] = "all", ["operands"] = operands });
    }
}
