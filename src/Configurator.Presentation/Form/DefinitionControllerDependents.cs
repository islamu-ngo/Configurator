namespace Configurator.Presentation;

using Configurator.Core.Definitions;
using Node = Configurator.Presentation.DefinitionFormIndex.Node;

internal sealed class DefinitionControllerDependents(Func<DefinitionPath, DefinitionFormSection?> resolveSection)
{
    private readonly Dictionary<DefinitionPath, (HashSet<DefinitionPath> Fields, HashSet<string> Sections)> _map = [];

    internal Dictionary<DefinitionPath, (IReadOnlyList<DefinitionPath> Fields, int SectionCount)> Build(Node root)
    {
        Visit(root, []);
        return _map.ToDictionary(pair => pair.Key, pair =>
            ((IReadOnlyList<DefinitionPath>)Array.AsReadOnly(pair.Value.Fields
                .OrderBy(path => path.ToPointer(), StringComparer.Ordinal).ToArray()), pair.Value.Sections.Count));
    }

    private void Visit(Node node, string[] segments)
    {
        if (segments.Length > 0 && node.ControllerPaths.Count > 0)
            AddTarget(node.ControllerPaths, DefinitionPath.FromSegments(segments));

        foreach ((string name, Node child) in node.Properties) Visit(child, [.. segments, name]);
        if (node.Item is { } item) Visit(item, segments);
        if (node.Additional is { } additional) Visit(additional, segments);
        foreach (Node variant in node.Variants) Visit(variant, segments);
    }

    private void AddTarget(IReadOnlyList<DefinitionPath> controllers, DefinitionPath target)
    {
        string? sectionId = resolveSection(target)?.Id;
        foreach (DefinitionPath controller in controllers)
        {
            if (!_map.TryGetValue(controller, out var bucket))
            {
                bucket = (new HashSet<DefinitionPath>(), new HashSet<string>(StringComparer.Ordinal));
                _map.Add(controller, bucket);
            }
            bucket.Fields.Add(target);
            if (sectionId is not null) bucket.Sections.Add(sectionId);
        }
    }
}
