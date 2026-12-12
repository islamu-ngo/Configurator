namespace Configurator.Core.Definitions;

using System.Collections.Frozen;
using Configurator.Core.Composition;

/// <summary>Immutable public schema positions, separate from canonical definition identity.</summary>
public sealed class DefinitionSourceMap
{
    private static readonly FrozenSet<string> SchemaMembers = new[]
    {
        "$ref", "$defs", "type", "title", "description", "enum", "const", "properties", "required",
        "additionalProperties", "items", "minimum", "maximum", "minLength", "maxLength", "minItems", "maxItems",
        "minProperties", "maxProperties", "format", "default", "readOnly", "writeOnly", "deprecated", "examples",
        "x-configurator", "if", "then", "else", "dependentRequired", "oneOf", "exclusiveMinimum",
        "exclusiveMaximum", "multipleOf", "uniqueItems"
    }.ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> MetadataMembers = new[]
    {
        "sensitivity", "initialValue", "suggestedValue", "suggestedFrom", "notBlank", "startsWith", "endsWith", "urlOptions", "detail", "guidance", "secret",
        "choices", "units", "uniqueBy", "applicableWhen", "requiredWhen", "propertyOrder", "order", "placeholder", "defaultText",
        "deprecationMessage", "widget", "rows", "syntax", "booleanLabels", "itemTitlePointer", "displayRawKey", "constraints", "tags"
    }.ToFrozenSet(StringComparer.Ordinal);
    private readonly FrozenDictionary<string, DefinitionSourceSpan> _spans;

    internal DefinitionSourceMap(IEnumerable<KeyValuePair<string, DefinitionSourceSpan>> spans) =>
        _spans = spans.ToFrozenDictionary(StringComparer.Ordinal);

    public static DefinitionSourceMap Empty { get; } = new(
        Array.Empty<KeyValuePair<string, DefinitionSourceSpan>>());

    public IReadOnlyDictionary<string, DefinitionSourceSpan> Spans => _spans;

    public bool TryGetSpan(string schemaPath, out DefinitionSourceSpan span) =>
        _spans.TryGetValue(schemaPath, out span);

    /// <summary>Projects syntax positions, never data values or unrecognized member names.</summary>
    internal static DefinitionSourceMap FromSyntax(CompositionMap root) => new Builder().Build(root);

    private sealed class Builder
    {
        private readonly Dictionary<string, DefinitionSourceSpan> _positions = new(StringComparer.Ordinal);
        private int _characters;

        internal DefinitionSourceMap Build(CompositionMap root)
        {
            Add("", root);
            foreach (string name in new[]
            {
                "$schema", "schemaVersion", "profile", "identity", "familyId", "revision", "project",
                "applicationVersions", "entryPoints", "locales", "requiredCapabilities", "configuration",
                "outputs", "artifacts", "presentation", "localization", "annotations"
            })
            {
                if (!root.Entries.TryGetValue(name, out CompositionNode? node)) continue;
                string path = "/" + name;
                if (name == "configuration") Schema(path, node);
                else Add(path, node);
            }
            if (Map(root, "identity") is { } identityMap)
                FixedMembers("/identity", identityMap, ["familyId", "revision"]);
            if (Map(root, "project") is { } projectMap)
                FixedMembers("/project", projectMap, ["id", "name", "publisher", "description", "repository", "definitionLicense"]);
            if (Map(root, "presentation") is { } layout && Map(layout, "outputSelector") is { } selector)
                OutputSelector(selector);
            Artifacts(root);
            return new DefinitionSourceMap(_positions);
        }

        private static CompositionMap? Map(CompositionMap parent, string name) =>
            parent.Entries.TryGetValue(name, out CompositionNode? node) ? node as CompositionMap : null;

        private void OutputSelector(CompositionMap selector)
        {
            const string selectorPath = "/presentation/outputSelector";
            Add(selectorPath, selector);
            FixedMembers(selectorPath, selector, ["pointer", "options"]);
            foreach (var (optionPath, option) in IndexedMaps(selectorPath, selector, "options"))
            {
                FixedMembers(optionPath, option, ["value", "title", "description", "artifactIds", "nextActions"]);
                foreach (var (actionPath, action) in IndexedMaps(optionPath, option, "nextActions"))
                    FixedMembers(actionPath, action, ["targetOption", "title", "description", "priority", "proposedWhen"]);
            }
        }

        private IEnumerable<(string Path, CompositionMap Map)> IndexedMaps(string path, CompositionMap parent, string name)
        {
            if (!parent.Entries.TryGetValue(name, out CompositionNode? node) || node is not CompositionSequence items) yield break;
            for (int index = 0; index < items.Entries.Count; index++)
            {
                string itemPath = path + "/" + name + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                CompositionNode item = items.Entries[index];
                if (Add(itemPath, item) && item is CompositionMap map) yield return (itemPath, map);
            }
        }

        private void Artifacts(CompositionMap root)
        {
            if (root.Entries.TryGetValue("artifacts", out CompositionNode? artifacts) && artifacts is CompositionSequence sequence)
                for (int index = 0; index < sequence.Entries.Count; index++) Artifact(index, sequence.Entries[index]);
            // Source output names lower to deterministic artifact ordinals, not native paths.
            if (Map(root, "outputs") is { } outputMap)
            {
                int index = 0;
                foreach (CompositionNode output in outputMap.Entries.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value))
                    Artifact(index++, output);
            }
        }

        private bool Add(string path, CompositionNode node)
        {
            if (path.Length > CompositionLimits.DefaultScalarCharacters
                || _positions.Count >= CompositionLimits.DefaultNormalizedNodes
                || path.Length > CompositionLimits.DefaultAggregateScalarCharacters - _characters)
                return false;
            if (node.SourceSpan is { } span && _positions.TryAdd(path, span)) _characters += path.Length;
            return true;
        }

        private void FixedMembers(string path, CompositionMap node, IEnumerable<string> names)
        {
            foreach (string name in names)
                if (node.Entries.TryGetValue(name, out CompositionNode? child)) Add(path + "/" + name, child);
        }

        private void Artifact(int index, CompositionNode node)
        {
            string path = "/artifacts/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!Add(path, node) || node is not CompositionMap map) return;
            FixedMembers(path, map, ["id", "fileName", "format", "targetUpdateMode", "restartRequirement", "projection", "bindings"]);
        }

        private void Schema(string path, CompositionNode node)
        {
            if (!Add(path, node) || node is not CompositionMap map) return;
            foreach ((string name, CompositionNode child) in map.Entries)
            {
                if (!SchemaMembers.Contains(name)) continue;
                string memberPath = path + "/" + name;
                if (Add(memberPath, child)) SchemaMember(path: memberPath, name: name, child);
            }
        }

        private void SchemaMember(string path, string name, CompositionNode child)
        {
            switch (name)
            {
                case "properties" or "$defs" when child is CompositionMap children:
                    foreach ((string declaredName, CompositionNode schema) in children.Entries)
                        Schema(path + "/" + declaredName.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
                            .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal), schema);
                    break;
                case "items" or "additionalProperties" or "if" or "then" or "else":
                    Schema(path, child);
                    break;
                case "oneOf" when child is CompositionSequence variants:
                    for (int index = 0; index < variants.Entries.Count; index++)
                        Schema(path + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), variants.Entries[index]);
                    break;
                case "x-configurator" when child is CompositionMap metadata:
                    Metadata(path, metadata);
                    break;
            }
        }

        private void Metadata(string path, CompositionMap metadata)
        {
            FixedMembers(path, metadata, MetadataMembers);
            if (Map(metadata, "suggestedFrom") is { } suggestion)
                FixedMembers(path + "/suggestedFrom", suggestion, ["pointer", "expression", "when"]);
            if (Map(metadata, "urlOptions") is { } url)
                FixedMembers(path + "/urlOptions", url, ["allowedSchemes", "noTrailingSlash", "allowNoHost"]);
            if (Map(metadata, "secret") is not { } policy) return;
            FixedMembers(path + "/secret", policy, ["kind", "acquisition", "algorithm", "encoding", "constraints", "generation"]);
            foreach (string section in new[] { "constraints", "generation" })
                if (Map(policy, section) is { } members)
                    FixedMembers(path + "/secret/" + section, members, ["characterSet", "allowWhitespace", "maxUtf8Bytes",
                        "minLowercase", "minUppercase", "minDigits", "minSymbols", "allowedSymbols", "forbiddenCharacters",
                        "minBytes", "maxBytes", "keySize", "curve", "memoryKiB", "iterations", "parallelism", "saltBytes",
                        "derivedBytes", "cost", "length", "bytes", "input", "inputEncoding", "password"]);
        }
    }

    public override string ToString() => $"{nameof(DefinitionSourceMap)}:Count={_spans.Count}";
}
