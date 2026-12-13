namespace Configurator.Presentation;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Admitted metadata for one form; contains no answers, origins or dynamic row positions.</summary>
internal sealed class DefinitionFormIndex
{
    internal sealed class Node
    {
        internal Node(DefinitionNode schema, Node? parent = null, string schemaPath = "")
        {
            Schema = schema;
            SchemaPath = schemaPath;
            JsonElement metadata = schema.Keywords;
            Parent = parent;
            Type = schema.JsonType;
            Title = metadata.TryGetProperty("title", out JsonElement title) ? title.GetString() : null;
            Help = metadata.TryGetProperty("description", out JsonElement help) ? help.GetString() : null;
            JsonElement extension = Property(metadata, "x-configurator");
            JsonElement guidance = Property(extension, "guidance");
            Instructions = Text(guidance, "instructions");
            JsonElement terms = Property(guidance, "searchTerms");
            SearchTerms = Array.AsReadOnly(terms.ValueKind == JsonValueKind.Undefined
                ? [] : terms.EnumerateArray().Select(term => term.GetString()!).ToArray());
            Properties = schema.Properties.ToDictionary(child => child.Key,
                child => new Node(child.Value, this, schemaPath + "/properties/" +
                    child.Key.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal)), StringComparer.Ordinal);
            Item = schema.Items is { } item ? new Node(item, this, schemaPath + "/items") : null;
            Additional = schema.AdditionalProperties is { } additional
                ? new Node(additional, this, schemaPath + "/additionalProperties") : null;
            Variants = Array.AsReadOnly(schema.Variants.Select((variant, index) =>
                new Node(variant, this, schemaPath + "/oneOf/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray());
            HasVariants = ContainsVariants();
            IsProtected = ContainsProtectedData();
            Disclosure = Text(extension, "detail") switch
            {
                "basic" => FieldDisclosure.Essential,
                "advanced" => FieldDisclosure.Advanced,
                _ => FieldDisclosure.Guided
            };
            HasEssentialDecision = ContainsEssentialDecision();
            JsonElement condition = Property(extension, "applicableWhen");
            ControllerNames = Array.AsReadOnly(condition.ValueKind == JsonValueKind.Undefined
                ? [] : References(condition).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
            ControllerPaths = Array.AsReadOnly(ConditionPaths(extension).ToArray());
        }

        internal DefinitionNode Schema { get; }
        internal string SchemaPath { get; }
        internal JsonElement Metadata => Schema.Keywords;
        internal Node? Parent { get; }
        internal string Type { get; }
        internal string? Title { get; }
        internal string? Help { get; }
        internal string? Instructions { get; }
        internal IReadOnlyList<string> SearchTerms { get; }
        internal Dictionary<string, Node> Properties { get; }
        internal Node? Item { get; }
        internal Node? Additional { get; }
        internal IReadOnlyList<Node> Variants { get; }
        internal bool HasVariants { get; }
        internal bool IsProtected { get; }
        internal bool HasEssentialDecision { get; }
        internal FieldDisclosure Disclosure { get; }
        internal IReadOnlyList<string> ControllerNames { get; }
        internal IReadOnlyList<DefinitionPath> ControllerPaths { get; }

        private static JsonElement Property(JsonElement owner, string name) =>
            owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out JsonElement value)
                ? value : default;

        private static string? Text(JsonElement owner, string name)
        {
            JsonElement value = Property(owner, name);
            return value.ValueKind == JsonValueKind.Undefined ? null : value.GetString();
        }

        private bool ContainsVariants() =>
            Variants.Count > 0 || Properties.Values.Any(child => child.HasVariants) ||
            Item?.HasVariants == true || Additional?.HasVariants == true;

        private bool ContainsProtectedData() =>
            DefinitionSensitivityPolicy.SensitivityOf(Schema) != FieldSensitivity.Public ||
            Properties.Values.Any(child => child.IsProtected) || Item?.IsProtected == true ||
            Additional?.IsProtected == true || Variants.Any(child => child.IsProtected);

        private bool ContainsEssentialDecision() =>
            Disclosure == FieldDisclosure.Essential ||
            Properties.Values.Any(child => child.HasEssentialDecision) || Item?.HasEssentialDecision == true;

        private static HashSet<DefinitionPath> ConditionPaths(JsonElement extension)
        {
            if (extension.ValueKind != JsonValueKind.Object) return [];
            var paths = new HashSet<DefinitionPath>();
            if (extension.TryGetProperty("applicableWhen", out JsonElement applicable))
                CollectReferencePaths(applicable, paths);
            if (extension.TryGetProperty("requiredWhen", out JsonElement required))
                CollectReferencePaths(required, paths);
            return paths;
        }

        private static void CollectReferencePaths(JsonElement condition, HashSet<DefinitionPath> paths)
        {
            if (condition.ValueKind != JsonValueKind.Object) return;
            if (condition.TryGetProperty("reference", out JsonElement reference))
                AddRootReference(reference, paths);
            else if (condition.TryGetProperty("operands", out JsonElement operands) && operands.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement operand in operands.EnumerateArray())
                    CollectReferencePaths(operand, paths);
            }
        }

        private static void AddRootReference(JsonElement reference, HashSet<DefinitionPath> paths)
        {
            if (reference.TryGetProperty("scope", out JsonElement scope) && scope.GetString() == "root" &&
                reference.TryGetProperty("path", out JsonElement rawPath) && rawPath.GetString() is { } text)
            {
                DefinitionPath parsed = DefinitionPath.Parse(text);
                if (parsed.Segments.Count > 0) paths.Add(parsed);
            }
        }

        private static IEnumerable<string> References(JsonElement condition)
        {
            if (condition.TryGetProperty("reference", out JsonElement reference))
            {
                DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
                if (reference.GetProperty("scope").GetString() == "root" && path.Segments.Count > 0)
                    yield return path.Segments[0];
            }
            else
                foreach (JsonElement operand in condition.GetProperty("operands").EnumerateArray())
                    foreach (string field in References(operand)) yield return field;
        }
    }

    internal DefinitionFormIndex(string viewIdentity, PreparationDefinition definition, IReadOnlyList<DefinitionFormSection> sections,
        IReadOnlyList<DefinitionFormExperience> experiences)
    {
        Root = new Node(definition.Configuration, schemaPath: "/configuration");
        Roots = definition.Fields.ToDictionary(field => field.Id, field => Root.Properties[field.Name]);
        _fieldIdsByText = definition.Fields.ToDictionary(field => field.Id.ToString(), field => field.Id, StringComparer.Ordinal);
        RootPaths = Roots.Keys.ToDictionary(id => id,
            id => (IReadOnlyList<string>)Array.AsReadOnly(new[] { id.ToString() }));
        FieldPositions = definition.Fields.Select((field, position) => (field.Id, position))
            .ToDictionary(item => item.Id, item => item.position);
        FieldNames = definition.Fields.ToDictionary(field => field.Id, field => field.Name);
        FieldIdsByName = definition.Fields.ToDictionary(field => field.Name, field => field.Id, StringComparer.Ordinal);
        RootIdentities = Roots.Keys.ToDictionary(id => id,
            id => "field-" + viewIdentity + "-" + Convert.ToHexString(Encoding.UTF8.GetBytes(id.ToString())));
        RootPathKeys = Roots.Keys.ToDictionary(id => id, id => DefinitionPath.FromSegments(RootPaths[id]));
        SectionsByField = sections.SelectMany(section => section.FieldIds.Select(field => (field, section)))
            .GroupBy(item => item.field)
            .ToDictionary(group => group.Key, group => group.First().section);
        var byPath = new Dictionary<DefinitionPath, DefinitionFormSection>();
        foreach (DefinitionFormSection section in sections)
            foreach (DefinitionPath path in section.Paths)
                byPath.TryAdd(path, section);
        SectionsByPath = byPath;
        SectionsById = sections.ToDictionary(section => section.Id, StringComparer.Ordinal);
        AuthoredSectionsById = definition.Presentation?.Sections.ToDictionary(section => section.Id, StringComparer.Ordinal)
            ?? new Dictionary<string, DefinitionSection>(StringComparer.Ordinal);
        _fallbackSection = sections.Count > 0 ? sections[0] : null;
        DependentsByController = new DefinitionControllerDependents(ResolveSection).Build(Root);
        ExperienceSections = experiences.ToDictionary(experience => experience.Id, experience =>
        {
            var order = experience.Sections.Select((id, position) => (id, position))
                .ToDictionary(item => item.id, item => item.position, StringComparer.Ordinal);
            return (IReadOnlyList<DefinitionFormSection>)Array.AsReadOnly(sections
                .OrderBy(section => order.GetValueOrDefault(section.Id, int.MaxValue)).ToArray());
        }, StringComparer.Ordinal);
        OutputReach = definition.OutputReach;
    }

    private readonly DefinitionFormSection? _fallbackSection;
    private readonly Dictionary<string, DefinitionFieldId> _fieldIdsByText;
    internal Dictionary<DefinitionFieldId, Node> Roots { get; }
    internal Node Root { get; }
    internal Dictionary<DefinitionFieldId, int> FieldPositions { get; }
    private Dictionary<DefinitionFieldId, string> FieldNames { get; }
    internal Dictionary<string, DefinitionFieldId> FieldIdsByName { get; }
    internal Dictionary<DefinitionFieldId, IReadOnlyList<string>> RootPaths { get; }
    internal Dictionary<DefinitionFieldId, string> RootIdentities { get; }
    private Dictionary<DefinitionFieldId, DefinitionPath> RootPathKeys { get; }
    internal Dictionary<string, DefinitionFormSection> SectionsById { get; }
    internal Dictionary<string, DefinitionSection> AuthoredSectionsById { get; }
    internal Dictionary<DefinitionFieldId, DefinitionFormSection> SectionsByField { get; }
    internal IReadOnlyDictionary<DefinitionPath, DefinitionFormSection> SectionsByPath { get; }
    internal IReadOnlyDictionary<DefinitionPath, (IReadOnlyList<DefinitionPath> Fields, int SectionCount)> DependentsByController { get; }
    internal Dictionary<string, IReadOnlyList<DefinitionFormSection>> ExperienceSections { get; }
    internal DefinitionOutputReachIndex OutputReach { get; }

    internal DefinitionFormSection? ResolveSection(DefinitionPath dataPath)
    {
        if (SectionsByPath.Count > 0)
        {
            for (int length = dataPath.Segments.Count; length >= 1; length--)
            {
                DefinitionPath probe;
                if (length == dataPath.Segments.Count)
                    probe = dataPath;
                else
                {
                    var prefix = new string[length];
                    for (int i = 0; i < length; i++) prefix[i] = dataPath.Segments[i];
                    probe = DefinitionPath.FromSegments(prefix);
                }
                if (SectionsByPath.TryGetValue(probe, out DefinitionFormSection? owner))
                    return owner;
            }
        }
        if (dataPath.Segments.Count > 0 &&
            FieldIdsByName.TryGetValue(dataPath.Segments[0], out DefinitionFieldId? fieldId) &&
            SectionsByField.TryGetValue(fieldId, out DefinitionFormSection? byField))
            return byField;
        return _fallbackSection;
    }

    private Dictionary<DefinitionFieldId, DefinitionPath>? _rootDataPaths;

    // Editor paths carry canonical IDs. Only literal schema paths may use FieldIdsByName.
    internal DefinitionFieldId? FindFieldId(string text) => _fieldIdsByText.GetValueOrDefault(text);

    internal int FieldPosition(string text) => FieldPositions[_fieldIdsByText[text]];

    internal string RootIdentity(string text) => RootIdentities[_fieldIdsByText[text]];

    internal bool TryGetFieldPosition(string text, out int position)
    {
        position = default;
        return _fieldIdsByText.TryGetValue(text, out DefinitionFieldId? id) && FieldPositions.TryGetValue(id, out position);
    }

    internal IReadOnlyList<string> RootPath(string text) =>
        _fieldIdsByText.TryGetValue(text, out DefinitionFieldId? id) ? RootPaths[id] : [text];

    internal DefinitionPath PathKey(IReadOnlyList<string> path) =>
        path.Count == 1 && FindFieldId(path[0]) is { } id
            ? RootPathKeys[id] : DefinitionPath.FromSegments(path);

    internal DefinitionPath DataPath(IReadOnlyList<string> path)
    {
        if (path.Count > 0 && FindFieldId(path[0]) is { } id)
        {
            if (path.Count == 1 && TryGetRootDataPath(id, out DefinitionPath? rootDataPath))
                return rootDataPath;
            string[] segments = new string[path.Count];
            segments[0] = FieldNames[id];
            for (int index = 1; index < path.Count; index++) segments[index] = path[index];
            return DefinitionPath.FromSegments(segments);
        }
        return DefinitionPath.FromSegments(path);
    }

    internal bool TryGetRootDataPath(DefinitionFieldId fieldId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out DefinitionPath? path)
    {
        Dictionary<DefinitionFieldId, DefinitionPath> cache =
            System.Threading.LazyInitializer.EnsureInitialized(ref _rootDataPaths, BuildRootDataPaths);
        return cache.TryGetValue(fieldId, out path);
    }

    private Dictionary<DefinitionFieldId, DefinitionPath> BuildRootDataPaths()
    {
        var map = new Dictionary<DefinitionFieldId, DefinitionPath>(FieldNames.Count);
        foreach ((DefinitionFieldId fieldId, string name) in FieldNames)
            map[fieldId] = DefinitionPath.FromSegments([name]);
        return map;
    }
}
