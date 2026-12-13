namespace Configurator.Core.Definitions;

using System.Collections.Frozen;
using System.Text.Json;

/// <summary>Whether an applicable, supplied value has a declared route to output data.</summary>
public enum DefinitionOutputReach { Never, Conditional, Always }

/// <summary>Immutable, answer-free index of data routes in an admitted definition.</summary>
public sealed class DefinitionOutputReachIndex
{
    private readonly Node _root;

    internal DefinitionOutputReachIndex(IReadOnlyList<ArtifactDefinition> artifacts)
    {
        var root = new Builder();
        foreach (ArtifactDefinition artifact in artifacts)
            Collect(artifact.Data.GetProperty("projection"), artifact.Id, itemPath: [], outputKeys: [], conditional: false, root);
        _root = new Node(root);
    }

    /// <summary>Gets static reach at a literal data path, including any copied descendants.</summary>
    public DefinitionOutputReach GetReach(DefinitionPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Visit(_root, path, 0, artifacts: null, keys: null);
    }

    /// <summary>Gets declared output IDs and member keys for the same data routes as <see cref="GetReach"/>.</summary>
    public (DefinitionOutputReach Reach, IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys)
        GetBindings(DefinitionPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (GetReach(path) == DefinitionOutputReach.Never) return (DefinitionOutputReach.Never, [], []);
        var artifacts = new SortedSet<string>(StringComparer.Ordinal);
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        DefinitionOutputReach reach = Visit(_root, path, 0, artifacts: artifacts, keys: keys);
        return (reach, Array.AsReadOnly(artifacts.ToArray()), Array.AsReadOnly(keys.ToArray()));
    }

    private static DefinitionOutputReach Visit(Node node, DefinitionPath path, int offset,
        SortedSet<string>? artifacts, SortedSet<string>? keys)
    {
        if (offset == path.Segments.Count)
        {
            if (artifacts is not null) AddSubtree(node, artifacts, keys!);
            return node.SubtreeReach;
        }

        if (artifacts is not null) AddRoutes(node.Routes, artifacts, keys!);
        DefinitionOutputReach reach = node.DirectReach;
        if (artifacts is null && reach == DefinitionOutputReach.Always) return reach;
        if (node.Children.TryGetValue(path.Segments[offset], out Node? child))
            reach = Stronger(left: reach, right: Visit(child, path, offset + 1, artifacts: artifacts, keys: keys));
        if (node.AnyItem is { } item && path.TryGetArrayIndex(offset, out _))
            reach = Stronger(left: reach, right: Visit(item, path, offset + 1, artifacts: artifacts, keys: keys));
        return reach;
    }

    private static void AddSubtree(Node node, SortedSet<string> artifacts, SortedSet<string> keys)
    {
        AddRoutes(node.Routes, artifacts: artifacts, keys: keys);
        foreach (Node child in node.Children.Values) AddSubtree(child, artifacts: artifacts, keys: keys);
        if (node.AnyItem is { } item) AddSubtree(item, artifacts: artifacts, keys: keys);
    }

    private static void AddRoutes(Route[] routes, SortedSet<string> artifacts, SortedSet<string> keys)
    {
        foreach (Route route in routes)
        {
            artifacts.Add(route.Artifact);
            keys.UnionWith(route.Keys);
        }
    }

    private static void Collect(JsonElement projection, string artifact, string?[] itemPath,
        string[] outputKeys, bool conditional, Builder root)
    {
        conditional |= projection.TryGetProperty("when", out _);
        switch (projection.GetProperty("op").GetString())
        {
            case "copy":
                root.AddRoute(Resolve(projection.GetProperty("reference"), itemPath), artifact, outputKeys, conditional);
                break;
            case "derive":
                foreach (var path in DefinitionStringExpression.Read(projection.GetProperty("expression")).References)
                    root.AddRoute(path.Segments, artifact, outputKeys, conditional);
                break;
            case "object":
                foreach (JsonProperty member in projection.GetProperty("members").EnumerateObject())
                    Collect(member.Value, artifact, itemPath: itemPath, outputKeys: [.. outputKeys, member.Name], conditional, root);
                break;
            case "list":
                foreach (JsonElement entry in projection.GetProperty("items").EnumerateArray())
                    Collect(entry, artifact, itemPath: itemPath, outputKeys: outputKeys, conditional, root);
                break;
            case "repeat":
                // The source establishes item scope; it is not a copy of the complete array.
                string?[] source = Resolve(projection.GetProperty("reference"), itemPath);
                Collect(projection.GetProperty("item"), artifact, itemPath: [.. source, null], outputKeys: outputKeys, conditional, root);
                break;
            case "omit" or "literal" or "index":
                break;
        }
    }

    private static string?[] Resolve(JsonElement reference, string?[] itemPath)
    {
        DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
        return reference.GetProperty("scope").GetString() == "root" ? [.. path.Segments] : [.. itemPath, .. path.Segments];
    }

    private static DefinitionOutputReach Stronger(DefinitionOutputReach left, DefinitionOutputReach right) => left > right ? left : right;

    private sealed record Route(string Artifact, string[] Keys, DefinitionOutputReach Reach);

    private sealed class Builder
    {
        internal readonly Dictionary<string, Builder> Children = new(StringComparer.Ordinal);
        internal readonly List<Route> Routes = [];
        internal Builder? AnyItem;

        internal void AddRoute(IEnumerable<string?> segments, string artifact, string[] outputKeys, bool conditional)
        {
            Builder target = this;
            foreach (string? segment in segments)
            {
                if (segment is null) target = target.AnyItem ??= new Builder();
                else
                {
                    if (!target.Children.TryGetValue(segment, out Builder? child))
                        target.Children.Add(segment, child = new Builder());
                    target = child;
                }
            }
            target.Routes.Add(new(artifact, outputKeys, conditional ? DefinitionOutputReach.Conditional : DefinitionOutputReach.Always));
        }
    }

    private sealed class Node
    {
        internal Node(Builder builder)
        {
            Routes = builder.Routes.ToArray();
            Children = builder.Children.ToFrozenDictionary(pair => pair.Key, pair => new Node(pair.Value), StringComparer.Ordinal);
            AnyItem = builder.AnyItem is { } item ? new Node(item) : null;
            foreach (Route route in Routes) DirectReach = Stronger(left: DirectReach, right: route.Reach);
            SubtreeReach = Stronger(left: DirectReach, right: AnyItem?.SubtreeReach ?? DefinitionOutputReach.Never);
            foreach (Node child in Children.Values) SubtreeReach = Stronger(left: SubtreeReach, right: child.SubtreeReach);
        }

        internal Route[] Routes { get; }
        internal FrozenDictionary<string, Node> Children { get; }
        internal Node? AnyItem { get; }
        internal DefinitionOutputReach DirectReach { get; }
        internal DefinitionOutputReach SubtreeReach { get; }
    }
}
