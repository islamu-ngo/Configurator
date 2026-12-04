namespace Configurator.Core.Definitions;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Bounded exact-key syntax primitives; schema admission remains the codec's responsibility.</summary>
public static class DefinitionProfile
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public const string Id = "bounded-v" + ConfiguratorVersion.Current;
    public const string AuthoringSchemaId = "urn:islamu:configurator:authoring:v" + ConfiguratorVersion.Current;
    public const string RuntimeSchemaVersion = ConfiguratorVersion.Current;

    /// <summary>Closed semantic capability registry. Required subsets are computed by admission.</summary>
    public static IReadOnlyList<string> Capabilities { get; } = Array.AsReadOnly(new[]
    {
        "deployment.scope", "environment.docker-run", "environment.compose",
        "predicate.compare", "predicate.contains", "predicate.item", "predicate.reference", "predicate.root",
        "presentation.next-actions", DefinitionTags.Capability, "projection.copy", "projection.dotenv-compound",
        "projection.index", "projection.list", "projection.literal", "projection.object",
        "projection.omit", "projection.repeat", "relationship.constraints", "relationship.presence", "schema.array", "schema.boolean", "schema.bounds", "schema.const",
        "schema.enum", "schema.integer", "schema.notBlank", "schema.nullable", "schema.number", "schema.object", "schema.secret",
        "schema.string", "schema.uniqueBy", "schema.map", "schema.variant", "schema.localRef",
        "schema.multipleOf", "schema.uniqueItems", "schema.literalAffixes", "schema.urlOptions",
        "schema.isoDate", "schema.isoDateTime", "schema.ianaTimezone",
        "values.initial", "values.suggested", "values.suggested-from", "values.expression", "projection.derive"
    });

    public static byte[] CanonicalizeJson(ReadOnlyMemory<byte> bytes) => CanonicalizeJson(bytes, out _);
    public static byte[] CanonicalizeYaml(ReadOnlyMemory<byte> bytes) => CanonicalizeYaml(bytes, out _);

    internal static byte[] CanonicalizeJson(ReadOnlyMemory<byte> bytes, out DefinitionSourceMap sourceMap) =>
        Canonicalize(bytes, yaml: false, out sourceMap);
    internal static byte[] CanonicalizeYaml(ReadOnlyMemory<byte> bytes, out DefinitionSourceMap sourceMap) =>
        Canonicalize(bytes, yaml: true, out sourceMap);

    /// <summary>Separates bounded metadata identity from exact target names; the generated prefix is reserved.</summary>
    public static string FieldId(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        ValidateScalar(name);
        if (name.Length is > 0 and <= 128 && char.IsAsciiLetter(name[0])
            && !name.StartsWith("f-", StringComparison.Ordinal)
            && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'))
            return name;
        string jsonPointer = DefinitionPath.FromSegments([name]).ToPointer();
        return "f-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("field:" + jsonPointer)));
    }

    internal static void ValidateScalar(string text)
    {
        if (text.Length > CompositionLimits.DefaultScalarCharacters)
            throw new DefinitionException("scalar-limit");
        try { _ = StrictUtf8.GetByteCount(text); }
        catch (EncoderFallbackException) { throw new DefinitionException("scalar-invalid"); }
    }

    private static byte[] Canonicalize(ReadOnlyMemory<byte> bytes, bool yaml, out DefinitionSourceMap sourceMap)
    {
        if (bytes.Length > CompositionLimits.DefaultAggregateSourceBytes)
            throw new DefinitionException("document-limit");
        try
        {
            CompositionMap tree = yaml
                ? CompositionYamlParser.Parse(bytes, CompositionLimits.Default, CancellationToken.None,
                    keyPolicy: CompositionKeyPolicy.Exact)
                : CompositionNormalizer.ParseJson(bytes, CompositionLimits.Default, CancellationToken.None,
                    keyPolicy: CompositionKeyPolicy.Exact);
            using JsonDocument document = JsonDocument.Parse(CompositionNormalizer.WriteJson(tree, CancellationToken.None));
            byte[] canonical = DefinitionJson.Canonicalize(document.RootElement, keyPolicy: CompositionKeyPolicy.Exact);
            sourceMap = DefinitionSourceMap.FromSyntax(tree);
            return canonical;
        }
        catch (DefinitionException) { throw; }
        catch (CompositionException exception)
        {
            throw DefinitionException.AtLocation(
                exception.Code == CompositionFailureCode.LimitExceeded ? "document-limit" : "document-invalid",
                exception.Location);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new DefinitionException("document-invalid");
        }
    }
}
