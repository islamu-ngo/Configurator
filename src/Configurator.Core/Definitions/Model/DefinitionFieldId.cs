namespace Configurator.Core.Definitions;

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Ordinal field metadata identity, not an exact schema key or a schema path.</summary>
[JsonConverter(typeof(DefinitionFieldIdJsonConverter))]
public sealed record DefinitionFieldId
{
    private const int MaximumPlainLength = 128;
    private const string GeneratedPrefix = "f-";
    private const int Sha256HexLength = 64;

    private readonly string _value;

    private DefinitionFieldId(string value) => _value = value;

    /// <summary>Parses an already-derived identifier without normalizing or hashing it.</summary>
    public static DefinitionFieldId Parse(string? value) =>
        TryParse(value, out DefinitionFieldId? id) ? id : throw new FormatException("Invalid definition field identifier.");

    /// <summary>Accepts canonical identifiers only; syntax alone does not establish membership in a definition.</summary>
    public static bool TryParse(string? value, [NotNullWhen(true)] out DefinitionFieldId? id)
    {
        id = null;
        if (value is null || !(IsPlain(value) || IsGenerated(value)))
            return false;

        id = new(value);
        return true;
    }

    internal static DefinitionFieldId FromName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        DefinitionProfile.ValidateScalar(name);
        if (IsPlain(name))
            return new(name);

        string jsonPointer = DefinitionPath.FromSegments([name]).ToPointer();
        return new(GeneratedPrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("field:" + jsonPointer))));
    }

    public override string ToString() => _value;

    private static bool IsPlain(string value) =>
        value.Length is > 0 and <= MaximumPlainLength && char.IsAsciiLetter(value[0])
        && !value.StartsWith(GeneratedPrefix, StringComparison.Ordinal)
        && value.All(static character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');

    private static bool IsGenerated(string value)
    {
        if (value.Length != GeneratedPrefix.Length + Sha256HexLength
            || !value.StartsWith(GeneratedPrefix, StringComparison.Ordinal))
            return false;

        foreach (char character in value.AsSpan(GeneratedPrefix.Length))
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
                return false;

        return true;
    }
}

internal sealed class DefinitionFieldIdJsonConverter : JsonConverter<DefinitionFieldId>
{
    public override DefinitionFieldId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && DefinitionFieldId.TryParse(reader.GetString(), out var id)
            ? id
            : throw new JsonException("Invalid definition field identifier.");

    public override void Write(Utf8JsonWriter writer, DefinitionFieldId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
