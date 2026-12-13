namespace Configurator.Core.Definitions;

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;

internal sealed record DefinitionConstraint
{
    internal required string Id { get; init; }
    internal required JsonElement Assertion { get; init; }
    internal required JsonElement? When { get; init; }
    internal required DefinitionDiagnosticSeverity Severity { get; init; }
    internal required IReadOnlyList<DefinitionPath> Targets { get; init; }
}

internal static class DefinitionConstraintReader
{
    internal const int MaximumPerDefinition = 256;
    private const int MaximumPerObject = 32;

    internal static IReadOnlyList<DefinitionConstraint> Read(JsonElement metadata, DefinitionNodeType type)
    {
        if (!metadata.TryGetProperty("constraints", out JsonElement declarations)) return [];
        if (type != DefinitionNodeType.Mapping || declarations.ValueKind != JsonValueKind.Array)
            throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
        if (declarations.GetArrayLength() > MaximumPerObject) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintLimit);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<DefinitionConstraint>(declarations.GetArrayLength());
        foreach (JsonElement declaration in declarations.EnumerateArray())
            result.Add(ReadDeclaration(declaration, ids));
        return result.AsReadOnly();
    }

    private static DefinitionConstraint ReadDeclaration(JsonElement declaration, HashSet<string> ids)
    {
        DefinitionAdmission.Only(declaration, "id", "assert", "when", "targets", "severity", "title", "message");
        string id = DefinitionAdmission.Text(declaration.GetProperty("id"), 64);
        if (!char.IsAsciiLetter(id[0]) || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintId);
        if (!ids.Add(id)) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintDuplicate);
        JsonElement assertion = declaration.GetProperty("assert");
        JsonElement? when = declaration.TryGetProperty("when", out var guard) ? guard : null;
        if (assertion.ValueKind != JsonValueKind.Object || when is { ValueKind: not JsonValueKind.Object })
            throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
        if (declaration.TryGetProperty("title", out var title)) DefinitionAdmission.Text(title, 256);
        if (declaration.TryGetProperty("message", out var message)) DefinitionAdmission.Text(message, 2048);
        return new()
        {
            Id = id,
            Assertion = assertion,
            When = when,
            Severity = ReadSeverity(declaration),
            Targets = ReadTargets(declaration)
        };
    }

    private static DefinitionDiagnosticSeverity ReadSeverity(JsonElement declaration) =>
        !declaration.TryGetProperty("severity", out var level)
            ? DefinitionDiagnosticSeverity.Error : level.GetString() switch
            {
                "error" => DefinitionDiagnosticSeverity.Error,
                "warning" => DefinitionDiagnosticSeverity.Warning,
                _ => throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid)
            };

    private static ReadOnlyCollection<DefinitionPath> ReadTargets(JsonElement declaration)
    {
        if (!declaration.TryGetProperty("targets", out var pointers)) return [];
        if (pointers.ValueKind != JsonValueKind.Array || pointers.GetArrayLength() is < 1 or > 16)
            throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintTargets);
        var paths = new List<DefinitionPath>();
        foreach (JsonElement pointer in pointers.EnumerateArray())
        {
            DefinitionPath path = DefinitionPath.Parse(pointer.GetString()!);
            if (path.Segments.Count == 0 || paths.Contains(path)) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintTargets);
            paths.Add(path);
        }
        return paths.AsReadOnly();
    }

    internal static JsonArray Merge(JsonNode? template, JsonNode? site)
    {
        if (template is not JsonArray inherited || site is not JsonArray local)
            throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
        if (inherited.Count + local.Count > MaximumPerObject) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintLimit);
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
            if (predicate.ValueKind != JsonValueKind.Object) throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperation);
            if (predicate.TryGetProperty("operands", out var operands))
                foreach (JsonElement operand in operands.EnumerateArray())
                    ChargePredicate(operand, depth + 1);
        }
    }
}
