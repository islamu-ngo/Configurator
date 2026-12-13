using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Core.Definitions.Authoring;

/// <summary>Shares local reference scope, transformation evidence and expansion quotas across one schema import.</summary>
internal sealed class DefinitionSchemaImportContext(IReadOnlyDictionary<string, JsonElement> documents)
{
    internal List<DefinitionSchemaTransformation> Transformations { get; } = [];
    private int _expandedNodes;
    private int _expandedBytes;
    private static readonly string[] Common = ["$schema", "$id", "$defs", "$ref", "title", "description", "$comment", "default", "examples", "readOnly", "writeOnly", "deprecated", "format"];
    private static readonly string[] ReferenceAnnotations = ["title", "description", "format", "writeOnly", "readOnly", "deprecated"];

    internal void Report(string classification, string code, string document, string location)
    {
        if (location.Length > 4096 || Transformations.Count >= 16_384)
            throw new DefinitionSchemaImportException("schema-transformation-bound");
        var transformation = new DefinitionSchemaTransformation(Classification: classification, Code: code, Location: location,
            documents.Keys.TakeWhile(name => name != document).Count());
        if (!Transformations.Contains(transformation)) Transformations.Add(transformation);
    }

    internal static string At(string location, string token) => location + "/"
        + token.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);

    internal (JsonElement Schema, string Document, List<string> Keys, string Location) Resolve(
        JsonElement schema, string document, HashSet<string> stack, string location)
    {
        var keys = new List<string>();
        var annotations = new List<JsonElement>();
        while (schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("$ref", out JsonElement reference))
        {
            Validate(schema, [], document: document, location: location);
            Report(classification: "converted", code: "schema-reference-expanded", document: document, location: At(location: location, token: "$ref"));
            if (schema.TryGetProperty("$id", out _))
                throw new DefinitionSchemaImportException("schema-resource-scope-unsupported");
            if (schema.EnumerateObject().Any(property => ReferenceAnnotations.Contains(property.Name, StringComparer.Ordinal)))
                annotations.Add(schema);
            (document, location) = ReferenceTarget(reference, document);
            schema = ReferenceDocument(document: document, fragment: location);
            string key = document + "#" + location;
            if (!stack.Add(key) || stack.Count > 32) throw new DefinitionSchemaImportException("schema-reference-cycle");
            keys.Add(key);
            schema = FollowPointer(schema, location);
        }
        return (MergeAnnotations(schema, annotations), document, keys, location);
    }

    private (string Document, string Fragment) ReferenceTarget(JsonElement reference, string document)
    {
        string text = reference.ValueKind == JsonValueKind.String ? reference.GetString()! : throw new DefinitionSchemaImportException("schema-reference-invalid");
        string[] parts = text.Split('#');
        if (parts.Length > 2 || parts[0].Length > 0 && !DefinitionSchemaImporter.IsLocalName(parts[0]))
            throw new DefinitionSchemaImportException("schema-reference-unsupported");
        if (parts[0].Length > 0)
        {
            if (documents[document].TryGetProperty("$id", out _))
                throw new DefinitionSchemaImportException("schema-resource-scope-unsupported");
            string prefix = document.Contains('/', StringComparison.Ordinal)
                ? document[..(document.LastIndexOf('/') + 1)] : "";
            document = prefix + parts[0];
        }
        return (document, parts.Length == 2 ? parts[1] : "");
    }

    private JsonElement ReferenceDocument(string document, string fragment)
    {
        if (!documents.TryGetValue(document, out var schema)) throw new DefinitionSchemaImportException("schema-reference-missing");
        if (fragment.Contains('%', StringComparison.Ordinal) ||
            fragment.Length > 0 && !fragment.StartsWith("/$defs/", StringComparison.Ordinal))
            throw new DefinitionSchemaImportException("schema-reference-unsupported");
        return schema;
    }

    private static JsonElement FollowPointer(JsonElement schema, string fragment)
    {
        bool schemaLocation = true;
        foreach (string token in fragment.Split('/').Skip(1))
        {
            string name = Decode(token);
            if (schema.ValueKind != JsonValueKind.Object || !schema.TryGetProperty(name, out schema))
                throw new DefinitionSchemaImportException("schema-reference-missing");
            // Map member names are data; only schema locations introduce resource scopes.
            schemaLocation = !schemaLocation || name is not ("$defs" or "properties");
            if (schemaLocation && schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("$id", out _))
                throw new DefinitionSchemaImportException("schema-resource-scope-unsupported");
        }
        return schema;
    }

    private static string Decode(string token)
    {
        for (int index = 0; index < token.Length; index++)
            if (token[index] == '~' && (++index >= token.Length || token[index] is not ('0' or '1')))
                throw new DefinitionSchemaImportException("schema-reference-unsupported");
        return token.Replace(oldValue: "~1", newValue: "/", StringComparison.Ordinal).Replace(oldValue: "~0", newValue: "~", StringComparison.Ordinal);
    }

    private static JsonElement MergeAnnotations(JsonElement schema, List<JsonElement> annotations)
    {
        if (annotations.Count == 0) return schema;
        if (schema.ValueKind != JsonValueKind.Object) throw new DefinitionSchemaImportException("schema-object-required");
        JsonObject merged = JsonNode.Parse(schema.GetRawText())!.AsObject();
        foreach (JsonElement annotation in annotations.AsEnumerable().Reverse())
            foreach (string name in ReferenceAnnotations)
                if (annotation.TryGetProperty(name, out JsonElement value))
                {
                    if (name == "writeOnly" && merged["writeOnly"]?.GetValue<bool>() == true) continue;
                    merged[name] = JsonNode.Parse(value.GetRawText());
                }
        return JsonSerializer.SerializeToElement(merged);
    }

    internal void CheckExpansion(int depth)
    {
        if (depth > 24 || ++_expandedNodes > 8192) throw new DefinitionSchemaImportException("schema-expansion-bound");
        Charge(128);
    }

    internal void Charge(int bytes)
    {
        if (bytes > DefinitionSchemaImporter.MaximumBytes - _expandedBytes) throw new DefinitionSchemaImportException("schema-expansion-bound");
        _expandedBytes += bytes;
    }

    internal void Validate(JsonElement schema, IEnumerable<string> keywords, string document, string location)
    {
        if (schema.ValueKind != JsonValueKind.Object) throw new DefinitionSchemaImportException("schema-object-required");
        var allowed = new HashSet<string>(Common.Concat(keywords), StringComparer.Ordinal);
        bool unsupported = false;
        foreach (JsonProperty property in schema.EnumerateObject())
        {
            string classification = property.Name switch
            {
                "default" or "examples" or "$comment" => "discarded",
                "format" or "readOnly" or "deprecated" => "advisory",
                "$schema" => "converted",
                _ => allowed.Contains(property.Name) ? "retained" : "unsupported"
            };
            string code = allowed.Contains(property.Name) ? "schema-" + property.Name.TrimStart('$') + "-" + classification
                : "schema-keyword-unsupported";
            Report(classification: classification, code: code, document: document, location: At(location: location, token: property.Name));
            unsupported |= classification == "unsupported";
        }
        if (unsupported) throw new DefinitionSchemaImportException("schema-keyword-unsupported");
        ValidateAnnotations(schema);
    }

    private static void ValidateAnnotations(JsonElement schema)
    {
        if (schema.TryGetProperty("$schema", out JsonElement dialect)
            && dialect.GetString() != "https://json-schema.org/draft/2020-12/schema")
            throw new DefinitionSchemaImportException("schema-dialect-unsupported");
        foreach (string name in new[] { "writeOnly", "readOnly", "deprecated" })
            if (schema.TryGetProperty(name, out JsonElement annotation) && annotation.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new DefinitionSchemaImportException("schema-annotation-invalid");
    }
}
