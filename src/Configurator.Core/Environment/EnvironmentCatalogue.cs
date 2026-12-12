namespace Configurator.Core.Environment;

public sealed class EnvironmentCatalogue
{
    private readonly EnvironmentVariableDefinition[] _definitions;
    private readonly System.Collections.ObjectModel.ReadOnlyDictionary<string, EnvironmentVariableDefinition> _byKey;
    private readonly EnvironmentActivationGraph _graph;

    private EnvironmentCatalogue(
        IEnumerable<EnvironmentVariableDefinition> definitions,
        EnvironmentActivationGraph graph)
    {
        _definitions = definitions.OrderBy(item => item.Order)
            .ThenBy(item => item.Key, StringComparer.Ordinal).ToArray();
        _byKey = new System.Collections.ObjectModel.ReadOnlyDictionary<string, EnvironmentVariableDefinition>(
            _definitions.ToDictionary(item => item.Key, StringComparer.Ordinal));
        _graph = graph;
    }

    public IReadOnlyList<EnvironmentVariableDefinition> Definitions =>
        Array.AsReadOnly((EnvironmentVariableDefinition[])_definitions.Clone());
    public IReadOnlyList<string> Topologies => _graph.Topologies;
    public IReadOnlyList<string> Capabilities => _graph.Capabilities;
    public IReadOnlyList<string> Providers => _graph.Providers;

    public static EnvironmentCatalogueResult Create(
        IEnumerable<EnvironmentVariableDefinition> definitions,
        EnvironmentActivationGraph graph,
        IEnumerable<string>? secretBindingEnvironmentKeys = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(graph);
        EnvironmentVariableDefinition[] snapshot = definitions.ToArray();
        string[] secretKeys = (secretBindingEnvironmentKeys ?? [])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var diagnostics = new List<EnvironmentDiagnostic>();
        EnvironmentCatalogueValidation.ValidateDefinitions(snapshot, secretKeys, diagnostics);
        EnvironmentCatalogueValidation.ValidateGraph(graph, snapshot, diagnostics);
        if (diagnostics.Count != 0)
        {
            return new EnvironmentCatalogueResult(
                null,
                diagnostics.OrderBy(item => item.Path, StringComparer.Ordinal)
                    .ThenBy(item => item.Code, StringComparer.Ordinal));
        }

        return new EnvironmentCatalogueResult(new EnvironmentCatalogue(snapshot, graph), []);
    }

    public EnvironmentVariableDefinition? Lookup(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _byKey.GetValueOrDefault(key);
    }

    public IReadOnlyList<EnvironmentVariableDefinition> Relevant(EnvironmentActivationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var relevant = _definitions.Where(definition =>
            Evaluate(definition.Activation, context, new HashSet<string>(StringComparer.Ordinal))).ToArray();
        return Array.AsReadOnly(relevant);
    }

    private bool Evaluate(
        EnvironmentActivationExpression expression,
        EnvironmentActivationContext context,
        HashSet<string> featurePath) => expression.Kind switch
        {
            EnvironmentActivationKind.Topology => string.Equals(
                a: expression.Identifier, b: context.Topology, StringComparison.Ordinal),
            EnvironmentActivationKind.Capability => context.HasCapability(expression.Identifier!),
            EnvironmentActivationKind.Provider => context.HasProvider(expression.Identifier!),
            EnvironmentActivationKind.All => expression.Operands.All(item => Evaluate(
                item, context, new HashSet<string>(featurePath, StringComparer.Ordinal))),
            EnvironmentActivationKind.Any => expression.Operands.Any(item => Evaluate(
                item, context, new HashSet<string>(featurePath, StringComparer.Ordinal))),
            EnvironmentActivationKind.Not => !Evaluate(expression.Operands[0], context,
                new HashSet<string>(featurePath, StringComparer.Ordinal)),
            EnvironmentActivationKind.Feature when expression.Identifier is not null =>
                EvaluateFeature(expression.Identifier, context, featurePath),
            _ => false,
        };

    private bool EvaluateFeature(
        string identifier,
        EnvironmentActivationContext context,
        HashSet<string> featurePath)
    {
        var branchPath = new HashSet<string>(featurePath, StringComparer.Ordinal);
        return branchPath.Add(identifier)
            && _graph.TryFeature(identifier, out EnvironmentActivationExpression? feature)
            && Evaluate(feature!, context, branchPath);
    }
}
