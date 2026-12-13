using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Configurator.Core.Definitions.Authoring.DefinitionSchemaImportContext;

namespace Configurator.Core.Definitions.Authoring;

/// <summary>Translates schema fields, carrying resolved source locations and write-only ancestry through every child.</summary>
internal sealed class DefinitionSchemaFieldImporter(DefinitionSchemaImportContext context)
{
    private readonly HashSet<string> _stack = new(StringComparer.Ordinal);

    private readonly record struct FieldScope(string Document, int Depth, string Location, bool Secret)
    {
        internal FieldScope Child(string keyword, string? member = null)
        {
            string path = At(location: Location, token: keyword);
            if (member is not null) path = At(location: path, token: member);
            return new(Document, Depth + 1, path, Secret);
        }
    }

    internal JsonObject Import(JsonElement schema) => Field(schema, new("", 0, "", Secret: false));

    private JsonObject Field(JsonElement schema, FieldScope source)
    {
        var resolved = context.Resolve(schema, source.Document, _stack, source.Location);
        schema = resolved.Schema;
        string document = resolved.Document;
        string location = resolved.Location;
        try
        {
            context.CheckExpansion(source.Depth);
            if (schema.TryGetProperty("$id", out _)) throw new DefinitionSchemaImportException("schema-resource-scope-unsupported");
            string[] keywords = ["type", "properties", "required", "additionalProperties", "items", "minItems", "maxItems",
                "uniqueItems", "enum", "const", "minLength", "maxLength", "minimum", "maximum", "exclusiveMinimum",
                "exclusiveMaximum", "multipleOf", "minProperties", "maxProperties", "oneOf", "dependentRequired", "if", "then", "else"];
            context.Validate(schema, keywords, document: document, location: location);
            bool secret = source.Secret || schema.TryGetProperty("writeOnly", out JsonElement writeOnly) && writeOnly.ValueKind == JsonValueKind.True;
            var result = new JsonObject
            {
                ["x-configurator"] = new JsonObject { ["sensitivity"] = secret ? "secret" : "sensitive" }
            };
            CopyKeywords(schema, result);
            var scope = new FieldScope(document, source.Depth, location, secret);
            Classify(schema, result, scope);
            CopyChildren(schema, result, scope);
            return result;
        }
        catch (DefinitionSchemaImportException exception)
        {
            if (!context.Transformations.Any(item => item.Classification == "unsupported"))
                context.Report(classification: "unsupported", code: exception.Code, document: document, location: location);
            throw;
        }
        finally
        {
            foreach (string key in resolved.Keys) _stack.Remove(key);
        }
    }

    private void CopyKeywords(JsonElement schema, JsonObject result)
    {
        foreach (string name in new[] { "title", "description", "format" })
        {
            if (Annotation(schema, name, name == "description" ? 4096 : 256) is not { } annotation) continue;
            context.Charge(JsonSerializer.SerializeToUtf8Bytes(annotation).Length);
            result[name] = annotation;
        }
        foreach (string name in new[] { "readOnly", "deprecated", "writeOnly" })
            if (schema.TryGetProperty(name, out JsonElement annotation))
                result[name] = JsonNode.Parse(annotation.GetRawText());
        foreach (string name in new[] { "type", "required", "enum", "const", "uniqueItems", "dependentRequired" })
        {
            if (!schema.TryGetProperty(name, out JsonElement value)) continue;
            context.Charge(Encoding.UTF8.GetByteCount(value.GetRawText()));
            result[name] = JsonNode.Parse(value.GetRawText());
        }
        foreach (string bound in new[] { "minLength", "maxLength", "minItems", "maxItems", "minProperties", "maxProperties" })
            CopyBound(schema, result, bound, integer: true);
        foreach (string bound in new[] { "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf" })
            CopyBound(schema, result, bound, integer: false);
    }

    private void Classify(JsonElement schema, JsonObject result, FieldScope scope)
    {
        string document = scope.Document;
        string location = scope.Location;
        schema.TryGetProperty("type", out JsonElement declaredType);
        if (ContainsType(declaredType, first: "integer", second: "number"))
            context.Report(classification: "converted", code: "schema-numeric-bounded-domain", document: document, location: At(location: location, token: "type"));
        bool container = ContainsType(declaredType, first: "object", second: "array");
        if (!scope.Secret && (container || schema.TryGetProperty("const", out _)))
        {
            // Structure and supplied public constants carry no collected answer.
            // Leaf answers remain sensitive, and writeOnly ancestry never lowers.
            result["x-configurator"]!["sensitivity"] = "public";
            context.Report(classification: "converted", code: container ? "schema-structure-classified-public" : "schema-constant-classified-public",
                document: document, location: At(location: location, token: container ? "type" : "const"));
        }
        if (declaredType.ValueKind == JsonValueKind.String && declaredType.GetString() == "null")
            ConvertNull(schema, result, scope);
        if (IsNullableVariant(schema: schema, declaredType: declaredType))
            context.Report(classification: "converted", code: "schema-nullable-variant-domain", document: document, location: At(location: location, token: "oneOf"));
    }

    private static bool IsNullableVariant(JsonElement schema, JsonElement declaredType) =>
        schema.TryGetProperty("oneOf", out _) && declaredType.ValueKind == JsonValueKind.Array &&
        declaredType.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == "null");

    private static bool ContainsType(JsonElement declared, string first, string second)
    {
        bool Matches(JsonElement type) => type.ValueKind == JsonValueKind.String &&
            (type.GetString() == first || type.GetString() == second);
        return Matches(declared) || declared.ValueKind == JsonValueKind.Array && declared.EnumerateArray().Any(Matches);
    }

    private void ConvertNull(JsonElement schema, JsonObject result, FieldScope scope)
    {
        if (schema.TryGetProperty("enum", out JsonElement nullChoices) &&
            nullChoices.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.Null) ||
            schema.TryGetProperty("const", out JsonElement nullConstant) && nullConstant.ValueKind != JsonValueKind.Null)
            throw new DefinitionSchemaImportException("schema-null-constraint-unsupported");
        result["type"] = new JsonArray("string", "null");
        result["enum"] = new JsonArray((JsonNode?)null);
        context.Report(classification: "converted", code: "schema-null-type-converted", document: scope.Document, location: At(location: scope.Location, token: "type"));
    }

    private void CopyChildren(JsonElement schema, JsonObject result, FieldScope scope)
    {
        if (schema.TryGetProperty("$defs", out JsonElement definitions))
            result["$defs"] = Definitions(definitions, scope);
        if (schema.TryGetProperty("properties", out JsonElement properties))
            result["properties"] = Properties(properties, scope);
        if (schema.TryGetProperty("additionalProperties", out JsonElement additional))
            result["additionalProperties"] = AdditionalProperties(additional, scope.Child("additionalProperties"));
        if (schema.TryGetProperty("items", out JsonElement items))
        {
            JsonObject item = Field(items, scope.Child("items"));
            result["items"] = item;
            if (item["x-configurator"]!["sensitivity"]!.GetValue<string>() == "secret")
                result["x-configurator"]!["sensitivity"] = "secret";
        }
        if (schema.TryGetProperty("oneOf", out JsonElement branches))
            result["oneOf"] = Variants(branches, scope);
        foreach (string name in new[] { "if", "then", "else" })
            if (schema.TryGetProperty(name, out JsonElement condition))
                result[name] = Condition(condition, document: scope.Document,
                    location: At(location: scope.Location, token: name), scope.Depth + 1);
    }

    private JsonObject Definitions(JsonElement definitions, FieldScope scope)
    {
        if (definitions.ValueKind != JsonValueKind.Object) throw new DefinitionSchemaImportException("schema-object-required");
        var retainedDefinitions = new JsonObject();
        foreach (JsonProperty definition in definitions.EnumerateObject())
            retainedDefinitions[definition.Name] = Field(definition.Value, scope.Child(keyword: "$defs", member: definition.Name));
        return retainedDefinitions;
    }

    private JsonObject Properties(JsonElement properties, FieldScope scope)
    {
        if (properties.ValueKind != JsonValueKind.Object || properties.EnumerateObject().Count() > 1024)
            throw new DefinitionSchemaImportException("schema-field-bound");
        var fields = new JsonObject();
        foreach (JsonProperty property in properties.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            context.Charge(JsonSerializer.SerializeToUtf8Bytes(property.Name).Length + 1);
            var child = scope.Child(keyword: "properties", member: property.Name);
            JsonObject field = Field(property.Value, child);
            // A title that only repeats the key adds noise. The compiler humanizes untitled keys.
            if (field["title"] is JsonValue title && title.GetValue<string>() == property.Name)
            {
                field.Remove("title");
                context.Report(classification: "converted", code: "schema-redundant-title-removed", document: scope.Document,
                    location: At(location: child.Location, token: "title"));
            }
            fields[property.Name] = field;
        }
        return fields;
    }

    private JsonNode AdditionalProperties(JsonElement additional, FieldScope child)
    {
        if (additional.ValueKind == JsonValueKind.False) return false;
        if (additional.ValueKind == JsonValueKind.Object) return Field(additional, child);
        context.Report(classification: "unsupported", code: "schema-untyped-map-unsupported",
            document: child.Document, location: child.Location);
        throw new DefinitionSchemaImportException("schema-untyped-map-unsupported");
    }

    private JsonArray Variants(JsonElement branches, FieldScope scope)
    {
        if (branches.ValueKind != JsonValueKind.Array || branches.GetArrayLength() is < 2 or > 16)
        {
            context.Report(classification: "unsupported", code: "schema-variant-unsupported", document: scope.Document,
                location: At(location: scope.Location, token: "oneOf"));
            throw new DefinitionSchemaImportException("schema-variant-unsupported");
        }
        var variants = new JsonArray();
        int index = 0;
        foreach (JsonElement branch in branches.EnumerateArray())
            variants.Add(Field(branch, scope.Child(keyword: "oneOf", member: (index++).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        return variants;
    }

    private static string? Annotation(JsonElement schema, string name, int maximum)
    {
        string? text = Text(schema, name);
        if (text is null) return null;
        text = text.Replace(oldChar: '\r', newChar: ' ').Replace(oldChar: '\n', newChar: ' ').Replace(oldChar: '\t', newChar: ' ').Trim();
        if (text.Length == 0) return null;
        ValidateText(text, maximum);
        return text;
    }

    private static void ValidateText(string text, int maximum)
    {
        try { _ = DefinitionAdmission.Text(JsonSerializer.SerializeToElement(text), maximum); }
        catch (DefinitionException) { throw new DefinitionSchemaImportException("schema-annotation-bound"); }
    }

    private JsonObject Condition(JsonElement schema, string document, string location, int depth)
    {
        context.CheckExpansion(depth);
        context.Validate(schema, ["required", "properties", "const", "enum"], document: document, location: location);
        foreach (string name in new[] { "$ref", "$id", "$defs" })
            if (schema.TryGetProperty(name, out _))
            {
                context.Report(classification: "unsupported", code: "schema-condition-unsupported", document: document, location: At(location: location, token: name));
                throw new DefinitionSchemaImportException("schema-condition-unsupported");
            }
        var result = new JsonObject();
        foreach (string name in new[] { "required", "const", "enum" })
            if (schema.TryGetProperty(name, out JsonElement value))
            {
                context.Charge(Encoding.UTF8.GetByteCount(value.GetRawText()));
                result[name] = JsonNode.Parse(value.GetRawText());
            }
        if (schema.TryGetProperty("properties", out JsonElement properties))
        {
            if (properties.ValueKind != JsonValueKind.Object) throw new DefinitionSchemaImportException("schema-object-required");
            var fields = new JsonObject();
            foreach (JsonProperty property in properties.EnumerateObject())
                fields[property.Name] = Condition(property.Value, document: document,
                    location: At(location: At(location: location, token: "properties"), token: property.Name), depth + 1);
            result["properties"] = fields;
        }
        return result;
    }

    private static string? Text(JsonElement schema, string name) => schema.TryGetProperty(name, out JsonElement value)
        ? value.ValueKind == JsonValueKind.String ? value.GetString() : throw new DefinitionSchemaImportException("schema-annotation-invalid") : null;

    private static void CopyBound(JsonElement schema, JsonObject target, string name, bool integer)
    {
        if (!schema.TryGetProperty(name, out JsonElement value)) return;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out _)
            || integer && (!value.TryGetInt32(out int count) || count < 0))
            throw new DefinitionSchemaImportException("schema-bound-unrepresentable");
        try
        {
            byte[] canonical = DefinitionJson.Canonicalize(value,
                new Composition.CompositionBudget(Composition.CompositionLimits.Default));
            target[name] = JsonNode.Parse(canonical);
        }
        catch (DefinitionException) { throw new DefinitionSchemaImportException("schema-bound-unrepresentable"); }
    }
}
