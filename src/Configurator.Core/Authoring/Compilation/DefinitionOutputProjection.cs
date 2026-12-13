namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json.Nodes;

internal static class DefinitionOutputProjection
{
    /// <summary>Combines an output-level guard with any guard already on the projection.</summary>
    internal static void Guard(JsonObject projection, JsonNode when)
    {
        projection["when"] = projection["when"] is { } existing
            ? new JsonObject { ["op"] = "all", ["operands"] = new JsonArray(existing.DeepClone(), when.DeepClone()) }
            : when.DeepClone();
    }

    internal static JsonObject Binding(JsonNode? value)
    {
        if (value is JsonValue pointer && pointer.TryGetValue(out string? path))
            return Copy(new JsonObject { ["scope"] = "root", ["path"] = path });
        if (value is not JsonObject declaration) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);

        JsonObject members = declaration.DeepClone().AsObject();
        bool guarded = members.TryGetPropertyValue("when", out JsonNode? guard);
        members.Remove("when");
        JsonObject projection = Unguarded(members);
        if (guarded) Guard(projection, guard ?? throw new DefinitionException(DefinitionDiagnosticCodes.PredicateInvalid));
        return projection;
    }

    private static JsonObject Unguarded(JsonObject members) =>
        members switch
        {
            { Count: 1 } when members.ContainsKey("literal") =>
                new() { ["op"] = "literal", ["value"] = members["literal"]?.DeepClone() },
            { Count: 1 } when members["derive"] is JsonObject expression =>
                new() { ["op"] = "derive", ["expression"] = expression.DeepClone() },
            { Count: 1 } when members["from"] is JsonValue source && source.TryGetValue(out string? from) =>
                Copy(new JsonObject { ["scope"] = "root", ["path"] = from }),
            { Count: 2 or 3 } when members.ContainsKey("encoding") &&
                members["from"] is JsonValue encodedSource && encodedSource.TryGetValue(out string? encodedFrom) &&
                (members.Count == 2 || members.ContainsKey("separator")) =>
                EncodedCopy(members, encodedFrom),
            { Count: 1 } when members["reference"] is JsonObject reference => Copy(reference.DeepClone().AsObject()),
            { Count: 2 } when members.ContainsKey("scope") && members.ContainsKey("path") => Copy(members),
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping)
        };

    private static JsonObject EncodedCopy(JsonObject binding, string path)
    {
        JsonObject projection = Copy(new JsonObject { ["scope"] = "root", ["path"] = path });
        projection["encoding"] = binding["encoding"]?.DeepClone();
        if (binding.ContainsKey("separator")) projection["separator"] = binding["separator"]?.DeepClone();
        return projection;
    }

    internal static JsonNode Project(string format, SortedDictionary<string, JsonNode> bindings)
    {
        if (format == "markdown") throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
        var members = new JsonObject();
        var paths = new List<IReadOnlyList<string>>();
        JsonNode? rootProjection = null;
        foreach ((string target, JsonNode value) in bindings)
        {
            if (format == "dotenv")
            {
                if (!IsDotenvKey(target)) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
                members.Add(target, value.DeepClone());
                continue;
            }
            if (format is not ("json" or "yaml")) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
            IReadOnlyList<string> segments = DefinitionPath.Parse(target).Segments;
            AddDisjointPath(paths, segments);
            if (segments.Count == 0) { rootProjection = value.DeepClone(); continue; }
            JsonObject current = members;
            for (int index = 0; index < segments.Count - 1; index++)
            {
                if (!current.ContainsKey(segments[index]))
                    current[segments[index]] = new JsonObject { ["op"] = "object", ["members"] = new JsonObject() };
                current = current[segments[index]]!["members"]!.AsObject();
            }
            current.Add(segments[^1], value.DeepClone());
        }
        return rootProjection ?? new JsonObject { ["op"] = "object", ["members"] = members };
    }

    private static void AddDisjointPath(List<IReadOnlyList<string>> paths, IReadOnlyList<string> segments)
    {
        foreach (IReadOnlyList<string> previous in paths)
        {
            int sharedLength = Math.Min(val1: previous.Count, val2: segments.Count);
            if (previous.Take(sharedLength).SequenceEqual(segments.Take(sharedLength), StringComparer.Ordinal))
                throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringTargetOverlap);
        }
        paths.Add(segments);
    }

    internal static JsonObject Copy(JsonObject reference) => new() { ["op"] = "copy", ["reference"] = reference };

    private static bool IsDotenvKey(string key) => key.Length > 0 && (char.IsAsciiLetter(key[0]) || key[0] == '_')
        && key.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
}
