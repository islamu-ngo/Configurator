namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Dotenv;

public sealed class ArtifactDefinition
{
    private readonly Dictionary<JsonElement, DefinitionStringExpression> _expressions = [];
    internal ArtifactDefinition(JsonElement data, DefinitionNode configuration)
    {
        Data = data.Clone();
        Visit(Data.GetProperty("projection"));
        if (HasExpressions)
            SecretDependencies = new CustodyAnalysis(this).Bind(Data.GetProperty("projection"), configuration);
        void Visit(JsonElement node)
        {
            switch (node.GetProperty("op").GetString())
            {
                case "derive": _expressions.Add(node, DefinitionStringExpression.Read(node.GetProperty("expression"))); break;
                case "object": foreach (var member in node.GetProperty("members").EnumerateObject()) Visit(member.Value); break;
                case "list": foreach (var child in node.GetProperty("items").EnumerateArray()) Visit(child); break;
                case "repeat": Visit(node.GetProperty("item")); break;
            }
        }
    }
    internal bool HasExpressions => _expressions.Count != 0;
    internal IReadOnlyList<DefinitionPath> SecretDependencies { get; } = [];
    internal DefinitionStringExpression ExpressionAt(JsonElement node) => _expressions[node];

    // Analyze the read set without consulting answers. An enclosing guard affects the
    // existence of the output even if a nested expression is never entered.
    private sealed class CustodyAnalysis(ArtifactDefinition artifact)
    {
        private readonly Composition.CompositionBudget _budget = new(Composition.CompositionLimits.Default);
        private readonly Queue<DefinitionPath> _pending = new();

        internal System.Collections.ObjectModel.ReadOnlyCollection<DefinitionPath> Bind(JsonElement projection, DefinitionNode root)
        {
            var protectedReads = new HashSet<DefinitionPath>();
            var visited = new HashSet<DefinitionPath>();
            Gather(projection, []);
            while (_pending.TryDequeue(out var path))
            {
                _budget.ParserEvent();
                if (visited.Add(path) && ReadSensitivity(root, path) == FieldSensitivity.Secret) protectedReads.Add(path);
            }
            return Array.AsReadOnly(protectedReads.ToArray());
        }

        private FieldSensitivity ReadSensitivity(DefinitionNode root, DefinitionPath path)
        {
            FieldSensitivity floor = DefinitionSensitivityPolicy.SensitivityOf(root);
            DefinitionNode node = root;
            foreach (string key in path.Segments)
            {
                _budget.ParserEvent();
                if (!node.Properties.TryGetValue(key, out node!)) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionReference);
                floor = (FieldSensitivity)Math.Max(val1: (int)floor, val2: (int)DefinitionSensitivityPolicy.SensitivityOf(node));
                foreach (JsonElement condition in DefinitionValidator.NodeConditions(node)) Guard(condition);
            }
            if (node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionReference);
            return floor;
        }

        private void Guard(JsonElement guard)
        {
            foreach (var reference in DefinitionValidator.EnumerateConditionReferences(guard))
            {
                _budget.ParserEvent();
                if (!reference.GetProperty("scope").ValueEquals("root")) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionReference);
                _pending.Enqueue(DefinitionPath.Parse(reference.GetProperty("path").GetString()!));
            }
        }

        private void Gather(JsonElement node, IReadOnlyList<JsonElement> parents)
        {
            _budget.ParserEvent();
            if (node.TryGetProperty("when", out var guard)) parents = [.. parents, guard];
            switch (node.GetProperty("op").GetString())
            {
                case "derive":
                    GatherDerivation(node, parents);
                    break;
                case "repeat":
                    // The repeated collection controls cardinality; refuse derived descendants
                    // until item/collection provenance is representable, never treat it as public.
                    if (IncludesDerivation(node.GetProperty("item"))) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionReference);
                    break;
                case "object": foreach (var child in node.GetProperty("members").EnumerateObject()) Gather(child.Value, parents); break;
                case "list": foreach (var child in node.GetProperty("items").EnumerateArray()) Gather(child, parents); break;
            }
        }

        private void GatherDerivation(JsonElement node, IReadOnlyList<JsonElement> parents)
        {
            foreach (var condition in parents) Guard(condition);
            foreach (var path in artifact.ExpressionAt(node).References) _pending.Enqueue(path);
        }

        private static bool IncludesDerivation(JsonElement node) => node.GetProperty("op").GetString() switch
        {
            "derive" => true,
            "repeat" => IncludesDerivation(node.GetProperty("item")),
            "object" => node.GetProperty("members").EnumerateObject().Any(x => IncludesDerivation(x.Value)),
            "list" => node.GetProperty("items").EnumerateArray().Any(IncludesDerivation),
            _ => false
        };
    }

    internal JsonElement Data { get; }
    public string Id => Data.GetProperty("id").GetString()!;
    public DefinitionArtifactFormat Format => DefinitionArtifactVocabulary.ReadFormat(Data.GetProperty("format").GetString()!);
    public string FileName => Data.GetProperty("fileName").GetString()!;
    public string Title => Data.TryGetProperty("title", out var title) ? title.GetString()! : Id;
    public string? Description => Data.TryGetProperty("description", out var description) ? description.GetString() : null;
    public IReadOnlyList<string> ConsumerIds => Data.TryGetProperty("consumerIds", out var consumers)
        ? Array.AsReadOnly(consumers.EnumerateArray().Select(item => item.GetString()!).ToArray()) : Array.Empty<string>();
    public string? Surface => Data.TryGetProperty("surface", out var surface) ? surface.GetString() : null;
    public EnvironmentDestinationDialect? EnvironmentDialect => Format != DefinitionArtifactFormat.Dotenv ? null
        : Data.TryGetProperty("environmentDialect", out var dialect) && dialect.GetString() == "compose"
            ? EnvironmentDestinationDialect.Compose : EnvironmentDestinationDialect.DockerRun;
    public DefinitionTargetUpdateMode ApplySemantics => DefinitionArtifactVocabulary.ReadTargetUpdateMode(Data.GetProperty("targetUpdateMode").GetString()!);
    public DefinitionRestartRequirement Restart => DefinitionArtifactVocabulary.ReadRestartRequirement(Data.GetProperty("restartRequirement").GetString()!);
    public JsonElement Projection => Data.GetProperty("projection").Clone();
    public override string ToString() => $"{nameof(ArtifactDefinition)}:{Id}:{Format}";
}
