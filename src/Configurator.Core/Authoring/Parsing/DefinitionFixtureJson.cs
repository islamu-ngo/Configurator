namespace Configurator.Core.Definitions.Authoring;

using System.Text;
using System.Text.Json;

internal static class DefinitionFixtureJson
{
    internal static byte[] ReadContent(JsonElement utf8, JsonElement base64, string path) =>
        utf8.ValueKind != JsonValueKind.Undefined
            ? Encoding.UTF8.GetBytes(RequireString(utf8, path + "/contentUtf8"))
            : DecodeBase64(base64, path + "/contentBase64");

    internal static void EnsureAllowedMembers(JsonElement element, HashSet<string> allowed, string? path = null)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name))
            {
                DefinitionException exception = new(DefinitionDiagnosticCodes.FixtureMember);
                throw path is null ? exception : exception.AtSchemaPath(path);
            }
        }
    }

    internal static string ReadRequiredString(JsonElement element, string name, string parentPath)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(parentPath + "/" + name);
        return value.GetString()!;
    }

    internal static string? ReadOptionalString(JsonElement element, string name, int maxLength, string path)
    {
        if (!element.TryGetProperty(name, out JsonElement value)) return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path);
        string text = value.GetString()!;
        if (text.Length == 0 || text.Length > maxLength)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path);
        return text;
    }

    internal static bool? ReadOptionalBool(JsonElement element, string name, string path)
    {
        if (!element.TryGetProperty(name, out JsonElement value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path)
        };
    }

    internal static string RequireString(JsonElement element, string path) =>
        element.ValueKind == JsonValueKind.String
            ? element.GetString()!
            : throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path);

    private static byte[] DecodeBase64(JsonElement element, string path)
    {
        string encoded = RequireString(element, path);
        try { return Convert.FromBase64String(encoded); }
        catch (FormatException) { throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path); }
    }
}
