namespace Configurator.Presentation;

using System.Text.Json.Nodes;

internal static class DefinitionFormRetiredPaths
{
    internal static HashSet<string[]> CreateSet() => new(SegmentPathComparer.Instance);

    /// <summary>
    /// Drafts and invalid markers are discarded where masked or where pruning removed their value; origins only where
    /// pruning removed their value, so public descendants keep the origin recorded on a container.
    /// </summary>
    internal static (HashSet<string[]> Drafts, HashSet<string[]> Origins) FindDiscarded(IEnumerable<string[]> paths,
        Func<IReadOnlyList<string>, bool> masked, JsonNode? original, JsonNode? retained, int skip)
    {
        HashSet<string[]> drafts = CreateSet();
        HashSet<string[]> origins = CreateSet();
        foreach (string[] path in paths)
        {
            bool vanished = Vanished(original: original, retained: retained, path, skip);
            if (vanished) origins.Add(path);
            if (vanished || masked(path)) drafts.Add(path);
        }
        return (drafts, origins);
    }

    /// <summary>Whether a location, or a container above it, held a value before pruning and holds none afterwards.</summary>
    internal static bool Vanished(JsonNode? original, JsonNode? retained, string[] path, int skip)
    {
        for (int length = skip + 1; length <= path.Length; length++)
            if (TryLocate(original, path, skip: skip, length: length) && !TryLocate(retained, path, skip: skip, length: length)) return true;
        return false;

        static bool TryLocate(JsonNode? node, string[] path, int skip, int length)
        {
            for (int index = skip; index < length; index++)
            {
                if (node is JsonObject mapping && mapping.TryGetPropertyValue(path[index], out JsonNode? child)) node = child;
                else if (node is JsonArray rows && int.TryParse(path[index], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int row) && row < rows.Count) node = rows[row];
                else return false;
            }
            return true;
        }
    }

    private sealed class SegmentPathComparer : IEqualityComparer<string[]>
    {
        public static readonly SegmentPathComparer Instance = new();

        public bool Equals(string[]? x, string[]? y) =>
            ReferenceEquals(objA: x, objB: y) || x is not null && y is not null && x.AsSpan().SequenceEqual(y, StringComparer.Ordinal);

        public int GetHashCode(string[] obj)
        {
            var hash = new HashCode();
            foreach (string segment in obj) hash.Add(segment, StringComparer.Ordinal);
            return hash.ToHashCode();
        }
    }
}
