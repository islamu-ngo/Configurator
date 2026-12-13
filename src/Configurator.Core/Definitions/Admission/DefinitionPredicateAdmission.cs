namespace Configurator.Core.Definitions;

using System.Text.Json;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal static class DefinitionPredicateAdmission
{
    internal static void Validate(JsonElement condition, string operation, DefinitionNode root, DefinitionNode? item,
        SortedSet<string> capabilities)
    {
        var kind = Classify(operation);
        Only(condition, Members(kind));
        DefinitionNode controller = Controller(condition.GetProperty("reference"), root: root, item: item, capabilities);
        if (kind == PredicateKind.Reference)
        {
            DefinitionNode other = Controller(condition.GetProperty("otherReference"), root: root, item: item, capabilities);
            if (controller.Type != other.Type
                || (operation is "ltRef" or "lteRef" ? !Numeric(controller) : !Scalar(controller)))
                throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
            capabilities.Add("predicate.reference");
            return;
        }
        if (kind == PredicateKind.Exists) return;

        DefinitionNode operand = Operand(controller, kind, capabilities);
        if (kind is PredicateKind.In or PredicateKind.ContainsAnyOrAll)
            ValidateSet(condition.GetProperty("values"), operand, kind);
        else RequireCompatible(condition.GetProperty("value"), operand, kind);
    }

    private enum PredicateKind { Exists, Equality, Comparison, Reference, In, Contains, ContainsAnyOrAll }

    private static PredicateKind Classify(string operation) => operation switch
    {
        "exists" => PredicateKind.Exists,
        "equals" or "notEquals" => PredicateKind.Equality,
        "gt" or "gte" or "lt" or "lte" => PredicateKind.Comparison,
        "equalsRef" or "notEqualsRef" or "ltRef" or "lteRef" => PredicateKind.Reference,
        "in" => PredicateKind.In,
        "contains" => PredicateKind.Contains,
        "containsAny" or "containsAll" => PredicateKind.ContainsAnyOrAll,
        _ => throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperation)
    };

    private static string[] Members(PredicateKind kind) => kind switch
    {
        PredicateKind.Exists => ["op", "reference"],
        PredicateKind.Reference => ["op", "reference", "otherReference"],
        PredicateKind.In or PredicateKind.ContainsAnyOrAll => ["op", "reference", "values"],
        _ => ["op", "reference", "value"]
    };

    private static DefinitionNode Operand(DefinitionNode controller, PredicateKind kind, SortedSet<string> capabilities)
    {
        if (kind == PredicateKind.Comparison)
        {
            if (!Numeric(controller)) throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
            capabilities.Add("predicate.compare");
        }
        if (kind is not (PredicateKind.Contains or PredicateKind.ContainsAnyOrAll)) return controller;
        if (controller.Items is not { } items || !Scalar(items)) throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
        capabilities.Add("predicate.contains");
        return items;
    }

    private static void ValidateSet(JsonElement literals, DefinitionNode operand, PredicateKind kind)
    {
        int count = literals.GetArrayLength();
        if (count < 1 || kind == PredicateKind.ContainsAnyOrAll && count > 256)
            throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperands);
        foreach (JsonElement literal in literals.EnumerateArray()) RequireCompatible(literal, operand, kind);
    }

    private static DefinitionNode Controller(JsonElement reference, DefinitionNode root, DefinitionNode? item,
        SortedSet<string> capabilities)
    {
        if (DefinitionPath.Parse(reference.GetProperty("path").GetString()!).Segments.Count == 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.ConditionContext);
        DefinitionNode target = Reference(reference, root: root, item: item);
        capabilities.Add(reference.GetProperty("scope").GetString() == "item" ? "predicate.item" : "predicate.root");
        return target;
    }

    private static void RequireCompatible(JsonElement expected, DefinitionNode operand, PredicateKind kind)
    {
        bool compatible = expected.ValueKind == JsonValueKind.Null
            ? kind != PredicateKind.Comparison && operand.IsNullable
            : MatchesType(expected, operand.Type, kind);
        if (!compatible) throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
    }

    private static bool MatchesType(JsonElement expected, DefinitionNodeType type, PredicateKind kind) => type switch
    {
        DefinitionNodeType.Text => expected.ValueKind == JsonValueKind.String,
        DefinitionNodeType.Boolean => expected.ValueKind is JsonValueKind.True or JsonValueKind.False,
        DefinitionNodeType.WholeNumber => MatchesNumber(expected, kind != PredicateKind.Comparison),
        DefinitionNodeType.Number => MatchesNumber(expected, integer: false),
        DefinitionNodeType.Mapping => expected.ValueKind == JsonValueKind.Object,
        DefinitionNodeType.Sequence => expected.ValueKind == JsonValueKind.Array,
        _ => false
    };

    private static bool MatchesNumber(JsonElement expected, bool integer) =>
        expected.ValueKind == JsonValueKind.Number && (integer ? expected.TryGetInt64(out _) : expected.TryGetDecimal(out _));

    private static bool Numeric(DefinitionNode node) => node.Type is DefinitionNodeType.WholeNumber or DefinitionNodeType.Number;
    private static bool Scalar(DefinitionNode node) => node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
}
