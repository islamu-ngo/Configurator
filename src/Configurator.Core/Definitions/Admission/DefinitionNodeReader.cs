namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal sealed class DefinitionNodeReader(SortedSet<string> capabilities, JsonElement schemaRoot,
    HashSet<string> references, CompositionBudget budget)
{
    internal static DefinitionNode Read(JsonElement schema, SortedSet<string> capabilities, bool publicAncestors,
        JsonElement schemaRoot, HashSet<string> references, CompositionBudget budget, int depth,
        string schemaPath = "/configuration") =>
        new DefinitionNodeReader(capabilities, schemaRoot, references, budget)
            .ReadNode(schema, publicAncestors, depth, schemaPath);

    private DefinitionNode ReadNode(JsonElement schema, bool publicAncestors, int depth, string schemaPath)
    {
        try
        {
            return ReadNodeCore(schema, publicAncestors, depth, schemaPath);
        }
        catch (DefinitionException exception) { throw exception.AtSchemaPath(schemaPath); }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or ArgumentException or OverflowException)
        {
            // Containment reason: Attach the schema path, not parser text or values, when a malformed node cannot be read.
            throw new DefinitionException(DefinitionDiagnosticCodes.DefinitionInvalid).AtSchemaPath(schemaPath);
        }
    }

    private DefinitionNode ReadNodeCore(JsonElement schema, bool publicAncestors, int depth, string schemaPath)
    {
        budget.Node(depth);
        ReadTags(schema, schemaPath);
        ReadDefinitions(schema, publicAncestors, depth, schemaPath);
        if (schema.TryGetProperty("$ref", out JsonElement reference))
            return ReadReference(schema: schema, reference: reference, publicAncestors, depth);

        var (nodeType, nullable) = ReadType(schema);
        bool publicContext = ReadVisibility(schema, nodeType, publicAncestors, out JsonElement extension);
        var properties = new Dictionary<string, DefinitionNode>(StringComparer.Ordinal);
        var required = new List<string>();
        var variants = ReadVariants(schema, nodeType, publicContext, depth, schemaPath);
        DefinitionNode? map = null;
        if (nodeType == DefinitionNodeType.Mapping)
        {
            map = ReadMap(schema, variants.Count, publicContext, depth, schemaPath);
            ReadProperties(schema, properties, publicContext, depth, schemaPath);
            ReadRequired(schema, properties, required);
        }
        else if (schema.TryGetProperty("properties", out _) || schema.TryGetProperty("required", out _)
            || schema.TryGetProperty("additionalProperties", out _)) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
        DefinitionNodeRules.ValidateRelationships(schema, nodeType, properties, capabilities);
        DefinitionNode? items = null;
        if (nodeType == DefinitionNodeType.Sequence)
            items = ReadNode(schema.GetProperty("items"), publicContext, depth + 1, schemaPath + "/items");
        else if (schema.TryGetProperty("items", out _)) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);

        DefinitionNodeRules.ValidateBounds(schema, nodeType, capabilities);
        var node = new DefinitionNode(nodeType, nullable, properties, required, items: items, additionalProperties: map, variants,
            ReadKeywords(schema));
        AdmitKeywords(node, depth);
        DefinitionNodeRules.ValidateValues(schema, node, capabilities);
        DefinitionNodeMetadata.Validate(schema: schema, @extension: extension, node, publicContext, capabilities);
        return node;
    }

    private static JsonElement ReadKeywords(JsonElement schema)
    {
        var keywords = new JsonObject();
        foreach (JsonProperty property in schema.EnumerateObject())
            if (property.Name is not ("properties" or "required" or "items" or "additionalProperties" or "$defs" or "oneOf"))
                keywords.Add(property.Name, JsonNode.Parse(property.Value.GetRawText()));
        return JsonSerializer.SerializeToElement(keywords, CoreJsonContext.Default.JsonObject);
    }

    private void AdmitKeywords(DefinitionNode node, int depth)
    {
        if (node.StartsWith is not null || node.EndsWith is not null) capabilities.Add("schema.literalAffixes");
        if (node.UrlOptions is not null) capabilities.Add("schema.urlOptions");
        ChargeKeywords(node.Keywords, depth);
    }

    private void ReadTags(JsonElement schema, string schemaPath)
    {
        if (schema.TryGetProperty("x-configurator", out JsonElement tagMetadata)
            && tagMetadata.ValueKind == JsonValueKind.Object && tagMetadata.TryGetProperty("tags", out JsonElement tags))
        {
            try { _ = DefinitionTags.Read(tags); }
            catch (DefinitionException exception) { throw exception.AtSchemaPath(schemaPath + "/x-configurator/tags"); }
            capabilities.Add(DefinitionTags.Capability);
        }
    }

    private void ReadDefinitions(JsonElement schema, bool publicAncestors, int depth, string schemaPath)
    {
        if (schema.TryGetProperty("$defs", out JsonElement definitions))
        {
            if (definitions.ValueKind != JsonValueKind.Object || definitions.EnumerateObject().Count() > 1024)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaReference);
            foreach (JsonProperty definition in definitions.EnumerateObject())
                _ = ReadNode(definition.Value, publicAncestors, depth + 1, schemaPath + "/$defs/" + Escape(definition.Name));
            capabilities.Add("schema.localRef");
        }
    }

    private DefinitionNode ReadReference(JsonElement schema, JsonElement reference, bool publicAncestors, int depth)
    {
        Only(schema, "$ref", "title", "description", "readOnly", "writeOnly", "deprecated", "examples", "default", "x-configurator", "$defs");
        string pointer = reference.GetString()!;
        if (!pointer.StartsWith("#/$defs/", StringComparison.Ordinal) || pointer.Contains('%', StringComparison.Ordinal) ||
            references.Count >= 32 || !references.Add(pointer)) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaReference);
        try
        {
            JsonObject merged = DefinitionNodeReference.Expand(schemaRoot, pointer, schema);
            capabilities.Add("schema.localRef");
            using JsonDocument expanded = JsonDocument.Parse(merged.ToJsonString());
            return ReadNode(expanded.RootElement, publicAncestors, depth, "/configuration" + pointer[1..]);
        }
        finally { references.Remove(pointer); }
    }

    private (DefinitionNodeType Type, bool Nullable) ReadType(JsonElement schema)
    {
        Only(schema, "type", "title", "description", "enum", "const", "properties", "required", "additionalProperties",
            "items", "minimum", "maximum", "minLength", "maxLength", "minItems", "maxItems", "minProperties",
            "maxProperties", "format", "default", "readOnly", "writeOnly", "deprecated", "examples", "x-configurator",
            "if", "then", "else", "dependentRequired", "$defs", "oneOf", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "uniqueItems");
        JsonElement type = schema.GetProperty("type");
        bool nullable = type.ValueKind == JsonValueKind.Array;
        string spelling;
        if (nullable)
        {
            string?[] types = type.EnumerateArray().Select(item => item.GetString()).ToArray();
            if (types.Length != 2 || types.Count(item => item == "null") != 1) throw new DefinitionException(DefinitionDiagnosticCodes.TypeInvalid);
            spelling = types.Single(item => item != "null")!;
            capabilities.Add("schema.nullable");
        }
        else spelling = type.GetString()!;
        DefinitionNodeType nodeType = ParseType(spelling);
        capabilities.Add("schema." + spelling);
        return (nodeType, nullable);
    }

    private static DefinitionNodeType ParseType(string spelling) => spelling switch
    {
        "string" => DefinitionNodeType.Text,
        "boolean" => DefinitionNodeType.Boolean,
        "integer" => DefinitionNodeType.WholeNumber,
        "number" => DefinitionNodeType.Number,
        "object" => DefinitionNodeType.Mapping,
        "array" => DefinitionNodeType.Sequence,
        _ => throw new DefinitionException(DefinitionDiagnosticCodes.TypeUnsupported)
    };

    private bool ReadVisibility(JsonElement schema, DefinitionNodeType nodeType, bool publicAncestors, out JsonElement extension)
    {
        ValidateAnnotations(schema);
        bool writeOnly = schema.TryGetProperty("writeOnly", out var write) && write.GetBoolean();
        string sensitivity = schema.TryGetProperty("x-configurator", out extension)
            ? ReadSensitivity(schema: schema, @extension: extension, nodeType) : "sensitive";
        return publicAncestors && sensitivity == "public" && !writeOnly;
    }

    private static void ValidateAnnotations(JsonElement schema)
    {
        foreach (string name in new[] { "title", "description", "format" })
            if (schema.TryGetProperty(name, out var text)) Text(text, name == "description" ? 4096 : 256);
        foreach (string name in new[] { "readOnly", "writeOnly", "deprecated" })
            if (schema.TryGetProperty(name, out var flag)) _ = flag.GetBoolean();
    }

    private string ReadSensitivity(JsonElement schema, JsonElement extension, DefinitionNodeType nodeType)
    {
        string sensitivity = "sensitive";
        Only(extension, "sensitivity", "initialValue", "suggestedValue", "suggestedFrom", "notBlank", "startsWith", "endsWith", "urlOptions", "detail", "guidance", "secret", "choices", "units",
            "uniqueBy", "applicableWhen", "requiredWhen", "propertyOrder", "order", "placeholder", "defaultText", "deprecationMessage",
            "widget", "rows", "syntax", "booleanLabels", "itemTitlePointer", "displayRawKey", "constraints", "tags");
        ReadSuggestion(extension);
        if (extension.TryGetProperty("sensitivity", out var declared))
        {
            sensitivity = declared.GetString()!;
            Choice(extension, "sensitivity", DefinitionVocabulary.Sensitivities);
        }
        if (extension.TryGetProperty("secret", out JsonElement secret))
        {
            if (nodeType != DefinitionNodeType.Text || sensitivity == "public")
                throw new DefinitionException(DefinitionDiagnosticCodes.SecretPolicyInvalid);
            _ = DefinitionSecretAdmission.Read(secret: secret, schema: schema);
            sensitivity = "secret";
            capabilities.Add("schema.secret");
        }
        return sensitivity;
    }

    private void ReadSuggestion(JsonElement extension)
    {
        if (extension.TryGetProperty("suggestedFrom", out JsonElement suggestedFrom))
        {
            if (extension.TryGetProperty("suggestedValue", out _))
                throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionConflict);
            Only(suggestedFrom, "pointer", "expression", "when");
            if (suggestedFrom.TryGetProperty("pointer", out JsonElement p) == suggestedFrom.TryGetProperty("expression", out _))
                throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
            if (p.ValueKind != JsonValueKind.Undefined) _ = DefinitionPath.Parse(p.GetString()!);
            else capabilities.Add("values.expression");
            capabilities.Add("values.suggested-from");
        }
    }

    private List<DefinitionNode> ReadVariants(JsonElement schema, DefinitionNodeType nodeType, bool publicContext,
        int depth, string schemaPath)
    {
        var variants = new List<DefinitionNode>();
        if (schema.TryGetProperty("oneOf", out JsonElement alternatives))
        {
            if (nodeType != DefinitionNodeType.Mapping || alternatives.ValueKind != JsonValueKind.Array ||
                alternatives.GetArrayLength() is < 2 or > 16 || schema.TryGetProperty("properties", out _) ||
                schema.TryGetProperty("required", out _) || schema.TryGetProperty("additionalProperties", out _))
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaVariant);
            int alternativeIndex = 0;
            foreach (JsonElement alternative in alternatives.EnumerateArray())
                variants.Add(ReadNode(alternative, publicContext, depth + 1,
                    schemaPath + "/oneOf/" + (alternativeIndex++).ToString(CultureInfo.InvariantCulture)));
            capabilities.Add("schema.variant");
        }
        return variants;
    }

    private DefinitionNode? ReadMap(JsonElement schema, int variantCount, bool publicContext, int depth, string schemaPath)
    {
        DefinitionNode? map = null;
        if (variantCount == 0 && (!schema.TryGetProperty("additionalProperties", out var additional) ||
            additional.ValueKind is not (JsonValueKind.False or JsonValueKind.Object)))
            throw new DefinitionException(DefinitionDiagnosticCodes.MapSemanticsUnsupported);
        if (schema.TryGetProperty("additionalProperties", out var typedMap) && typedMap.ValueKind == JsonValueKind.Object)
        {
            map = ReadNode(typedMap, publicContext, depth + 1, schemaPath + "/additionalProperties");
            capabilities.Add("schema.map");
        }
        return map;
    }

    private void ReadProperties(JsonElement schema, Dictionary<string, DefinitionNode> properties, bool publicContext,
        int depth, string schemaPath)
    {
        if (schema.TryGetProperty("properties", out var children))
            foreach (JsonProperty child in children.EnumerateObject())
                properties.Add(child.Name, ReadNode(child.Value, publicContext, depth + 1,
                    schemaPath + "/properties/" + Escape(child.Name)));
    }

    private static string Escape(string name) =>
        name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
            .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);

    private static void ReadRequired(JsonElement schema, Dictionary<string, DefinitionNode> properties, List<string> required)
    {
        if (schema.TryGetProperty("required", out var requiredNames))
        {
            foreach (JsonElement name in requiredNames.EnumerateArray())
            {
                string key = name.GetString()!;
                if (!properties.ContainsKey(key) || required.Contains(key, StringComparer.Ordinal))
                    throw new DefinitionException(DefinitionDiagnosticCodes.RequiredInvalid);
                required.Add(key);
            }
        }
        // A member is either unconditionally required or required while its condition holds, never both.
        if (properties.Any(pair => required.Contains(pair.Key, StringComparer.Ordinal)
                && pair.Value.Keywords.TryGetProperty("x-configurator", out JsonElement member)
                && member.TryGetProperty("requiredWhen", out _)))
            throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
    }

    private void ChargeKeywords(JsonElement value, int level)
    {
        budget.Node(level);
        if (value.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty property in value.EnumerateObject())
            {
                budget.Scalar(property.Name);
                ChargeKeywords(property.Value, level + 1);
            }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (JsonElement child in value.EnumerateArray()) ChargeKeywords(child, level + 1);
        else if (value.ValueKind == JsonValueKind.String) budget.Scalar(value.GetString()!);
    }
}
