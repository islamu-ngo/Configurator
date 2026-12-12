namespace Configurator.Core.Definitions;

using System.Text.Json;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal static class DefinitionNodeRules
{
    internal static void ValidateRelationships(JsonElement schema, DefinitionNodeType nodeType,
        Dictionary<string, DefinitionNode> properties, SortedSet<string> capabilities)
    {
        if (schema.TryGetProperty("if", out var guard))
        {
            if (nodeType != DefinitionNodeType.Mapping || !schema.TryGetProperty("then", out var consequence))
                throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
            ValidateGuard(guard, properties);
            RequiredSet(consequence, properties);
            if (schema.TryGetProperty("else", out var alternative)) RequiredSet(alternative, properties);
            capabilities.Add("relationship.presence");
        }
        else if (schema.TryGetProperty("then", out _) || schema.TryGetProperty("else", out _))
            throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
        ValidateDependencies(schema, nodeType, properties, capabilities);
    }

    private static void ValidateGuard(JsonElement guard, Dictionary<string, DefinitionNode> properties)
    {
        Only(guard, "required", "properties");
        if (guard.TryGetProperty("required", out var presentNames)) Names(presentNames, properties);
        if (guard.TryGetProperty("properties", out var guards))
        {
            if (guards.ValueKind != JsonValueKind.Object) throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
            foreach (JsonProperty property in guards.EnumerateObject())
                ValidateGuardProperty(property, properties);
        }
        if (!guard.EnumerateObject().Any()) throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
    }

    private static void ValidateGuardProperty(JsonProperty property, Dictionary<string, DefinitionNode> properties)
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

    private static void ValidateDependencies(JsonElement schema, DefinitionNodeType nodeType,
        Dictionary<string, DefinitionNode> properties, SortedSet<string> capabilities)
    {
        if (schema.TryGetProperty("dependentRequired", out var dependencies))
        {
            if (nodeType != DefinitionNodeType.Mapping || dependencies.ValueKind != JsonValueKind.Object)
                throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
            foreach (JsonProperty dependency in dependencies.EnumerateObject())
            {
                if (!properties.ContainsKey(dependency.Name)) throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
                Names(dependency.Value, properties);
            }
            capabilities.Add("relationship.presence");
        }
    }

    private static void RequiredSet(JsonElement assertion, Dictionary<string, DefinitionNode> properties)
    {
        Only(assertion, "required");
        Names(assertion.GetProperty("required"), properties);
    }

    private static void Names(JsonElement names, Dictionary<string, DefinitionNode> properties)
    {
        if (names.ValueKind != JsonValueKind.Array || names.GetArrayLength() is < 1 or > 1024)
            throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement name in names.EnumerateArray())
            if (!properties.ContainsKey(name.GetString()!) || !seen.Add(name.GetString()!))
                throw new DefinitionException(DefinitionDiagnosticCodes.RelationshipInvalid);
    }

    internal static void ValidateBounds(JsonElement schema, DefinitionNodeType nodeType, SortedSet<string> capabilities)
    {
        foreach ((string low, string high, DefinitionNodeType owner) in new[]
        {
            ("minLength", "maxLength", DefinitionNodeType.Text),
            ("minItems", "maxItems", DefinitionNodeType.Sequence),
            ("minProperties", "maxProperties", DefinitionNodeType.Mapping),
            ("minimum", "maximum", DefinitionNodeType.Number),
            ("exclusiveMinimum", "exclusiveMaximum", DefinitionNodeType.Number)
        })
        {
            decimal? lower = ReadBound(schema, low, owner: owner, nodeType: nodeType, capabilities);
            decimal? upper = ReadBound(schema, high, owner: owner, nodeType: nodeType, capabilities);
            if (lower > upper) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
        }
        if (schema.TryGetProperty("multipleOf", out JsonElement multiple))
        {
            if (nodeType is not (DefinitionNodeType.Number or DefinitionNodeType.WholeNumber) || multiple.GetDecimal() <= 0)
                throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            capabilities.Add("schema.multipleOf");
        }
        ValidateNumericInterval(schema);
        if (schema.TryGetProperty("uniqueItems", out JsonElement uniqueItems))
        {
            if (nodeType != DefinitionNodeType.Sequence) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            if (uniqueItems.GetBoolean()) capabilities.Add("schema.uniqueItems");
        }
    }

    private static decimal? ReadBound(JsonElement schema, string name, DefinitionNodeType owner,
        DefinitionNodeType nodeType, SortedSet<string> capabilities)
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

    private static void ValidateNumericInterval(JsonElement schema)
    {
        decimal? lowerBound = null, upperBound = null;
        bool lowerExclusive = false, upperExclusive = false;
        foreach (string name in new[] { "minimum", "exclusiveMinimum", "maximum", "exclusiveMaximum" })
        {
            if (!schema.TryGetProperty(name, out JsonElement bound)) continue;
            decimal number = bound.GetDecimal();
            if (name is "minimum" or "exclusiveMinimum")
            {
                TightenLower(number, name == "exclusiveMinimum", ref lowerBound, ref lowerExclusive);
            }
            else TightenUpper(number, name == "exclusiveMaximum", ref upperBound, ref upperExclusive);
        }
        if (lowerBound > upperBound || lowerBound.HasValue && lowerBound == upperBound && (lowerExclusive || upperExclusive))
            throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
    }

    private static void TightenLower(decimal number, bool exclusive, ref decimal? bound, ref bool boundExclusive)
    {
        if (!bound.HasValue || number > bound.Value)
        {
            bound = number;
            boundExclusive = exclusive;
        }
        else if (number == bound.Value) boundExclusive |= exclusive;
    }

    private static void TightenUpper(decimal number, bool exclusive, ref decimal? bound, ref bool boundExclusive)
    {
        if (!bound.HasValue || number < bound.Value)
        {
            bound = number;
            boundExclusive = exclusive;
        }
        else if (number == bound.Value) boundExclusive |= exclusive;
    }

    internal static void ValidateValues(JsonElement schema, DefinitionNode node, SortedSet<string> capabilities)
    {
        DefinitionNodeType nodeType = node.Type;
        if (schema.TryGetProperty("format", out JsonElement format))
        {
            if (nodeType != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            if (DefinitionFormatValidator.RequiredCapability(format.GetString()!) is { } capability)
                capabilities.Add(capability);
        }
        if (schema.TryGetProperty("enum", out var choices))
        {
            ValidateEnum(node, choices);
            capabilities.Add("schema.enum");
        }
        if (schema.TryGetProperty("const", out var constant))
        {
            if (constant.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                || !DefinitionValidator.ValueValid(node, constant)) throw new DefinitionException(DefinitionDiagnosticCodes.ConstInvalid);
            capabilities.Add("schema.const");
        }
    }

    private static void ValidateEnum(DefinitionNode node, JsonElement choices)
    {
        if (node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence || choices.GetArrayLength() is < 1 or > 256)
            throw new DefinitionException(DefinitionDiagnosticCodes.EnumInvalid);
        var values = new HashSet<string>(StringComparer.Ordinal);
        JsonValueKind? kind = null;
        foreach (JsonElement value in choices.EnumerateArray())
        {
            if (value.ValueKind == JsonValueKind.Null)
            {
                if (!node.IsNullable || !values.Add("null")) throw new DefinitionException(DefinitionDiagnosticCodes.EnumInvalid);
                continue;
            }
            kind = ValidateEnumMember(node, value, kind, values);
        }
    }

    private static JsonValueKind ValidateEnumMember(DefinitionNode node, JsonElement value,
        JsonValueKind? kind, HashSet<string> values)
    {
        JsonValueKind scalarKind = value.ValueKind == JsonValueKind.False ? JsonValueKind.True : value.ValueKind;
        if (value.ValueKind is JsonValueKind.Array or JsonValueKind.Object or JsonValueKind.Null
            || kind.HasValue && kind != scalarKind || !values.Add(value.GetRawText())
            || !DefinitionValidator.ValueValid(node, value)) throw new DefinitionException(DefinitionDiagnosticCodes.EnumInvalid);
        return scalarKind;
    }
}
