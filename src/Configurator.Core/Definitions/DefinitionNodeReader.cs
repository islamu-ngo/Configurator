namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Configurator.Core.Composition;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal static class DefinitionNodeReader
{
    internal static DefinitionNode Read(JsonElement schema, SortedSet<string> capabilities, bool publicAncestors,
        bool secretAncestors, JsonElement schemaRoot, HashSet<string> references, CompositionBudget budget, int depth,
        string schemaPath = "/configuration")
    {
        try
        {
            return ReadNodeCore(schema, capabilities, publicAncestors: publicAncestors, secretAncestors: secretAncestors, schemaRoot, references,
                budget, depth, schemaPath);
        }
        catch (DefinitionException exception) { throw exception.AtSchemaPath(schemaPath); }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or ArgumentException or OverflowException)
        {
            // Containment reason: Attach the schema path, not parser text or values, when a malformed node cannot be read.
            throw new DefinitionException(DefinitionDiagnosticCodes.DefinitionInvalid).AtSchemaPath(schemaPath);
        }
    }

    private static DefinitionNode ReadNodeCore(JsonElement schema, SortedSet<string> capabilities, bool publicAncestors,
        bool secretAncestors, JsonElement schemaRoot, HashSet<string> references, CompositionBudget budget, int depth,
        string schemaPath)
    {
        budget.Node(depth);
        if (schema.TryGetProperty("x-configurator", out JsonElement tagMetadata)
            && tagMetadata.ValueKind == JsonValueKind.Object && tagMetadata.TryGetProperty("tags", out JsonElement tags))
        {
            try { _ = DefinitionTags.Read(tags); }
            catch (DefinitionException exception) { throw exception.AtSchemaPath(schemaPath + "/x-configurator/tags"); }
            capabilities.Add(DefinitionTags.Capability);
        }
        if (schema.TryGetProperty("$defs", out JsonElement definitions))
        {
            if (definitions.ValueKind != JsonValueKind.Object || definitions.EnumerateObject().Count() > 1024)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaReference);
            foreach (JsonProperty definition in definitions.EnumerateObject())
                _ = Read(definition.Value, capabilities, publicAncestors: publicAncestors, secretAncestors: secretAncestors,
                    schemaRoot, references, budget, depth + 1,
                    schemaPath + "/$defs/" + definition.Name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
                        .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal));
            capabilities.Add("schema.localRef");
        }
        if (schema.TryGetProperty("$ref", out JsonElement reference))
        {
            Only(schema, "$ref", "title", "description", "readOnly", "writeOnly", "deprecated", "examples", "default", "x-configurator", "$defs");
            string pointer = reference.GetString()!;
            if (!pointer.StartsWith("#/$defs/", StringComparison.Ordinal) || pointer.Contains('%', StringComparison.Ordinal) ||
                references.Count >= 32 || !references.Add(pointer)) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaReference);
            try
            {
                JsonElement target = schemaRoot;
                DefinitionPath path = DefinitionPath.Parse(pointer[1..]);
                for (int index = 0; index < path.Segments.Count; index++)
                {
                    if (target.ValueKind == JsonValueKind.Object && target.TryGetProperty(path.Segments[index], out target)) continue;
                    if (target.ValueKind == JsonValueKind.Array && path.TryGetArrayIndex(index, out int position) &&
                        position < target.GetArrayLength()) { target = target[position]; continue; }
                    throw new DefinitionException(DefinitionDiagnosticCodes.SchemaReference);
                }
                JsonObject merged = JsonNode.Parse(target.GetRawText())!.AsObject();
                foreach (JsonProperty annotation in schema.EnumerateObject())
                {
                    if (annotation.Name is "$ref" or "$defs") continue;
                    if (annotation.Name == "writeOnly" && merged["writeOnly"]?.GetValue<bool>() == true) continue;
                    if (annotation.Name == "x-configurator")
                    {
                        JsonObject incoming = JsonNode.Parse(annotation.Value.GetRawText())!.AsObject();
                        JsonObject previous = merged["x-configurator"] as JsonObject ?? new();
                        string oldSensitivity = previous.ContainsKey("secret") || merged["writeOnly"]?.GetValue<bool>() == true
                            ? "secret" : previous["sensitivity"]?.GetValue<string>() ?? "sensitive";
                        string newSensitivity = incoming["sensitivity"]?.GetValue<string>() ?? oldSensitivity;
                        if (incoming.ContainsKey("sensitivity") && incoming["sensitivity"] is null)
                            throw new DefinitionException(DefinitionDiagnosticCodes.SensitivityInvalid);
                        if (incoming.ContainsKey("sensitivity") && newSensitivity is not ("public" or "sensitive" or "secret"))
                            throw new DefinitionException(DefinitionDiagnosticCodes.SensitivityInvalid);
                        if (incoming.ContainsKey("secret") && incoming["sensitivity"]?.GetValue<string>() == "public")
                            throw new DefinitionException(DefinitionDiagnosticCodes.SecretPolicyInvalid);
                        static int Rank(string value) => value switch { "public" => 0, "sensitive" => 1, "secret" => 2, _ => -1 };
                        if (incoming.ContainsKey("sensitivity") && Rank(newSensitivity) < Rank(oldSensitivity))
                            throw new DefinitionException(DefinitionDiagnosticCodes.SensitivityDowngrade);
                        if (previous.ContainsKey("secret") && incoming.ContainsKey("secret")
                            && !JsonNode.DeepEquals(node1: previous["secret"], node2: incoming["secret"]))
                            throw new DefinitionException(DefinitionDiagnosticCodes.SecretPolicyConflict);
                        if (incoming.ContainsKey("secret")) newSensitivity = "secret";
                        foreach ((string name, JsonNode? value) in incoming)
                            if (name != "sensitivity")
                            {
                                // Reference overlays cannot replace inherited lexical assertions.
                                if ((name is "startsWith" or "endsWith" or "urlOptions")
                                    && previous.TryGetPropertyValue(name, out var existing)
                                    && !JsonNode.DeepEquals(node1: existing, node2: value))
                                    throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintConflict);
                                previous[name] = name == "constraints" && previous.TryGetPropertyValue(name, out var inherited)
                                    ? DefinitionConstraintReader.Merge(template: inherited, site: value) : value?.DeepClone();
                            }
                        previous["sensitivity"] = oldSensitivity == "secret" || newSensitivity == "secret" ? "secret"
                            : oldSensitivity == "sensitive" || newSensitivity == "sensitive" ? "sensitive" : "public";
                        merged["x-configurator"] = previous;
                    }
                    else merged[annotation.Name] = JsonNode.Parse(annotation.Value.GetRawText());
                }
                capabilities.Add("schema.localRef");
                using JsonDocument expanded = JsonDocument.Parse(merged.ToJsonString());
                return Read(expanded.RootElement, capabilities, publicAncestors: publicAncestors, secretAncestors: secretAncestors,
                    schemaRoot, references, budget, depth, "/configuration" + pointer[1..]);
            }
            finally { references.Remove(pointer); }
        }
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
        DefinitionNodeType nodeType = spelling switch
        {
            "string" => DefinitionNodeType.Text,
            "boolean" => DefinitionNodeType.Boolean,
            "integer" => DefinitionNodeType.WholeNumber,
            "number" => DefinitionNodeType.Number,
            "object" => DefinitionNodeType.Mapping,
            "array" => DefinitionNodeType.Sequence,
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.TypeUnsupported)
        };
        capabilities.Add("schema." + spelling);
        foreach (string name in new[] { "title", "description", "format" })
            if (schema.TryGetProperty(name, out var text)) Text(text, name == "description" ? 4096 : 256);
        foreach (string name in new[] { "readOnly", "writeOnly", "deprecated" })
            if (schema.TryGetProperty(name, out var flag)) _ = flag.GetBoolean();
        bool writeOnly = schema.TryGetProperty("writeOnly", out var write) && write.GetBoolean();
        JsonElement extension = default;
        bool hasExtension = schema.TryGetProperty("x-configurator", out extension);
        string sensitivity = "sensitive";
        if (hasExtension)
        {
            Only(extension, "sensitivity", "initialValue", "suggestedValue", "suggestedFrom", "notBlank", "startsWith", "endsWith", "urlOptions", "detail", "guidance", "secret", "choices", "units",
                "uniqueBy", "applicableWhen", "requiredWhen", "propertyOrder", "order", "placeholder", "defaultText", "deprecationMessage",
                "widget", "rows", "syntax", "booleanLabels", "itemTitlePointer", "displayRawKey", "constraints", "tags");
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
        }
        bool publicContext = publicAncestors && sensitivity == "public" && !writeOnly;
        bool secretContext = secretAncestors || sensitivity == "secret" || writeOnly;
        var properties = new Dictionary<string, DefinitionNode>(StringComparer.Ordinal);
        var required = new List<string>();
        DefinitionNode? items = null;
        DefinitionNode? map = null;
        var variants = new List<DefinitionNode>();
        if (schema.TryGetProperty("oneOf", out JsonElement alternatives))
        {
            if (nodeType != DefinitionNodeType.Mapping || alternatives.ValueKind != JsonValueKind.Array ||
                alternatives.GetArrayLength() is < 2 or > 16 || schema.TryGetProperty("properties", out _) ||
                schema.TryGetProperty("required", out _) || schema.TryGetProperty("additionalProperties", out _))
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaVariant);
            int alternativeIndex = 0;
            foreach (JsonElement alternative in alternatives.EnumerateArray())
                variants.Add(Read(alternative, capabilities, publicAncestors: publicContext, secretAncestors: secretContext, schemaRoot, references, budget,
                    depth + 1, schemaPath + "/oneOf/" + (alternativeIndex++).ToString(CultureInfo.InvariantCulture)));
            capabilities.Add("schema.variant");
        }
        if (nodeType == DefinitionNodeType.Mapping)
        {
            if (variants.Count == 0 && (!schema.TryGetProperty("additionalProperties", out var additional) ||
                additional.ValueKind is not (JsonValueKind.False or JsonValueKind.Object)))
                throw new DefinitionException(DefinitionDiagnosticCodes.MapSemanticsUnsupported);
            if (schema.TryGetProperty("additionalProperties", out var typedMap) && typedMap.ValueKind == JsonValueKind.Object)
            {
                map = Read(typedMap, capabilities, publicAncestors: publicContext, secretAncestors: secretContext, schemaRoot, references, budget,
                    depth + 1, schemaPath + "/additionalProperties");
                capabilities.Add("schema.map");
            }
            if (schema.TryGetProperty("properties", out var children))
                foreach (JsonProperty child in children.EnumerateObject())
                    properties.Add(child.Name, Read(child.Value, capabilities, publicAncestors: publicContext, secretAncestors: secretContext,
                        schemaRoot, references, budget, depth + 1,
                        schemaPath + "/properties/" + child.Name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
                            .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal)));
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
        else if (schema.TryGetProperty("properties", out _) || schema.TryGetProperty("required", out _)
            || schema.TryGetProperty("additionalProperties", out _)) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
        if (schema.TryGetProperty("if", out var guard))
        {
            if (nodeType != DefinitionNodeType.Mapping || !schema.TryGetProperty("then", out var consequence))
                throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
            Only(guard, "required", "properties");
            if (guard.TryGetProperty("required", out var presentNames)) Names(presentNames);
            if (guard.TryGetProperty("properties", out var guards))
            {
                if (guards.ValueKind != JsonValueKind.Object) throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
                foreach (JsonProperty property in guards.EnumerateObject())
                {
                    if (!properties.ContainsKey(property.Name)) throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
                    Only(property.Value, "const", "enum");
                    if (property.Value.TryGetProperty("const", out var expected))
                    {
                        if (!DefinitionValidator.ValueValid(properties[property.Name], expected))
                            throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
                    }
                    else if (property.Value.TryGetProperty("enum", out var guardChoices) && guardChoices.ValueKind == JsonValueKind.Array
                        && guardChoices.GetArrayLength() > 0)
                    {
                        foreach (JsonElement choice in guardChoices.EnumerateArray())
                            if (!DefinitionValidator.ValueValid(properties[property.Name], choice))
                                throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
                    }
                    else throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
                }
            }
            if (!guard.EnumerateObject().Any()) throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
            RequiredSet(consequence);
            if (schema.TryGetProperty("else", out var alternative)) RequiredSet(alternative);
            capabilities.Add("relationship.presence");
        }
        else if (schema.TryGetProperty("then", out _) || schema.TryGetProperty("else", out _))
            throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
        if (schema.TryGetProperty("dependentRequired", out var dependencies))
        {
            if (nodeType != DefinitionNodeType.Mapping || dependencies.ValueKind != JsonValueKind.Object)
                throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
            foreach (JsonProperty dependency in dependencies.EnumerateObject())
            {
                if (!properties.ContainsKey(dependency.Name)) throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
                Names(dependency.Value);
            }
            capabilities.Add("relationship.presence");
        }
        void RequiredSet(JsonElement assertion)
        {
            Only(assertion, "required");
            Names(assertion.GetProperty("required"));
        }
        void Names(JsonElement names)
        {
            if (names.ValueKind != JsonValueKind.Array || names.GetArrayLength() is < 1 or > 1024)
                throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement name in names.EnumerateArray())
                if (!properties.ContainsKey(name.GetString()!) || !seen.Add(name.GetString()!))
                    throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
        }
        if (nodeType == DefinitionNodeType.Sequence) items = Read(schema.GetProperty("items"), capabilities, publicAncestors: publicContext, secretAncestors: secretContext,
            schemaRoot, references, budget, depth + 1, schemaPath + "/items");
        else if (schema.TryGetProperty("items", out _)) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
        foreach ((string low, string high, DefinitionNodeType owner) in new[]
        {
            ("minLength", "maxLength", DefinitionNodeType.Text),
            ("minItems", "maxItems", DefinitionNodeType.Sequence),
            ("minProperties", "maxProperties", DefinitionNodeType.Mapping),
            ("minimum", "maximum", DefinitionNodeType.Number),
            ("exclusiveMinimum", "exclusiveMaximum", DefinitionNodeType.Number)
        })
        {
            decimal? lower = Bound(low);
            decimal? upper = Bound(high);
            if (lower > upper) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
            decimal? Bound(string name)
            {
                if (!schema.TryGetProperty(name, out var value)) return null;
                if (owner == DefinitionNodeType.Number ? nodeType is not (DefinitionNodeType.Number or DefinitionNodeType.WholeNumber) : nodeType != owner)
                    throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
                decimal number = value.GetDecimal();
                if (owner != DefinitionNodeType.Number && (number < 0 || number != decimal.Truncate(number) || number > int.MaxValue))
                    throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
                capabilities.Add("schema.bounds");
                return number;
            }
        }
        if (schema.TryGetProperty("multipleOf", out JsonElement multiple))
        {
            if (nodeType is not (DefinitionNodeType.Number or DefinitionNodeType.WholeNumber) || multiple.GetDecimal() <= 0)
                throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            capabilities.Add("schema.multipleOf");
        }
        decimal? lowerBound = null, upperBound = null;
        bool lowerExclusive = false, upperExclusive = false;
        foreach (string name in new[] { "minimum", "exclusiveMinimum", "maximum", "exclusiveMaximum" })
        {
            if (!schema.TryGetProperty(name, out JsonElement bound)) continue;
            decimal number = bound.GetDecimal();
            if (name is "minimum" or "exclusiveMinimum")
            {
                if (!lowerBound.HasValue || number > lowerBound.Value)
                {
                    lowerBound = number;
                    lowerExclusive = name == "exclusiveMinimum";
                }
                else if (number == lowerBound.Value) lowerExclusive |= name == "exclusiveMinimum";
            }
            else if (!upperBound.HasValue || number < upperBound.Value)
            {
                upperBound = number;
                upperExclusive = name == "exclusiveMaximum";
            }
            else if (number == upperBound.Value) upperExclusive |= name == "exclusiveMaximum";
        }
        if (lowerBound > upperBound || lowerBound.HasValue && lowerBound == upperBound && (lowerExclusive || upperExclusive))
            throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
        if (schema.TryGetProperty("uniqueItems", out JsonElement uniqueItems))
        {
            if (nodeType != DefinitionNodeType.Sequence) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            if (uniqueItems.GetBoolean()) capabilities.Add("schema.uniqueItems");
        }
        var keywords = new JsonObject();
        foreach (JsonProperty property in schema.EnumerateObject())
            if (property.Name is not ("properties" or "required" or "items" or "additionalProperties" or "$defs" or "oneOf"))
                keywords.Add(property.Name, JsonNode.Parse(property.Value.GetRawText()));
        var node = new DefinitionNode(nodeType, nullable, properties, required, items: items, additionalProperties: map, variants,
            JsonSerializer.SerializeToElement(keywords, CoreJsonContext.Default.JsonObject));
        if (node.StartsWith is not null || node.EndsWith is not null) capabilities.Add("schema.literalAffixes");
        if (node.UrlOptions is not null) capabilities.Add("schema.urlOptions");
        ChargeKeywords(node.Keywords, depth);
        void ChargeKeywords(JsonElement value, int level)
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
        if (schema.TryGetProperty("format", out JsonElement format))
        {
            if (nodeType != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            if (DefinitionFormatValidator.RequiredCapability(format.GetString()!) is { } capability)
                capabilities.Add(capability);
        }
        if (schema.TryGetProperty("enum", out var choices))
        {
            if (nodeType is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence || choices.GetArrayLength() is < 1 or > 256)
                throw new DefinitionException(DefinitionDiagnosticCodes.EnumInvalid);
            var values = new HashSet<string>(StringComparer.Ordinal);
            JsonValueKind? kind = null;
            foreach (JsonElement value in choices.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Null)
                {
                    if (!nullable || !values.Add("null")) throw new DefinitionException(DefinitionDiagnosticCodes.EnumInvalid);
                    continue;
                }
                JsonValueKind scalarKind = value.ValueKind == JsonValueKind.False ? JsonValueKind.True : value.ValueKind;
                if (value.ValueKind is JsonValueKind.Array or JsonValueKind.Object or JsonValueKind.Null
                    || kind.HasValue && kind != scalarKind || !values.Add(value.GetRawText())
                    || !DefinitionValidator.ValueValid(node, value)) throw new DefinitionException(DefinitionDiagnosticCodes.EnumInvalid);
                kind = scalarKind;
            }
            capabilities.Add("schema.enum");
        }
        if (schema.TryGetProperty("const", out var constant))
        {
            if (constant.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                || !DefinitionValidator.ValueValid(node, constant)) throw new DefinitionException(DefinitionDiagnosticCodes.ConstInvalid);
            capabilities.Add("schema.const");
        }
        if (hasExtension)
        {
            if (extension.TryGetProperty("uniqueBy", out var uniqueBy))
            {
                if (nodeType != DefinitionNodeType.Sequence || items?.Type != DefinitionNodeType.Mapping)
                    throw new DefinitionException(DefinitionDiagnosticCodes.UniqueKeyInvalid);
                foreach (DefinitionPath path in DefinitionUniqueKey.Paths(uniqueBy))
                {
                    DefinitionNode current = items;
                    foreach (string name in path.Segments)
                        if (current.Type != DefinitionNodeType.Mapping
                            || !current.Required.Contains(name, StringComparer.Ordinal)
                            || !current.Properties.TryGetValue(name, out current!))
                            throw new DefinitionException(DefinitionDiagnosticCodes.UniqueKeyInvalid);
                    if (current.Type != DefinitionNodeType.Text || current.IsNullable)
                        throw new DefinitionException(DefinitionDiagnosticCodes.UniqueKeyInvalid);
                }
                capabilities.Add("schema.uniqueBy");
            }
            if (extension.TryGetProperty("notBlank", out var notBlank))
            {
                if (nodeType != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
                if (notBlank.GetBoolean()) capabilities.Add("schema.notBlank");
            }
            if (extension.TryGetProperty("detail", out _)) Choice(extension, "detail", "basic", "standard", "advanced");
            if (extension.TryGetProperty("units", out var units)) Text(units, 128);
            if (extension.TryGetProperty("guidance", out var guidance)) ValidateGuidance(guidance);
            if (extension.TryGetProperty("choices", out var labels)) ValidateChoices(schema: schema, entries: labels);
            if (extension.TryGetProperty("propertyOrder", out _) && nodeType != DefinitionNodeType.Mapping)
                throw new DefinitionException(DefinitionDiagnosticCodes.PropertyOrderInvalid);
            if (extension.TryGetProperty("order", out var rank)
                && (rank.ValueKind != JsonValueKind.Number || !rank.TryGetInt32(out int position)
                    || position is < -1_000_000 or > 1_000_000))
                throw new DefinitionException(DefinitionDiagnosticCodes.PropertyOrderInvalid);
            ValidatePresentationMetadata(schema: schema, @extension: extension, nodeType, items);
        }
        bool protectedTree = !publicContext || properties.Values.Concat(variants).Any(Protected) ||
            items is not null && Protected(items) || map is not null && Protected(map);
        // A placeholder is an input exemplar, so it follows the same public-only floor as examples.
        if (hasExtension && extension.TryGetProperty("placeholder", out _) && protectedTree)
            throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueProtected);
        foreach (string name in new[] { "default", "const", "examples" })
            if (schema.TryGetProperty(name, out var value))
            {
                if (protectedTree) throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueProtected);
                if (name == "examples")
                {
                    if (value.GetArrayLength() > 256 || value.EnumerateArray().Any(item => !DefinitionValidator.ValueValid(node, item)))
                        throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueInvalid);
                }
                else if (!DefinitionValidator.ValueValid(node, value)) throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueInvalid);
            }
        foreach (string name in new[] { "initialValue", "suggestedValue" })
            if (hasExtension && extension.TryGetProperty(name, out var value))
            {
                // A public container may open with an initial value that holds protected members, provided the value
                // itself supplies none of them; absent required members then become operator obligations.
                bool opensContainer = name == "initialValue" && publicContext && !SuppliesProtected(node, value);
                if (protectedTree && !opensContainer
                    || !DefinitionValidator.ValueValid(node, value, name != "initialValue"))
                    throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueInvalid);
                capabilities.Add(name == "initialValue" ? "values.initial" : "values.suggested");
            }
        return node;
    }

    /// <summary>
    /// Admits partial choice metadata: each entry annotates one distinct <c>enum</c> member, labels are optional
    /// (omitted labels humanize), and a deprecation message requires the member to be deprecated.
    /// </summary>
    private static void ValidateChoices(JsonElement schema, JsonElement entries)
    {
        if (!schema.TryGetProperty("enum", out JsonElement enumValues) || entries.ValueKind != JsonValueKind.Array
            || entries.GetArrayLength() is < 1 || entries.GetArrayLength() > enumValues.GetArrayLength())
            throw new DefinitionException(DefinitionDiagnosticCodes.ChoicesInvalid);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement entry in entries.EnumerateArray())
        {
            Only(entry, "value", "label", "explanation", "deprecated", "deprecationMessage");
            string value = entry.GetProperty("value").GetRawText();
            if (!seen.Add(value) || !enumValues.EnumerateArray().Any(item => JsonElement.DeepEquals(element1: item, element2: entry.GetProperty("value"))))
                throw new DefinitionException(DefinitionDiagnosticCodes.ChoicesInvalid);
            if (entry.TryGetProperty("label", out var label)) Text(label, 256);
            if (entry.TryGetProperty("explanation", out var explanation)) Text(explanation, 2048);
            bool deprecated = entry.TryGetProperty("deprecated", out var flag) && flag.GetBoolean();
            if (entry.TryGetProperty("deprecationMessage", out var message))
            {
                if (!deprecated) throw new DefinitionException(DefinitionDiagnosticCodes.DeprecationInvalid);
                Text(message, 2048);
            }
        }
    }

    /// <summary>
    /// Admits non-value display metadata. Text uses the shared markup-free floor; widget-specific options require
    /// a compatible widget and node type so clients never receive contradictory hints.
    /// </summary>
    private static void ValidatePresentationMetadata(JsonElement schema, JsonElement extension, DefinitionNodeType nodeType,
        DefinitionNode? items)
    {
        bool scalar = nodeType is DefinitionNodeType.Text or DefinitionNodeType.Number or DefinitionNodeType.WholeNumber;
        if (extension.TryGetProperty("placeholder", out var placeholder))
        {
            Text(placeholder, 256);
            if (!scalar) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
        }
        if (extension.TryGetProperty("defaultText", out var defaultText)) Text(defaultText, 1024);
        if (extension.TryGetProperty("deprecationMessage", out var deprecation))
        {
            Text(deprecation, 2048);
            if (!schema.TryGetProperty("deprecated", out var deprecated) || !deprecated.GetBoolean())
                throw new DefinitionException(DefinitionDiagnosticCodes.DeprecationInvalid);
        }
        if (extension.TryGetProperty("displayRawKey", out var raw)) _ = raw.GetBoolean();
        DefinitionFieldWidget widget = DefinitionFieldWidget.Auto;
        if (extension.TryGetProperty("widget", out var declared))
        {
            widget = DefinitionFieldPresentationMetadata.ParseWidget(declared.GetString());
            bool compatible = widget switch
            {
                DefinitionFieldWidget.Auto => true,
                DefinitionFieldWidget.SingleLine or DefinitionFieldWidget.MultiLine or DefinitionFieldWidget.Markdown
                    or DefinitionFieldWidget.Code => nodeType == DefinitionNodeType.Text,
                DefinitionFieldWidget.Select or DefinitionFieldWidget.Radio => schema.TryGetProperty("enum", out _),
                DefinitionFieldWidget.ChoiceCards => scalar && schema.TryGetProperty("enum", out _),
                DefinitionFieldWidget.CheckboxGroup =>
                    nodeType == DefinitionNodeType.Sequence && items is not null &&
                    items.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) &&
                    items.Keywords.TryGetProperty("enum", out _) &&
                    schema.TryGetProperty("uniqueItems", out JsonElement unique) && unique.ValueKind == JsonValueKind.True,
                DefinitionFieldWidget.Switch => nodeType == DefinitionNodeType.Boolean,
                DefinitionFieldWidget.Slider => nodeType is DefinitionNodeType.Number or DefinitionNodeType.WholeNumber
                    && (schema.TryGetProperty("minimum", out _) || schema.TryGetProperty("exclusiveMinimum", out _))
                    && (schema.TryGetProperty("maximum", out _) || schema.TryGetProperty("exclusiveMaximum", out _)),
                _ => false
            };
            if (!compatible) throw new DefinitionException(DefinitionDiagnosticCodes.WidgetInvalid);
        }
        if (extension.TryGetProperty("rows", out var rows) && (widget is not (DefinitionFieldWidget.MultiLine
            or DefinitionFieldWidget.Markdown or DefinitionFieldWidget.Code) || !rows.TryGetInt32(out int count) || count is < 1 or > 64))
            throw new DefinitionException(DefinitionDiagnosticCodes.WidgetInvalid);
        if (extension.TryGetProperty("syntax", out var syntax) && (widget != DefinitionFieldWidget.Code
            || syntax.GetString() is not { Length: > 0 and <= 32 } language
            || !language.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '-' or '+' or '#')))
            throw new DefinitionException(DefinitionDiagnosticCodes.WidgetInvalid);
        if (extension.TryGetProperty("booleanLabels", out var booleanLabels))
        {
            if (nodeType != DefinitionNodeType.Boolean) throw new DefinitionException(DefinitionDiagnosticCodes.WidgetInvalid);
            Only(booleanLabels, "true", "false");
            Text(booleanLabels.GetProperty("true"), 128);
            Text(booleanLabels.GetProperty("false"), 128);
        }
        if (extension.TryGetProperty("itemTitlePointer", out var titlePointer))
        {
            if (nodeType != DefinitionNodeType.Sequence || items is not { Type: DefinitionNodeType.Mapping })
                throw new DefinitionException(DefinitionDiagnosticCodes.ItemTitleInvalid);
            DefinitionPath path = DefinitionPath.Parse(titlePointer.GetString()!);
            DefinitionNode current = items;
            foreach (string name in path.Segments)
                if (current.Type != DefinitionNodeType.Mapping || !current.Properties.TryGetValue(name, out current!))
                    throw new DefinitionException(DefinitionDiagnosticCodes.ItemTitleInvalid);
            // Row titles are visible in collapsed summaries, so only public scalars may title a row.
            if (path.Segments.Count == 0 || current.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
                || Protected(current)) throw new DefinitionException(DefinitionDiagnosticCodes.ItemTitleInvalid);
        }
    }

    /// <summary>True when <paramref name="value"/> carries data for a node that is itself non-public or write-only.</summary>
    private static bool SuppliesProtected(DefinitionNode node, JsonElement value)
    {
        if (OwnProtected(node) || node.Variants.Count > 0) return true;
        if (value.ValueKind == JsonValueKind.Object && node.Type == DefinitionNodeType.Mapping)
            return value.EnumerateObject().Any(member =>
                (node.Properties.GetValueOrDefault(member.Name) ?? node.AdditionalProperties) is not { } child
                || SuppliesProtected(child, member.Value));
        if (value.ValueKind == JsonValueKind.Array && node.Items is { } items)
            return value.EnumerateArray().Any(item => SuppliesProtected(items, item));
        return false;
    }

    private static bool OwnProtected(DefinitionNode node) =>
        node.Keywords.TryGetProperty("writeOnly", out var write) && write.GetBoolean()
        || !node.Keywords.TryGetProperty("x-configurator", out var extension)
        || !extension.TryGetProperty("sensitivity", out var sensitivity) || sensitivity.GetString() != "public";

    private static bool Protected(DefinitionNode node) =>
        node.Keywords.TryGetProperty("writeOnly", out var write) && write.GetBoolean()
        || !node.Keywords.TryGetProperty("x-configurator", out var extension)
        || !extension.TryGetProperty("sensitivity", out var sensitivity) || sensitivity.GetString() != "public"
        || node.Properties.Values.Concat(node.Variants).Any(Protected) || node.Items is not null && Protected(node.Items)
        || node.AdditionalProperties is not null && Protected(node.AdditionalProperties);

}
