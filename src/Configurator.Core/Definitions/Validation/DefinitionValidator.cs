namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;

using static Configurator.Core.Definitions.DefinitionConditionEvaluation;
using static Configurator.Core.Definitions.DefinitionLocalValueRules;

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
        DefinitionValidationSession.RunAsync(definition, evidence.Answers, draft: false, evidence, work, diagnosticObserved, null, cancellationToken);

    internal static ValueTask<DefinitionValidationResult> ValidateImportAsync(PreparationDefinition definition, AnswerSnapshot answers,
        DefinitionImportWork work, CancellationToken cancellationToken) =>
        DefinitionValidationSession.RunAsync(definition, answers, draft: false, null, work,
            diagnosticObserved: null, yieldGate: null, cancellationToken);

    internal static ValueTask<DefinitionValidationResult> ValidateCooperativeAsync(PreparationDefinition definition, AnswerSnapshot answers,
        bool draft, CooperativeYieldGate? yieldGate, CancellationToken cancellationToken) =>
        DefinitionValidationSession.RunAsync(definition, answers, draft, observations: null, work: null,
            diagnosticObserved: null, yieldGate, cancellationToken);

    /// <summary>Resolves only scope-control observations through the ordinary effective-value kernel and shared operation budget.</summary>
    internal static DefinitionValidationResult ObserveScope(PreparationDefinition definition, DefinitionEvaluationInput answers,
        IEnumerable<DefinitionPath> locations, CompositionBudget budget, CancellationToken cancellationToken)
    {
        var observation = new DefinitionConfigurationContext(recipeId: null, scopeId: null, ready: true, [], locations);
        DefinitionValidationResult result = DefinitionValidationSession.Run(definition, answers, draft: false, cancellationToken,
            observation, budget);
        if (result.Diagnostics.Any(diagnostic => diagnostic.Code == "validation-limit"))
            throw new CompositionException(CompositionFailureCode.LimitExceeded);
        return result;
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
            return MappingValid(schema, value, requireMembers);
        if (schema.Type == DefinitionNodeType.Sequence)
            foreach (JsonElement item in value.EnumerateArray())
                if (!ValueValid(schema.Items!, item, requireMembers)) return false;
        return true;
    }

    private static bool MappingValid(DefinitionNode schema, JsonElement value, bool requireMembers)
    {
        if (schema.AdditionalProperties is null && value.EnumerateObject().Any(member => !schema.Properties.ContainsKey(member.Name)))
            return false;
        foreach ((string name, DefinitionNode child) in schema.Properties)
        {
            if (value.TryGetProperty(name, out JsonElement supplied))
            {
                if (!ValueValid(child, supplied, requireMembers)) return false;
            }
            else if (requireMembers && schema.RequiredSet.Contains(name)) return false;
        }
        return schema.AdditionalProperties is not { } map || AdditionalEntriesValid(schema, value, map, requireMembers);
    }

    private static bool AdditionalEntriesValid(DefinitionNode schema, JsonElement value, DefinitionNode map, bool requireMembers)
    {
        foreach (JsonProperty entry in value.EnumerateObject())
            if (!schema.Properties.ContainsKey(entry.Name) && !ValueValid(map, entry.Value, requireMembers)) return false;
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

    internal static bool? EvaluateCondition(JsonElement condition, IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlySet<string>? unresolved, JsonElement? item = null, IReadOnlySet<string>? itemUnknown = null,
        IReadOnlySet<DefinitionPath>? deferredLocations = null, DefinitionPath? itemLocation = null,
        IReadOnlySet<DefinitionPath>? unresolvedLocations = null, CompositionBudget? budget = null,
        IReadOnlySet<DefinitionPath>? invalidLocations = null, DefinitionPath? observationBase = null,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null)
    {
        using var evaluation = new DefinitionConditionEvaluation(values, unresolved, item, itemUnknown,
            deferredLocations, itemLocation, observations, observationBase,
            invalidLocations: invalidLocations, unresolvedLocations: unresolvedLocations, budget ?? new(CompositionLimits.Default)).Evaluate(condition);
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
        using var evaluation = new DefinitionConditionEvaluation(values, unresolved, item, itemUnknown,
            deferredLocations, itemLocation, observations, observationBase,
            invalidLocations: invalidLocations, unresolvedLocations: unresolvedLocations, budget ?? new(CompositionLimits.Default)).Evaluate(condition);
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
        return TryFollowReference(path, start, ref value);
    }

    private static bool TryFollowReference(DefinitionPath path, int start, ref JsonElement value)
    {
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
        => DefinitionValidationReferences.SchemaReferences(schema, scope, work);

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
        => DefinitionValidationReferences.SchemaReferencePaths(schema, work);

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

    internal static bool? EvaluateGuard(JsonElement guard, IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlySet<string> unknown, DefinitionPath? observationBase = null, IReadOnlySet<DefinitionPath>? invalidLocations = null,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null) =>
        DefinitionValidationGuards.EvaluateGuard(guard, values, unknown, observationBase, invalidLocations, observations, work);
}
