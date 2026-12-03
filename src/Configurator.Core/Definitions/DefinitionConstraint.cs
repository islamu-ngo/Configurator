namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;

internal sealed record DefinitionConstraint(string Id, JsonElement Assertion, JsonElement? When,
    DefinitionDiagnosticSeverity Severity, IReadOnlyList<DefinitionPath> Targets);

internal static class DefinitionConstraintReader
{
    internal const int MaximumPerDefinition = 256;
    private const int MaximumPerObject = 32;

    internal static IReadOnlyList<DefinitionConstraint> Read(JsonElement metadata, DefinitionNodeType type)
    {
        if (!metadata.TryGetProperty("constraints", out JsonElement declarations)) return [];
        if (type != DefinitionNodeType.Mapping || declarations.ValueKind != JsonValueKind.Array)
            throw new DefinitionException("constraint-context");
        if (declarations.GetArrayLength() > MaximumPerObject) throw new DefinitionException("constraint-limit");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<DefinitionConstraint>(declarations.GetArrayLength());
        foreach (JsonElement declaration in declarations.EnumerateArray())
        {
            DefinitionAdmission.Only(declaration, "id", "assert", "when", "targets", "severity", "title", "message");
            string id = DefinitionAdmission.Text(declaration.GetProperty("id"), 64);
            if (!char.IsAsciiLetter(id[0]) || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
                throw new DefinitionException("constraint-id");
            if (!ids.Add(id)) throw new DefinitionException("constraint-duplicate");
            JsonElement assertion = declaration.GetProperty("assert");
            JsonElement? when = declaration.TryGetProperty("when", out var guard) ? guard : null;
            if (assertion.ValueKind != JsonValueKind.Object || when is { ValueKind: not JsonValueKind.Object })
                throw new DefinitionException("constraint-invalid");
            if (declaration.TryGetProperty("title", out var title)) DefinitionAdmission.Text(title, 256);
            if (declaration.TryGetProperty("message", out var message)) DefinitionAdmission.Text(message, 2048);
            DefinitionDiagnosticSeverity severity = !declaration.TryGetProperty("severity", out var level)
                ? DefinitionDiagnosticSeverity.Error : level.GetString() switch
                {
                    "error" => DefinitionDiagnosticSeverity.Error,
                    "warning" => DefinitionDiagnosticSeverity.Warning,
                    _ => throw new DefinitionException("constraint-invalid")
                };
            IReadOnlyList<DefinitionPath> targets = [];
            if (declaration.TryGetProperty("targets", out var pointers))
            {
                if (pointers.ValueKind != JsonValueKind.Array || pointers.GetArrayLength() is < 1 or > 16)
                    throw new DefinitionException("constraint-targets");
                var paths = new List<DefinitionPath>();
                foreach (JsonElement pointer in pointers.EnumerateArray())
                {
                    DefinitionPath path = DefinitionPath.Parse(pointer.GetString()!);
                    if (path.Segments.Count == 0 || paths.Contains(path)) throw new DefinitionException("constraint-targets");
                    paths.Add(path);
                }
                targets = paths.AsReadOnly();
            }
            result.Add(new(id, assertion, when, severity, targets));
        }
        return result.AsReadOnly();
    }

    internal static JsonArray Merge(JsonNode? template, JsonNode? site)
    {
        if (template is not JsonArray inherited || site is not JsonArray local)
            throw new DefinitionException("constraint-invalid");
        if (inherited.Count + local.Count > MaximumPerObject) throw new DefinitionException("constraint-limit");
        return new JsonArray(inherited.Concat(local).Select(value => value?.DeepClone()).ToArray());
    }

    internal static void Charge(DefinitionConstraint constraint, CompositionBudget budget)
    {
        budget.Node(1);
        ChargePredicate(constraint.Assertion, 2);
        if (constraint.When is { } guard) ChargePredicate(guard, 2);

        void ChargePredicate(JsonElement predicate, int depth)
        {
            budget.Node(depth);
            if (predicate.ValueKind != JsonValueKind.Object) throw new DefinitionException("condition-operation");
            if (predicate.TryGetProperty("operands", out var operands))
                foreach (JsonElement operand in operands.EnumerateArray())
                    ChargePredicate(operand, depth + 1);
        }
    }
}
