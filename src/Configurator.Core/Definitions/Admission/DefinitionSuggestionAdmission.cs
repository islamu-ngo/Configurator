namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;
using static Configurator.Core.Definitions.DefinitionAdmission;

/// <summary>Proves scalar links and their sensitivity floors without reading answers or evaluating suggestions.</summary>
internal sealed class DefinitionSuggestionAdmission(DefinitionNode root, SortedSet<string> capabilities)
{
    private readonly Dictionary<string, (DefinitionNode Node, FieldSensitivity Sensitivity)> _endpoints = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _edges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _paths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _uses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private readonly Queue<string> _ready = new();

    internal void Validate()
    {
        foreach (var link in CollectLinks())
        {
            try { Bind(link); }
            catch (DefinitionException exception) { throw exception.AtSchemaPath(link.SchemaPath); }
        }
        if (_edges.Count == 0) return;
        var budget = new CompositionBudget(CompositionLimits.Default);
        foreach (var (target, inputs) in _edges)
        {
            try
            {
                ExpandControls(target, inputs, budget);
                RegisterDependencies(target, inputs);
            }
            catch (DefinitionException exception) { throw exception.AtSchemaPath(_paths[target]); }
        }
        ResolveFloors();
    }

    private List<(DefinitionNode Node, string? Location, string SchemaPath)> CollectLinks()
    {
        var links = new List<(DefinitionNode Node, string? Location, string SchemaPath)>();
        var pending = new Stack<(DefinitionNode Node, string? Location, string SchemaPath, FieldSensitivity Inherited)>();
        pending.Push((root, "", "/configuration", FieldSensitivity.Public));
        while (pending.TryPop(out var current))
        {
            FieldSensitivity sensitivity = (FieldSensitivity)Math.Max(val1: (int)current.Inherited,
                val2: (int)FieldDefinition.SensitivityOf(current.Node));
            if (current.Location is not null)
                _endpoints.Add(current.Location, (current.Node, sensitivity));
            if (current.Node.PresentationMetadata.SuggestedSource is not null)
                links.Add((current.Node, current.Location, current.SchemaPath + "/x-configurator/suggestedFrom"));
            foreach ((string name, DefinitionNode child) in current.Node.Properties)
            {
                string escaped = name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);
                pending.Push((child, current.Location is null ? null : current.Location + "/" + escaped,
                    current.SchemaPath + "/properties/" + escaped, sensitivity));
            }
            if (current.Node.Items is { } items) pending.Push((items, null, current.SchemaPath + "/items", sensitivity));
            if (current.Node.AdditionalProperties is { } map)
                pending.Push((map, null, current.SchemaPath + "/additionalProperties", sensitivity));
            for (int index = 0; index < current.Node.Variants.Count; index++)
                pending.Push((current.Node.Variants[index], null,
                    current.SchemaPath + "/oneOf/" + index.ToString(CultureInfo.InvariantCulture), sensitivity));
        }
        return links;
    }

    private void Bind((DefinitionNode Node, string? Location, string SchemaPath) link)
    {
        DefinitionSuggestedSource suggestion = link.Node.PresentationMetadata.SuggestedSource!;
        if (link.Location is not { Length: > 0 } destination
            || link.Node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
            throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
        var inputs = new HashSet<string>(StringComparer.Ordinal);
        foreach (DefinitionPath path in suggestion.Expression?.References ?? [suggestion.Location])
        {
            string read = path.ToPointer();
            var source = ResolveInput(read: read, destination: destination);
            RejectGenerated(source);
            RejectGenerated(link.Node);
            if (suggestion.RetainedLocation is not null &&
                !DefinitionSuggestionCompatibility.Accepts(source: source, destination: link.Node))
                throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionIncompatible);
            inputs.Add(read);
        }
        RejectGenerated(link.Node);
        ValidateExpression(link.Node, suggestion, inputs);
        _edges.Add(destination, inputs);
        _paths.Add(key: destination, value: link.SchemaPath);
    }

    private DefinitionNode ResolveInput(string read, string destination)
    {
        if (read.Length == 0 || !_endpoints.TryGetValue(read, out var source)
            || source.Node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
            || read == destination || read.StartsWith(destination + "/", StringComparison.Ordinal)
            || destination.StartsWith(read + "/", StringComparison.Ordinal))
            throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
        return source.Node;
    }

    private static void RejectGenerated(DefinitionNode node)
    {
        if (node.Secret?.Generation is not null || node.Secret?.Acquisition == DefinitionSecretAcquisition.Local)
            throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionGenerated);
    }

    private void ValidateExpression(DefinitionNode node, DefinitionSuggestedSource suggestion, HashSet<string> inputs)
    {
        if (suggestion.Expression is { } expression)
        {
            if (node.Type != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionIncompatible);
            expression.Bind(root);
        }
        if (suggestion.When is not { } condition) return;
        ValidateCondition(condition, root, capabilities);
        foreach (DefinitionPath path in DefinitionValidator.ConditionReferencePaths(condition, "root"))
            inputs.Add(path.ToPointer());
    }

    private void ExpandControls(string target, HashSet<string> inputs, CompositionBudget budget)
    {
        var pendingReads = new Queue<string>(inputs.Append(target));
        var explored = new HashSet<string>(StringComparer.Ordinal);
        while (pendingReads.TryDequeue(out string? path))
        {
            if (!explored.Add(path)) continue;
            budget.ParserEvent();
            // A suggestion may not depend on dynamically addressed data whose complete
            // custody cannot be proved from the fixed schema coordinates.
            if (!_endpoints.TryGetValue(path, out var read))
                throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
            if (read.Node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
            EnqueueControls(path, inputs, pendingReads, budget);
            RejectGenerated(read.Node);
        }
    }

    private void EnqueueControls(string path, HashSet<string> inputs, Queue<string> pendingReads, CompositionBudget budget)
    {
        for (string ancestor = path; ancestor.Length != 0; ancestor = ancestor[..ancestor.LastIndexOf('/')])
        {
            budget.ParserEvent();
            foreach (JsonElement condition in DefinitionValidator.NodeConditions(_endpoints[ancestor].Node))
                foreach (DefinitionPath control in DefinitionValidator.ConditionReferencePaths(condition, "root"))
                {
                    budget.ParserEvent();
                    inputs.Add(control.ToPointer());
                    pendingReads.Enqueue(control.ToPointer());
                }
        }
    }

    private void RegisterDependencies(string target, HashSet<string> inputs)
    {
        int count = 0;
        foreach (string read in inputs.Where(_edges.ContainsKey))
        {
            if (!_uses.TryGetValue(read, out var consumers)) _uses.Add(read, consumers = []);
            consumers.Add(target);
            count++;
        }
        _counts.Add(target, count);
        if (count == 0) _ready.Enqueue(target);
    }

    private void ResolveFloors()
    {
        while (_ready.TryDequeue(out string? target))
        {
            SetFloor(target);
            _counts.Remove(target);
            if (_uses.TryGetValue(target, out var consumers))
                foreach (string consumer in consumers)
                    if (--_counts[consumer] == 0) _ready.Enqueue(consumer);
        }
        if (_counts.Count != 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionCycle).AtSchemaPath(_paths[_counts.Keys.First()]);
    }

    private void SetFloor(string target)
    {
        var destination = _endpoints[target];
        var floor = FieldSensitivity.Public;
        foreach (string path in _edges[target])
        {
            var input = _endpoints[path];
            floor = (FieldSensitivity)Math.Max(val1: (int)floor,
                val2: Math.Max(val1: (int)input.Sensitivity, val2: (int)DefinitionSensitivityPolicy.SensitivityOf(input.Node)));
        }
        if (floor > destination.Sensitivity &&
            destination.Node.Keywords.GetProperty("x-configurator").TryGetProperty("sensitivity", out _))
            throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionSensitivity).AtSchemaPath(_paths[target]);
        destination.Node.PresentationMetadata.SuggestedSource!.DependencyFloor = floor;
    }
}
