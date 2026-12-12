namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>One three-valued evaluation, including the scope and work budget shared by every operand.</summary>
internal sealed class DefinitionConditionEvaluation(
    IReadOnlyDictionary<string, JsonElement> values, IReadOnlySet<string>? unresolved,
    JsonElement? item, IReadOnlySet<string>? itemUnknown, IReadOnlySet<DefinitionPath>? deferredLocations,
    DefinitionPath? itemLocation, DefinitionImportEvidence? observations, DefinitionPath? observationBase,
    IReadOnlySet<DefinitionPath>? invalidLocations, IReadOnlySet<DefinitionPath>? unresolvedLocations,
    CompositionBudget budget)
{
    internal enum ConditionStep { Checkpoint, Unknown, False, True }

    private static ConditionStep ConditionResult(bool? value) => value switch
    {
        true => ConditionStep.True,
        false => ConditionStep.False,
        null => ConditionStep.Unknown
    };

    internal static bool? ConditionValue(ConditionStep step) => step switch
    {
        ConditionStep.True => true,
        ConditionStep.False => false,
        ConditionStep.Unknown => null,
        _ => throw new InvalidOperationException("condition-result-missing")
    };

    internal IEnumerator<ConditionStep> Evaluate(JsonElement node)
    {
        yield return Charge();
        string operation = node.GetProperty("op").GetString()!;
        if (operation is "all" or "any" or "not")
        {
            using var operands = EvaluateOperands(node, operation);
            while (operands.MoveNext()) yield return operands.Current;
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
            yield return ConditionResult(CompareReference(otherReference, operation, present.Value, value));
            yield break;
        }
        if (!present.Value)
        {
            yield return ConditionStep.False;
            yield break;
        }
        using var literal = EvaluateLiteral(node: node, value: value, operation);
        while (literal.MoveNext()) yield return literal.Current;
    }

    private IEnumerator<ConditionStep> EvaluateOperands(JsonElement node, string operation)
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
    }

    private bool? CompareReference(JsonElement otherReference, string operation, bool present, JsonElement value)
    {
        bool? otherPresent = Read(otherReference, operation, out JsonElement other);
        if (otherPresent is null) return null;
        return present && otherPresent.Value && (operation switch
        {
            "equalsRef" => JsonElement.DeepEquals(element1: value, element2: other),
            "notEqualsRef" => !JsonElement.DeepEquals(element1: value, element2: other),
            "ltRef" or "lteRef" => Compare(left: value, right: other, operation),
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperation)
        });
    }

    private IEnumerator<ConditionStep> EvaluateLiteral(JsonElement node, JsonElement value, string operation)
    {
        switch (operation)
        {
            case "in":
            case "contains":
                using (var membership = operation == "in"
                    ? Contains(sequence: node.GetProperty("values"), literal: value)
                    : Contains(sequence: value, literal: node.GetProperty("value")))
                    while (membership.MoveNext()) yield return membership.Current;
                break;
            case "containsAny":
            case "containsAll":
                using (var membership = CompareMembership(value: value, node: node, operation == "containsAll"))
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

    private bool? Read(JsonElement operand, string operation, out JsonElement resolved)
    {
        resolved = default;
        DefinitionPath path = DefinitionPath.Parse(operand.GetProperty("path").GetString()!);
        bool itemScoped = operand.GetProperty("scope").GetString() == "item";
        IReadOnlySet<string>? unknown = itemScoped ? itemUnknown : unresolved;
        if (IsUnknown(unknown, path)) return null;
        if (itemScoped && itemLocation is null)
            return DefinitionValidator.TryResolveReference(operand, values, item, out resolved);
        DefinitionPath? prefix = itemScoped ? itemLocation : observationBase;
        DefinitionPath concrete = prefix is null ? path : DefinitionPath.FromSegments(prefix.Segments.Concat(path.Segments));
        if (Unavailable(concrete, operation)) return null;
        return DefinitionValidator.TryResolveReference(operand, values, item, out resolved);
    }

    private static bool IsUnknown(IReadOnlySet<string>? unknown, DefinitionPath path) =>
        unknown is not null && (path.Segments.Count == 0 ? unknown.Count != 0 : unknown.Contains(path.Segments[0]));

    private bool Unavailable(DefinitionPath concrete, string operation) =>
        Overlaps(invalidLocations, concrete) || Overlaps(unresolvedLocations, concrete)
        || Overlaps(deferredLocations, concrete)
        || observations is not null && (observations.State(concrete) == DefinitionImportObservationState.Unobserved
            || operation != "exists" && !observations.Complete(concrete));

    private static bool Overlaps(IReadOnlySet<DefinitionPath>? paths, DefinitionPath path) =>
        paths?.Any(path.Overlaps) == true;

    private ConditionStep Charge()
    {
        budget.Node(1);
        return ConditionStep.Checkpoint;
    }

    private IEnumerator<ConditionStep> Contains(JsonElement sequence, JsonElement literal)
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

    private IEnumerator<ConditionStep> CompareMembership(JsonElement value, JsonElement node, bool all)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            yield return ConditionStep.False;
            yield break;
        }
        foreach (JsonElement literal in node.GetProperty("values").EnumerateArray())
        {
            yield return Charge();
            using var candidates = Contains(sequence: value, literal: literal);
            while (candidates.MoveNext() && candidates.Current == ConditionStep.Checkpoint)
                yield return ConditionStep.Checkpoint;
            if (ConditionValue(candidates.Current) == all) continue;
            yield return ConditionResult(!all);
            yield break;
        }
        yield return ConditionResult(all);
    }

    private static bool Compare(JsonElement left, JsonElement right, string operation) =>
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
