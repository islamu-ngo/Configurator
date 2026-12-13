namespace Configurator.Core.Definitions.Authoring;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;

/// <summary>
/// Lowers authoring <c>outputs</c> into runtime artifacts with bounded projection trees. Bindings accept string
/// pointer shorthands, <c>{ "literal": value }</c> constants and explicit references; <c>includeBindings</c>
/// reuses another output's bindings, <c>bindObject</c> binds every member of an object, and <c>when</c>
/// guards the whole artifact. Precedence is included, then object, then explicit bindings.
/// </summary>
internal sealed class DefinitionOutputLowering
{
    private const int MaximumBindings = 1024;
    private static readonly string[] OutputMembers =
    [
        "id", "format", "targetUpdateMode", "restartRequirement", "bindings", "projection", "title", "description",
        "consumerIds", "surface", "environmentDialect", "when", "includeBindings", "bindObject"
    ];

    private readonly JsonObject _outputs;
    private readonly JsonObject _configuration;
    private readonly IReadOnlyDictionary<string, HashSet<string>>? _projectTargets;
    private readonly Dictionary<string, SortedDictionary<string, JsonNode>> _resolved = new(StringComparer.Ordinal);
    private readonly HashSet<string> _resolving = new(StringComparer.Ordinal);

    private DefinitionOutputLowering(JsonObject outputs, JsonObject configuration, IReadOnlyDictionary<string, HashSet<string>>? projectTargets)
    {
        _outputs = outputs;
        _configuration = configuration;
        _projectTargets = projectTargets;
    }

    internal static JsonArray Lower(JsonObject outputs, JsonObject configuration, CompositionBudget? sharedBudget = null,
        IReadOnlyDictionary<string, HashSet<string>>? projectTargets = null)
    {
        if (outputs.Count is < 1 or > 64) throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactLimit);
        var lowering = new DefinitionOutputLowering(outputs: outputs, configuration: configuration, projectTargets);
        var artifacts = new JsonArray();
        var budget = sharedBudget ?? new CompositionBudget(CompositionLimits.Default);
        foreach ((string fileName, JsonNode? value) in outputs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            JsonObject artifact = lowering.Artifact(fileName, value as JsonObject ?? throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping));
            Charge(artifact, budget, 3);
            artifacts.Add(artifact);
        }
        return artifacts;
    }

    public static string OutputId(string fileName) => ValidIdentifier("out-" + fileName) ? "out-" + fileName : "o-" + Hash("output:" + fileName);

    private JsonObject Artifact(string fileName, JsonObject output)
    {
        if (output.Any(pair => !OutputMembers.Contains(pair.Key, StringComparer.Ordinal)))
            throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMember);
        string format = output["format"]!.GetValue<string>();
        JsonNode projection = Projection(output, fileName: fileName, format: format);
        if (output["when"] is { } when) DefinitionOutputProjection.Guard(projection.AsObject(), when);
        var artifact = new JsonObject
        {
            ["id"] = output.ContainsKey("id") ? output["id"]!.DeepClone() : JsonValue.Create(OutputId(fileName)),
            ["fileName"] = fileName,
            ["format"] = format,
            ["targetUpdateMode"] = output.ContainsKey("targetUpdateMode") ? output["targetUpdateMode"]!.DeepClone() : JsonValue.Create("unspecified"),
            ["restartRequirement"] = output.ContainsKey("restartRequirement") ? output["restartRequirement"]!.DeepClone() : JsonValue.Create("unspecified"),
            ["projection"] = projection
        };
        foreach (string name in new[] { "title", "description", "consumerIds", "surface", "environmentDialect" })
            if (output.ContainsKey(name)) artifact[name] = output[name]!.DeepClone();
        return artifact;
    }

    private JsonNode Projection(JsonObject output, string fileName, string format)
    {
        bool bound = output.ContainsKey("bindings") || output.ContainsKey("includeBindings") || output.ContainsKey("bindObject");
        if (output.ContainsKey("projection"))
        {
            if (bound) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
            return output["projection"]!.DeepClone();
        }
        if (bound) return DefinitionOutputProjection.Project(format, Bindings(fileName));
        if (format is not ("json" or "yaml")) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
        return DefinitionOutputProjection.Copy(new JsonObject { ["scope"] = "root", ["path"] = "" });
    }

    /// <summary>Resolves the effective target-to-projection map of one output, following includes without cycles.</summary>
    private SortedDictionary<string, JsonNode> Bindings(string fileName)
    {
        if (_resolved.TryGetValue(fileName, out SortedDictionary<string, JsonNode>? done)) return done;
        if (!_resolving.Add(fileName)) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringIncludeCycle);
        if (_outputs[fileName] is not JsonObject output) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
        string format = output["format"]!.GetValue<string>();
        var bindings = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
        if (output["includeBindings"] is { } includes) IncludeBindings(includes.AsArray(), format, bindings);
        if (output["bindObject"] is { } objects)
            foreach (JsonNode? entry in objects.AsArray())
                foreach ((string target, JsonNode node) in ObjectBindings(format, entry!)) bindings[target] = node;
        if (output["bindings"] is JsonObject explicitBindings) ExplicitBindings(fileName, explicitBindings, bindings);
        if (bindings.Count is < 1 or > MaximumBindings) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
        _resolving.Remove(fileName);
        _resolved[fileName] = bindings;
        return bindings;
    }

    private void IncludeBindings(JsonArray includes, string format, SortedDictionary<string, JsonNode> bindings)
    {
        foreach (JsonNode? include in includes)
        {
            string included = include!.GetValue<string>();
            if (!_outputs.ContainsKey(included) || !SameTargets(left: _outputs[included]!["format"]!.GetValue<string>(), right: format))
                throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
            foreach ((string target, JsonNode node) in Bindings(included)) bindings[target] = node.DeepClone();
        }
    }

    private void ExplicitBindings(string fileName, JsonObject declarations, SortedDictionary<string, JsonNode> bindings)
    {
        if (declarations.Count == 0) throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
        foreach ((string target, JsonNode? value) in declarations)
        {
            if (_projectTargets?.TryGetValue(fileName, out var fromFragment) == true &&
                fromFragment.Contains(target) && bindings.ContainsKey(target))
                throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringTargetOverlap);
            bindings[target] = DefinitionOutputProjection.Binding(value);
        }
    }

    /// <summary>Dotenv bindings target keys; JSON and YAML bindings share the JSON Pointer target space.</summary>
    private static bool SameTargets(string left, string right) => left == right || left is "json" or "yaml" && right is "json" or "yaml";

    /// <summary>Binds each member of a configuration object, named by its key, optionally filtered and nested.</summary>
    private List<KeyValuePair<string, JsonNode>> ObjectBindings(string format, JsonNode entry)
    {
        var (source, target, declaration) = ObjectBindingPaths(format, entry);
        string[] members = ObjectMembers(source);
        var only = Names(declaration["only"]);
        var except = Names(declaration["except"]);
        ValidateFilter(members, only);
        ValidateFilter(members, except);
        DefinitionPath sourceRoot = DefinitionPath.Parse(source);
        DefinitionPath targetRoot = DefinitionPath.Parse(target ?? "");
        var bindings = new List<KeyValuePair<string, JsonNode>>();
        foreach (string member in members)
        {
            if (only is not null && !only.Contains(member) || except?.Contains(member) == true) continue;
            string targetKey = format == "dotenv" ? member : DefinitionPath.FromSegments([.. targetRoot.Segments, member]).ToPointer();
            bindings.Add(new(targetKey, DefinitionOutputProjection.Copy(new JsonObject
            {
                ["scope"] = "root",
                ["path"] = DefinitionPath.FromSegments([.. sourceRoot.Segments, member]).ToPointer()
            })));
        }
        return bindings;
    }

    private static (string Source, string? Target, JsonObject Declaration) ObjectBindingPaths(string format, JsonNode entry)
    {
        JsonObject declaration = entry is JsonValue shorthand && shorthand.TryGetValue(out string? sourcePath)
            ? new JsonObject { ["source"] = sourcePath } : entry as JsonObject ?? throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
        if (declaration.Any(pair => pair.Key is not ("source" or "target" or "only" or "except")))
            throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMember);
        string source = declaration["source"]!.GetValue<string>();
        string? target = declaration["target"]?.GetValue<string>();
        if (format == "dotenv" && target is not null || format is not ("dotenv" or "json" or "yaml"))
            throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
        return (source, target, declaration);
    }

    private static void ValidateFilter(string[] members, HashSet<string>? filter)
    {
        if (filter?.Any(name => !members.Contains(name, StringComparer.Ordinal)) == true)
            throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
    }

    /// <summary>Lists the declared members of an object schema in the lowered configuration, following local refs.</summary>
    private string[] ObjectMembers(string pointer)
    {
        JsonObject? schema = _configuration;
        foreach (string segment in DefinitionPath.Parse(pointer).Segments)
            schema = Dereference(Dereference(schema)?["properties"]?[segment] as JsonObject);
        schema = Dereference(schema);
        if (schema?["properties"] is not JsonObject properties || properties.Count == 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringMapping);
        return properties.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
    }

    private JsonObject? Dereference(JsonObject? schema)
    {
        for (int hop = 0; hop < 32 && schema?["$ref"] is JsonValue reference && reference.TryGetValue(out string? target); hop++)
        {
            if (!target.StartsWith("#/$defs/", StringComparison.Ordinal)) return null;
            schema = _configuration["$defs"]?[DefinitionPath.Parse(target[1..]).Segments[^1]] as JsonObject;
        }
        return schema;
    }

    private static HashSet<string>? Names(JsonNode? names) => names is null ? null
        : names.AsArray().Select(name => name!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);

    internal static void Charge(JsonNode? node, CompositionBudget budget, int depth)
    {
        budget.Node(depth);
        if (node is JsonObject map)
            foreach ((string key, JsonNode? value) in map)
            {
                budget.Scalar(key);
                Charge(value, budget, checked(depth + 1));
            }
        else if (node is JsonArray array)
            foreach (JsonNode? child in array) Charge(child, budget, checked(depth + 1));
        else if (node is JsonValue value && value.TryGetValue<string>(out string? text)) budget.Scalar(text);
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static bool ValidIdentifier(string value) => value.Length is > 0 and <= 128 && char.IsAsciiLetter(value[0])
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');
}
