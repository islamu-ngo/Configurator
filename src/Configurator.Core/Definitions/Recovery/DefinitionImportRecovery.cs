namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;
using static Configurator.Core.Definitions.DefinitionImportProjection;

/// <summary>Recovers private assignments and their source ordinals from one compiled projection.</summary>
internal sealed class DefinitionImportRecovery(DefinitionArtifactFormat format, PreparationDefinition definition,
    CancellationToken cancellationToken)
{
    private readonly Dictionary<DefinitionPath, JsonElement> _assignments = [];
    private readonly Dictionary<DefinitionPath, DefinitionImportObservation> _observations = [];
    private readonly CompositionBudget _compoundBudget = new(CompositionLimits.Default);
    internal bool AliasValid { get; set; }

    internal Dictionary<string, JsonElement> BuildValues()
    {
        if (_assignments.Keys.All(path => path.Segments.Count == 1))
            return _assignments.ToDictionary(pair => pair.Key.Segments[0], pair => pair.Value, StringComparer.Ordinal);
        JsonElement recovered = Build(_assignments);
        if (recovered.ValueKind != JsonValueKind.Object) throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
        return recovered.EnumerateObject().ToDictionary(member => member.Name, member => member.Value, StringComparer.Ordinal);
    }

    internal DefinitionImportEvidence Complete(AnswerSnapshot snapshot) =>
        new(snapshot, _assignments.Keys.ToArray(), _observations);

    internal IEnumerator<RecoveryStep> RecoverSteps(Instruction root, IReadOnlyDictionary<DefinitionPath, JsonElement> context,
        JsonElement input)
    {
        foreach ((DefinitionPath path, JsonElement value) in context)
        {
            _assignments.Add(path, value);
            _observations.Add(path, new()
            {
                State = DefinitionImportObservationState.ContextDerivedValue,
                CompleteSubtree = true,
                CompleteContainer = true,
                Source = null
            });
            yield return new(RecoveryEffect.Finding,
                Finding: new(DefinitionImportFindingKind.ContextDerivedValue, "context-derived", null, SchemaLocation(definition, path)));
        }
        using (var steps = Walk(root, input, present: true, [], DefinitionPath.Parse(""), _assignments, null))
            while (steps.MoveNext()) yield return steps.Current;
    }

    private IEnumerator<RecoveryStep> Walk(Instruction instruction, JsonElement value, bool present, int[] source,
        DefinitionPath scope, Dictionary<DefinitionPath, JsonElement> target, int? row)
    {
        yield return new(RecoveryEffect.Charge);
        string op = instruction.Projection.GetProperty("op").GetString()!;
        DefinitionPath? concrete = instruction.Path is null ? null
            : DefinitionPath.FromSegments(scope.Segments.Concat(instruction.Path.Segments));
        var origin = new DefinitionImportSourceLocation(source);
        using var steps = op switch
        {
            "copy" => Copy(instruction, value, present, source, concrete!, origin, target),
            "repeat" => Repeat(instruction, value, present, source, concrete!, origin, target),
            "literal" or "index" => CheckFixed(instruction, value, present, row, origin),
            "object" => WalkObject(instruction, value, present, source, scope, target, row, origin),
            _ => WalkList(instruction, value, present, source, scope, target, row, origin),
        };
        while (steps.MoveNext()) yield return steps.Current;
    }

    private IEnumerator<RecoveryStep> Copy(Instruction instruction, JsonElement value, bool present, int[] source,
        DefinitionPath concrete, DefinitionImportSourceLocation origin, Dictionary<DefinitionPath, JsonElement> target)
    {
        if (present && format == DefinitionArtifactFormat.Dotenv && !TryDecode(instruction, ref value))
            yield return new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.InvalidSuppliedValue,
                "value-invalid", origin, SchemaLocation(definition, concrete)));
        if (instruction.IsAlias && _observations.TryGetValue(concrete, out DefinitionImportObservation? prior))
        {
            using var alias = CheckAlias(instruction, value, present, concrete, origin, target, prior);
            while (alias.MoveNext()) yield return alias.Current;
            yield break;
        }
        _observations[concrete] = new()
        {
            State = present ? DefinitionImportObservationState.ObservedValue : DefinitionImportObservationState.ObservedAbsence,
            CompleteSubtree = true,
            CompleteContainer = true,
            Source = origin
        };
        if (present)
        {
            target.Add(instruction.Path!, value);
            using var steps = Account(instruction.Schema!, value, concrete, source);
            while (steps.MoveNext()) yield return steps.Current;
        }
    }

    private bool TryDecode(Instruction instruction, ref JsonElement value)
    {
        if (DotenvCompoundValue.IsEncoded(instruction.Projection))
            value = DotenvCompoundValue.Decode(instruction.Projection, instruction.Schema!,
                value.GetString()!, _compoundBudget, cancellationToken);
        else if (DefinitionImport.TryDotenvValue(instruction.Schema!, value.GetString()!, out JsonElement converted))
            value = converted;
        else return false;
        return true;
    }

    private IEnumerator<RecoveryStep> CheckAlias(Instruction instruction, JsonElement value, bool present,
        DefinitionPath concrete, DefinitionImportSourceLocation origin, Dictionary<DefinitionPath, JsonElement> target,
        DefinitionImportObservation prior)
    {
        bool conflict = (prior.State == DefinitionImportObservationState.ObservedValue) != present;
        if (!conflict && present)
        {
            conflict = !target.TryGetValue(instruction.Path!, out JsonElement first) ||
                !JsonElement.DeepEquals(element1: first, element2: value);
            if (!conflict)
            {
                yield return new(RecoveryEffect.CheckAlias, Schema: instruction.Schema, Value: value);
                conflict = !AliasValid;
            }
        }
        if (conflict)
            yield return new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.StructuralOutputChange,
                "alias-conflict", origin, SchemaLocation(definition, concrete)));
    }

    private IEnumerator<RecoveryStep> Repeat(Instruction instruction, JsonElement value, bool present, int[] source,
        DefinitionPath concrete, DefinitionImportSourceLocation origin, Dictionary<DefinitionPath, JsonElement> target)
    {
        if (!present)
        {
            _observations[concrete] = new()
            {
                State = DefinitionImportObservationState.ObservedAbsence,
                CompleteSubtree = true,
                CompleteContainer = true,
                Source = origin
            };
            yield break;
        }
        if (value.ValueKind != JsonValueKind.Array) { yield return Structural(origin, concrete); yield break; }
        _observations[concrete] = new()
        {
            State = DefinitionImportObservationState.ObservedValue,
            CompleteSubtree = false,
            CompleteContainer = true,
            Source = origin
        };
        var rows = new JsonArray();
        int index = 0;
        foreach (JsonElement element in value.EnumerateArray())
        {
            var rowValues = new Dictionary<DefinitionPath, JsonElement>();
            DefinitionPath rowPath = DefinitionPath.FromSegments(concrete.Segments.Append(index.ToString(CultureInfo.InvariantCulture)));
            _observations[rowPath] = new()
            {
                State = DefinitionImportObservationState.ObservedValue,
                CompleteSubtree = false,
                CompleteContainer = false,
                Source = new DefinitionImportSourceLocation([.. source, index])
            };
            using (var steps = Walk(instruction.Children[0].Child, element, present: true, [.. source, index], rowPath, rowValues, index))
                while (steps.MoveNext()) yield return steps.Current;
            rows.Add(JsonNode.Parse(Build(rowValues).GetRawText()));
            index++;
        }
        target.Add(instruction.Path!, JsonSerializer.SerializeToElement(rows));
    }

    private IEnumerator<RecoveryStep> CheckFixed(Instruction instruction, JsonElement value, bool present, int? row,
        DefinitionImportSourceLocation origin)
    {
        if (instruction.Projection.GetProperty("op").ValueEquals("literal"))
        {
            JsonElement expected = instruction.Projection.GetProperty("value");
            if (format == DefinitionArtifactFormat.Dotenv && expected.ValueKind != JsonValueKind.String)
                expected = JsonSerializer.SerializeToElement(expected.GetRawText());
            if (!present || !JsonElement.DeepEquals(element1: value, element2: expected))
                yield return Structural(origin, null);
        }
        else if (!present || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt32(out int ordinal) || ordinal != row)
            yield return Structural(origin, null);
    }

    private IEnumerator<RecoveryStep> WalkObject(Instruction instruction, JsonElement value, bool present, int[] source,
        DefinitionPath scope, Dictionary<DefinitionPath, JsonElement> target, int? row, DefinitionImportSourceLocation origin)
    {
        if (!present || value.ValueKind != JsonValueKind.Object) { yield return Structural(origin, null); yield break; }
        var members = value.EnumerateObject().Select((member, index) => (member, index))
            .ToDictionary(entry => entry.member.Name, StringComparer.Ordinal);
        foreach ((string name, Instruction child) in instruction.Children)
        {
            bool exists = members.Remove(name, out var entry);
            using var steps = Walk(child, exists ? entry.member.Value : default, exists,
                exists ? [.. source, entry.index] : source, scope, target, row);
            while (steps.MoveNext()) yield return steps.Current;
        }
        foreach (var entry in members.Values)
            yield return new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.UnrecognizedInput,
                "input-unrecognized", new DefinitionImportSourceLocation([.. source, entry.index]), null));
    }

    private IEnumerator<RecoveryStep> WalkList(Instruction instruction, JsonElement value, bool present, int[] source,
        DefinitionPath scope, Dictionary<DefinitionPath, JsonElement> target, int? row, DefinitionImportSourceLocation origin)
    {
        if (!present || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != instruction.Children.Count)
        {
            yield return Structural(origin, null);
            yield break;
        }
        for (int index = 0; index < instruction.Children.Count; index++)
        {
            using var steps = Walk(instruction.Children[index].Child, value[index], present: true, [.. source, index], scope, target, row);
            while (steps.MoveNext()) yield return steps.Current;
        }
    }

    private RecoveryStep Structural(DefinitionImportSourceLocation origin, DefinitionPath? concrete) =>
        new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.StructuralOutputChange, "output-structure",
            origin, concrete is null ? null : SchemaLocation(definition, concrete)));

    private IEnumerator<RecoveryStep> Account(DefinitionNode schema, JsonElement value, DefinitionPath path, int[] source)
    {
        yield return new(RecoveryEffect.Charge);
        _observations[path] = new()
        {
            State = DefinitionImportObservationState.ObservedValue,
            CompleteSubtree = true,
            CompleteContainer = true,
            Source = new DefinitionImportSourceLocation(source)
        };
        if (schema.Variants.Count > 0)
        {
            if (DefinitionValidator.SelectVariant(schema, value) is not { } branch) yield break;
            schema = branch;
        }
        if (schema.Type == DefinitionNodeType.Mapping && value.ValueKind == JsonValueKind.Object)
        {
            using var mapping = AccountMapping(schema, value, path, source);
            while (mapping.MoveNext()) yield return mapping.Current;
        }
        else if (schema.Type == DefinitionNodeType.Sequence && value.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                using (var steps = Account(schema.Items!, item, DefinitionPath.FromSegments(path.Segments.Append(
                    index.ToString(CultureInfo.InvariantCulture))), [.. source, index]))
                    while (steps.MoveNext()) yield return steps.Current;
                index++;
            }
        }
    }

    private IEnumerator<RecoveryStep> AccountMapping(DefinitionNode schema, JsonElement value, DefinitionPath path, int[] source)
    {
        int index = 0;
        var mapEntries = new List<string>();
        foreach (JsonProperty member in value.EnumerateObject())
        {
            if (!schema.Properties.TryGetValue(member.Name, out DefinitionNode? child))
            {
                child = schema.AdditionalProperties;
                if (child is not null) mapEntries.Add(member.Name);
            }
            if (child is null)
                yield return new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.UnrecognizedInput,
                    "value-unrecognized", new DefinitionImportSourceLocation([.. source, index]), null));
            else
            {
                using var steps = Account(child, member.Value, DefinitionPath.FromSegments(path.Segments.Append(member.Name)), [.. source, index]);
                while (steps.MoveNext()) yield return steps.Current;
            }
            index++;
        }
        if (schema.AdditionalProperties is not null)
        {
            mapEntries.Sort(StringComparer.Ordinal);
            _observations[path] = _observations[path] with { MapEntries = mapEntries.AsReadOnly() };
        }
    }

    private static JsonElement Build(Dictionary<DefinitionPath, JsonElement> assignments)
    {
        if (assignments.TryGetValue(DefinitionPath.Parse(""), out JsonElement whole)) return whole;
        var root = new JsonObject();
        foreach ((DefinitionPath path, JsonElement value) in assignments)
        {
            JsonObject container = root;
            for (int index = 0; index < path.Segments.Count - 1; index++)
            {
                string name = path.Segments[index];
                if (container[name] is not JsonObject child) container[name] = child = new JsonObject();
                container = child;
            }
            container[path.Segments[^1]] = JsonNode.Parse(value.GetRawText());
        }
        return JsonSerializer.SerializeToElement(root);
    }
}
