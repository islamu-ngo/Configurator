namespace Configurator.Core.Definitions;

using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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
            StartsWith = Affix(extension, "startsWith");
            EndsWith = Affix(extension, "endsWith");
            UrlOptions = ReadUrlOptions(extension);
        }
        _keywordIdentity = Encoding.UTF8.GetString(canonicalKeywords);

        var shape = new DefinitionNodeShape(type, properties, required, items: items,
            additionalProperties: additionalProperties, variants);
        Properties = new ReadOnlyDictionary<string, DefinitionNode>(shape.Properties);
        OrderedPropertyNames = DefinitionPropertyOrder.Resolve(Keywords, shape.Properties);
        OptionMetadata = DefinitionChoice.From(Keywords);
        PresentationMetadata = new DefinitionFieldPresentationMetadata(Keywords);
        Required = Array.AsReadOnly(shape.Required.ToArray());
        RequiredSet = shape.Required.ToFrozenSet(StringComparer.Ordinal);
        HasOptionalDescendant = shape.ContainsOptionalProperty(RequiredSet);
        Items = items;
        AdditionalProperties = additionalProperties;
        Variants = shape.Variants.AsReadOnly();
        Discriminator = shape.ResolveDiscriminator(additionalProperties);
        (ExpandedNodes, ScalarCharacters, Depth) = shape.Measure(items: items, additionalProperties: additionalProperties);
    }

    private DefinitionFormatValidator.UrlOptions? ReadUrlOptions(JsonElement extension)
    {
        if (!extension.TryGetProperty("urlOptions", out JsonElement urlOptions)) return null;
        if (Type != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
        return DefinitionFormatValidator.UrlOptions.Read(urlOptions,
            Keywords.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String
                ? format.GetString() : null);
    }

    private string? Affix(JsonElement extension, string name)
    {
        if (!extension.TryGetProperty(name, out JsonElement literal)) return null;
        if (Type != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
        if (literal.ValueKind != JsonValueKind.String || literal.GetString() is not { } text
            || text.EnumerateRunes().Count() is < 1 or > MaximumAffixScalars)
            throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
        return text;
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
