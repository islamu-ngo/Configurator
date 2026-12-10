namespace Configurator.Core.Definitions;

using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;

/// <summary>Immutable recursive shape data. Constructing a shape does not admit a definition or validate answers.</summary>
public sealed record DefinitionNode
{
    private static readonly JsonElement EmptyKeywords =
        JsonSerializer.SerializeToElement(new JsonObject(), CoreJsonContext.Default.JsonObject);
    private readonly string _keywordIdentity;
    private string[]? _cachedRootReferences;
    private string[]? _cachedItemReferences;
    private DefinitionPath[]? _cachedRootReferencePaths;

    public DefinitionNode(DefinitionNodeType type, bool nullable = false,
        IEnumerable<KeyValuePair<string, DefinitionNode>>? properties = null,
        IEnumerable<string>? required = null, DefinitionNode? items = null,
        DefinitionNode? additionalProperties = null, IEnumerable<DefinitionNode>? variants = null,
        JsonElement? keywords = null)
    {
        if (!Enum.IsDefined(type)) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaType);
        Type = type;
        IsNullable = nullable;
        JsonElement metadata = keywords ?? EmptyKeywords;
        if (metadata.ValueKind != JsonValueKind.Object) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaKeywords);
        byte[] canonicalKeywords = DefinitionProfile.CanonicalizeJson(Encoding.UTF8.GetBytes(metadata.GetRawText()));
        using JsonDocument keywordDocument = JsonDocument.Parse(canonicalKeywords);
        Keywords = keywordDocument.RootElement.Clone();
        Secret = Keywords.TryGetProperty("x-configurator", out JsonElement extension)
            && extension.TryGetProperty("secret", out JsonElement secret)
            ? DefinitionSecretAdmission.Read(secret: secret, schema: Keywords) : null;
        Constraints = extension.ValueKind == JsonValueKind.Object ? DefinitionConstraintReader.Read(extension, type) : [];
        if (extension.ValueKind == JsonValueKind.Object)
        {
            StartsWith = Affix("startsWith");
            EndsWith = Affix("endsWith");
            if (extension.TryGetProperty("urlOptions", out JsonElement urlOptions))
            {
                if (type != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
                UrlOptions = DefinitionFormatValidator.UrlOptions.Read(urlOptions,
                    Keywords.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String
                        ? format.GetString() : null);
            }
        }
        string? Affix(string name)
        {
            if (!extension.TryGetProperty(name, out JsonElement literal)) return null;
            if (type != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            if (literal.ValueKind != JsonValueKind.String || literal.GetString() is not { } text
                || text.EnumerateRunes().Count() is < 1 or > MaximumAffixScalars)
                throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
            return text;
        }
        _keywordIdentity = Encoding.UTF8.GetString(canonicalKeywords);
        var propertySnapshot = new SortedDictionary<string, DefinitionNode>(StringComparer.Ordinal);
        foreach ((string name, DefinitionNode child) in properties ?? [])
        {
            if (propertySnapshot.Count == CompositionLimits.DefaultMappingEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaLimit);
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(child);
            DefinitionProfile.ValidateScalar(name);
            if (!propertySnapshot.TryAdd(name, child)) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaDuplicate);
        }
        var requiredSnapshot = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string name in required ?? [])
            if (!propertySnapshot.ContainsKey(name) || !requiredSnapshot.Add(name))
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaRequired);
        var variantSnapshot = new List<DefinitionNode>();
        foreach (DefinitionNode variant in variants ?? [])
        {
            ArgumentNullException.ThrowIfNull(variant);
            if (variantSnapshot.Count == CompositionLimits.DefaultSequenceEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaLimit);
            if (variant.Type != DefinitionNodeType.Mapping) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaVariant);
            variantSnapshot.Add(variant);
        }
        if (type == DefinitionNodeType.Sequence != (items is not null)
            || type != DefinitionNodeType.Mapping && (propertySnapshot.Count != 0 || requiredSnapshot.Count != 0
                || additionalProperties is not null || variantSnapshot.Count != 0))
            throw new DefinitionException(DefinitionDiagnosticCodes.SchemaShape);
        Properties = new ReadOnlyDictionary<string, DefinitionNode>(propertySnapshot);
        OrderedPropertyNames = DefinitionPropertyOrder.Resolve(Keywords, propertySnapshot);
        OptionMetadata = DefinitionChoice.From(Keywords);
        PresentationMetadata = new DefinitionFieldPresentationMetadata(Keywords);
        Required = Array.AsReadOnly(requiredSnapshot.ToArray());
        RequiredSet = requiredSnapshot.ToFrozenSet(StringComparer.Ordinal);
        bool hasOptionalDescendant = false;
        foreach ((string name, DefinitionNode child) in propertySnapshot)
        {
            bool isBasic = child.Keywords.TryGetProperty("x-configurator", out JsonElement childExtension)
                && childExtension.TryGetProperty("detail", out JsonElement detail)
                && detail.ValueKind == JsonValueKind.String
                && string.Equals(a: detail.GetString(), b: "basic", StringComparison.Ordinal);
            if ((!RequiredSet.Contains(name) && !isBasic) || child.HasOptionalDescendant)
            {
                hasOptionalDescendant = true;
                break;
            }
        }
        HasOptionalDescendant = hasOptionalDescendant;
        Items = items;
        AdditionalProperties = additionalProperties;
        Variants = variantSnapshot.AsReadOnly();
        if (variantSnapshot.Count > 0)
        {
            if (variantSnapshot.Count is < 2 or > 16 || propertySnapshot.Count != 0 || additionalProperties is not null)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaVariant);
            string[] candidates = variantSnapshot[0].Required.Where(name =>
            {
                var constants = new HashSet<string>(StringComparer.Ordinal);
                DefinitionNodeType? kind = null;
                foreach (DefinitionNode variant in variantSnapshot)
                {
                    if (variant.IsNullable || variant.AdditionalProperties is not null || variant.Variants.Count != 0 ||
                        !variant.Required.Contains(name, StringComparer.Ordinal) ||
                        !variant.Properties.TryGetValue(name, out DefinitionNode? property) ||
                        property.IsNullable || property.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence ||
                        !property.Keywords.TryGetProperty("const", out JsonElement value) ||
                        value.ValueKind == JsonValueKind.Null || kind.HasValue && property.Type != kind ||
                        !constants.Add(value.GetRawText())) return false;
                    kind = property.Type;
                }
                return true;
            }).ToArray();
            if (candidates.Length != 1) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaDiscriminator);
            Discriminator = candidates[0];
        }
        ExpandedNodes = 1;
        Depth = 1;
        ScalarCharacters = propertySnapshot.Keys.Sum(name => name.Length);
        foreach (DefinitionNode child in propertySnapshot.Values.Concat(variantSnapshot)
            .Concat(items is null ? [] : new[] { items })
            .Concat(additionalProperties is null ? [] : new[] { additionalProperties }))
        {
            ExpandedNodes += child.ExpandedNodes;
            ScalarCharacters += child.ScalarCharacters;
            Depth = Math.Max(val1: Depth, val2: child.Depth + 1);
            if (ExpandedNodes > CompositionLimits.DefaultNormalizedNodes
                || ScalarCharacters > CompositionLimits.DefaultAggregateScalarCharacters
                || Depth > CompositionLimits.DefaultNestingDepth)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaLimit);
        }
        if (ScalarCharacters > CompositionLimits.DefaultAggregateScalarCharacters)
            throw new DefinitionException(DefinitionDiagnosticCodes.SchemaLimit);
    }

    internal IReadOnlyList<DefinitionConstraint> Constraints { get; }
    internal const int MaximumAffixScalars = 64;
    internal string? StartsWith { get; }
    internal string? EndsWith { get; }
    internal DefinitionFormatValidator.UrlOptions? UrlOptions { get; }

    public DefinitionNodeType Type { get; }
    public string JsonType => Type switch
    {
        DefinitionNodeType.Text => "string",
        DefinitionNodeType.Boolean => "boolean",
        DefinitionNodeType.WholeNumber => "integer",
        DefinitionNodeType.Number => "number",
        DefinitionNodeType.Mapping => "object",
        DefinitionNodeType.Sequence => "array",
        _ => throw new InvalidOperationException()
    };
    public bool IsNullable { get; }
    /// <summary>Local public keywords only; child schemas belong to the typed recursive properties.</summary>
    public JsonElement Keywords { get; }
    public DefinitionSecretSpecification? Secret { get; }
    /// <summary>Ordinal-keyed property snapshot used for canonical identity; use <see cref="OrderedPropertyNames"/> for display order.</summary>
    public IReadOnlyDictionary<string, DefinitionNode> Properties { get; }
    /// <summary>Authored display order from <c>x-configurator.propertyOrder</c> and per-property <c>order</c>.</summary>
    public IReadOnlyList<string> OrderedPropertyNames { get; }
    /// <summary>Admitted enum members with explicit or humanized display metadata, in enum order.</summary>
    public IReadOnlyList<DefinitionChoice> OptionMetadata { get; }
    /// <summary>Admitted non-value display metadata such as placeholders, widgets and deprecation guidance.</summary>
    public DefinitionFieldPresentationMetadata PresentationMetadata { get; }
    /// <summary>Item-relative composite key paths declared by <c>x-configurator.uniqueBy</c>, or none.</summary>
    public IReadOnlyList<DefinitionPath> UniqueBy => DefinitionUniqueKey.Of(this);
    public IReadOnlyList<string> Required { get; }
    /// <summary>Ordinal set of declared required property names on this node, precomputed at admission.</summary>
    public IReadOnlySet<string> RequiredSet { get; }
    /// <summary>True when this mapping or any descendant mapping declares a non-basic optional property.</summary>
    public bool HasOptionalDescendant { get; }
    public DefinitionNode? Items { get; }
    public DefinitionNode? AdditionalProperties { get; }
    public IReadOnlyList<DefinitionNode> Variants { get; }
    public string? Discriminator { get; }
    internal int ExpandedNodes { get; }
    internal int ScalarCharacters { get; }
    internal int Depth { get; }

    internal string[]? GetCachedReferences(string scope) => scope switch
    {
        "root" => Volatile.Read(ref _cachedRootReferences),
        "item" => Volatile.Read(ref _cachedItemReferences),
        _ => null
    };

    internal void CacheReferences(string scope, string[] references)
    {
        if (scope == "root") Volatile.Write(ref _cachedRootReferences, references);
        else if (scope == "item") Volatile.Write(ref _cachedItemReferences, references);
    }

    internal DefinitionPath[]? GetCachedRootReferencePaths() => Volatile.Read(ref _cachedRootReferencePaths);

    internal void CacheRootReferencePaths(DefinitionPath[] paths) => Volatile.Write(ref _cachedRootReferencePaths, paths);

    public bool Equals(DefinitionNode? other) => other is not null
        && Type == other.Type && IsNullable == other.IsNullable
        && StringComparer.Ordinal.Equals(x: _keywordIdentity, y: other._keywordIdentity)
        && Properties.SequenceEqual(other.Properties) && Required.SequenceEqual(other.Required, StringComparer.Ordinal)
        && Equals(objA: Items, objB: other.Items) && Equals(objA: AdditionalProperties, objB: other.AdditionalProperties)
        && Variants.SequenceEqual(other.Variants);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Type);
        hash.Add(IsNullable);
        hash.Add(_keywordIdentity, StringComparer.Ordinal);
        foreach ((string name, DefinitionNode node) in Properties)
        {
            hash.Add(name, StringComparer.Ordinal);
            hash.Add(node);
        }
        foreach (string name in Required) hash.Add(name, StringComparer.Ordinal);
        hash.Add(Items);
        hash.Add(AdditionalProperties);
        foreach (DefinitionNode variant in Variants) hash.Add(variant);
        return hash.ToHashCode();
    }

    public override string ToString() => $"{nameof(DefinitionNode)}:{Type}";
}
