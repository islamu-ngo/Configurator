namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Dotenv;
using static Configurator.Core.Definitions.DefinitionImportCompiler;
using static Configurator.Core.Definitions.DefinitionImportProjection;

/// <summary>Compiles invertible output operations while rejecting overlapping assignments and ambiguous aliases.</summary>
internal sealed class DefinitionImportInstructionCompiler(DefinitionImportCompiler compilation,
    DefinitionArtifactFormat format, AnswerSnapshot? context)
{
    private sealed class InstructionResolution
    {
        internal Instruction? Value { get; set; }
    }

    internal sealed record GuardEvaluation(JsonElement Condition)
    {
        internal bool? Active { get; set; }
    }

    private enum ReferenceScope { Root, Item }
    private enum Placement { Root, ObjectMember, Positional }

    private readonly Dictionary<DefinitionPath, (DefinitionPath Parent, JsonElement? Condition)> _scalarAssignments = [];
    internal bool Ambiguous { get; private set; }

    private readonly InstructionResolution _root = new();
    internal Instruction? Root => _root.Value;

    internal IEnumerator<GuardEvaluation?> CompileRoot(JsonElement projection, DefinitionNode scope, AssignmentScope assigned) =>
        CompileSteps(_root, projection, scope, ReferenceScope.Root, assigned, DefinitionPath.Parse(""), Placement.Root);

    // A null step charges the inverse budget before traversal resumes; a guard step supplies its decision before the child is visited.
    private IEnumerator<GuardEvaluation?> CompileSteps(InstructionResolution resolution, JsonElement projection,
        DefinitionNode scope, ReferenceScope referenceScope, AssignmentScope assigned, DefinitionPath target, Placement placement)
    {
        resolution.Value = null;
        yield return null;
        bool guardResolved = placement == Placement.Root || placement == Placement.ObjectMember && compilation.Context is not null;
        if (!guardResolved && projection.TryGetProperty("when", out _)) yield break;
        string op = projection.GetProperty("op").GetString()!;
        using var steps = op switch
        {
            "copy" or "repeat" => BindReference(resolution, projection, scope, referenceScope, assigned, target, placement),
            "object" => CompileObject(resolution, projection, scope, referenceScope, assigned, target),
            "list" => CompileList(resolution, projection, scope, referenceScope, assigned, target),
            _ => null
        };
        if (steps is not null)
        {
            while (steps.MoveNext()) yield return steps.Current;
        }
        else if (IsFixedValue(projection, op, referenceScope))
        {
            resolution.Value = Container(projection, []);
        }
    }

    private bool IsFixedValue(JsonElement projection, string op, ReferenceScope referenceScope)
    {
        if (op == "index") return referenceScope == ReferenceScope.Item;
        if (op != "literal") return false;
        return format != DefinitionArtifactFormat.Dotenv || projection.GetProperty("value").ValueKind
            is not (JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null);
    }

    private IEnumerator<GuardEvaluation?> BindReference(InstructionResolution resolution, JsonElement projection,
        DefinitionNode scope, ReferenceScope referenceScope, AssignmentScope assigned, DefinitionPath target, Placement placement)
    {
        JsonElement reference = projection.GetProperty("reference");
        if (!MatchesScope(reference, referenceScope)) yield break;
        DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
        var schema = SourceNode(scope, path, out bool emitted, out _);
        if (schema is null) yield break;
        // Schema activation is evaluated after recovery so a file can supply its own mapped controllers.
        AssignmentScope position = assigned;
        foreach (string segment in path.Segments)
        {
            yield return null;
            if (position.Assigned)
            {
                Ambiguous = true;
                yield break;
            }
            position = position.Descend(segment);
        }
        bool scalarAlias = CanAlias(referenceScope, placement, projection, schema);
        DefinitionPath parent = DefinitionPath.FromSegments(target.Segments.Take(target.Segments.Count - 1));
        JsonElement? condition = projection.TryGetProperty("when", out JsonElement guard) ? guard : null;
        bool isAlias = position.HasAssignments;
        if (isAlias) yield return null;
        if (!TryAssign(position, scalarAlias, path: path, parent: parent, condition))
        {
            Ambiguous = true;
            yield break;
        }
        if (!SupportsEncoding(projection, target, schema)) yield break;
        var binding = new Instruction
        {
            Projection = projection,
            Path = path,
            Schema = schema,
            Children = Array.AsReadOnly<(string, Instruction)>([]),
            AlwaysEmitted = emitted,
            IsAlias = isAlias
        };
        using var steps = CompileBinding(resolution, binding, target);
        while (steps.MoveNext()) yield return steps.Current;
    }

    private static bool MatchesScope(JsonElement reference, ReferenceScope scope) =>
        reference.GetProperty("scope").ValueEquals(scope == ReferenceScope.Item ? "item" : "root");

    private static bool CanAlias(ReferenceScope referenceScope, Placement placement, JsonElement projection, DefinitionNode schema) =>
        referenceScope == ReferenceScope.Root && placement == Placement.ObjectMember &&
        projection.GetProperty("op").ValueEquals("copy") && !schema.IsNullable && schema.Variants.Count == 0 &&
        schema.Type is DefinitionNodeType.Text or DefinitionNodeType.Boolean or DefinitionNodeType.WholeNumber or DefinitionNodeType.Number;

    private bool TryAssign(AssignmentScope position, bool scalarAlias, DefinitionPath path, DefinitionPath parent, JsonElement? condition)
    {
        if (position.HasAssignments)
        {
            // A shared output parent fixes inherited guards; only identical scalar copies may agree as aliases.
            if (!scalarAlias || !position.IsLeafAssignment ||
                !_scalarAssignments.TryGetValue(path, out var previous) || previous.Parent != parent ||
                !SameCondition(previous: previous.Condition, current: condition)) return false;
        }
        else if (scalarAlias) _scalarAssignments.Add(path, (parent, condition));
        position.Assigned = true;
        return true;
    }

    private static bool SameCondition(JsonElement? previous, JsonElement? current) =>
        previous is { } prior ? current is { } guard && JsonElement.DeepEquals(element1: prior, element2: guard) : current is null;

    private bool SupportsEncoding(JsonElement projection, DefinitionPath target, DefinitionNode schema) =>
        format != DefinitionArtifactFormat.Dotenv ||
        projection.GetProperty("op").ValueEquals("copy") && target.Segments.Count == 1 &&
        (DotenvCompoundValue.IsEncoded(projection) ||
            !schema.IsNullable && schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence));

    private IEnumerator<GuardEvaluation?> CompileObject(InstructionResolution resolution, JsonElement projection,
        DefinitionNode scope, ReferenceScope referenceScope, AssignmentScope assigned, DefinitionPath target)
    {
        var children = new List<(string, Instruction)>();
        if (format == DefinitionArtifactFormat.Dotenv && target.Segments.Count != 0) yield break;
        var memberResolution = new InstructionResolution();
        foreach (JsonProperty member in projection.GetProperty("members").EnumerateObject())
        {
            if (member.Value.TryGetProperty("when", out JsonElement memberCondition))
            {
                if (!CanEvaluateMemberGuard(referenceScope)) yield break;
                var guard = new GuardEvaluation(memberCondition);
                yield return guard;
                if (guard.Active is not { } active) yield break;
                if (!active) continue;
            }
            using var memberSteps = CompileSteps(memberResolution, member.Value, scope, referenceScope, assigned,
                DefinitionPath.FromSegments(target.Segments.Append(member.Name)), Placement.ObjectMember);
            while (memberSteps.MoveNext()) yield return memberSteps.Current;
            if (memberResolution.Value is not { } child) yield break;
            children.Add((member.Name, child));
        }
        resolution.Value = Container(projection, children);
    }

    private bool CanEvaluateMemberGuard(ReferenceScope referenceScope) =>
        referenceScope != ReferenceScope.Item && context is not null;

    private IEnumerator<GuardEvaluation?> CompileList(InstructionResolution resolution, JsonElement projection,
        DefinitionNode scope, ReferenceScope referenceScope, AssignmentScope assigned, DefinitionPath target)
    {
        var children = new List<(string, Instruction)>();
        if (format == DefinitionArtifactFormat.Dotenv) yield break;
        var entryResolution = new InstructionResolution();
        int index = 0;
        foreach (JsonElement entry in projection.GetProperty("items").EnumerateArray())
        {
            string ordinal = (index++).ToString(CultureInfo.InvariantCulture);
            using var entrySteps = CompileSteps(entryResolution, entry, scope, referenceScope, assigned,
                DefinitionPath.FromSegments(target.Segments.Append(ordinal)), Placement.Positional);
            while (entrySteps.MoveNext()) yield return entrySteps.Current;
            // Omitted list elements shift every subsequent position.
            if (entryResolution.Value is not { AlwaysEmitted: true } child) yield break;
            children.Add((ordinal, child));
        }
        resolution.Value = Container(projection, children);
    }

    private IEnumerator<GuardEvaluation?> CompileBinding(InstructionResolution resolution, Instruction binding, DefinitionPath target)
    {
        if (binding.Projection.GetProperty("op").ValueEquals("copy"))
        {
            resolution.Value = binding;
            yield break;
        }
        DefinitionNode schema = binding.Schema!;
        if (schema.Type != DefinitionNodeType.Sequence || schema.IsNullable) yield break;
        var rowAssignments = new AssignmentScope();
        var rowResolution = new InstructionResolution();
        using (var rowSteps = CompileSteps(rowResolution, binding.Projection.GetProperty("item"), schema.Items!, ReferenceScope.Item,
            rowAssignments, DefinitionPath.FromSegments(target.Segments.Append("0")), Placement.Positional))
            while (rowSteps.MoveNext()) yield return rowSteps.Current;
        if (rowResolution.Value is not { AlwaysEmitted: true } row || !rowAssignments.HasAssignments ||
            !SupportsRow(row, schema.Items!)) yield break;
        resolution.Value = binding with { Children = Array.AsReadOnly<(string, Instruction)>([("", row)]) };
    }

    private static bool SupportsRow(Instruction row, DefinitionNode items) =>
        row.Path?.Segments.Count == 0 || items is { Type: DefinitionNodeType.Mapping, IsNullable: false };

    private static Instruction Container(JsonElement projection, List<(string, Instruction)> children) => new()
    {
        Projection = projection,
        Path = null,
        Schema = null,
        Children = children.AsReadOnly(),
        AlwaysEmitted = true,
        IsAlias = false
    };
}
