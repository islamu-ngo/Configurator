namespace Configurator.Core.Profiles;

using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Compares admitted schemas, using schema coordinates rather than answer paths for collections.</summary>
public static class DefinitionSchemaDiff
{
    public static IReadOnlyList<DefinitionSchemaDelta> Compare(Definition source, Definition target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (source.FamilyId != target.FamilyId) throw new DefinitionException(DefinitionDiagnosticCodes.FamilyMismatch);
        _ = new DefinitionRegistry([source, target]);
        var changes = new List<DefinitionSchemaDelta>();
        Visit(before: source.Preparation.Configuration, after: target.Preparation.Configuration, "/configuration", changes);
        return Array.AsReadOnly(changes.OrderBy(change => change.SchemaPath, StringComparer.Ordinal)
            .ThenBy(change => change.Kind).ToArray());
    }

    private static void Visit(DefinitionNode before, DefinitionNode after, string path, List<DefinitionSchemaDelta> changes)
    {
        if (before.Type != after.Type || before.IsNullable != after.IsNullable)
            changes.Add(new(path, DefinitionSchemaChange.Type));
        if (!before.Required.SequenceEqual(after.Required, StringComparer.Ordinal))
            changes.Add(new(path, DefinitionSchemaChange.Required));
        if (DefinitionSensitivityPolicy.SensitivityOf(before) != DefinitionSensitivityPolicy.SensitivityOf(after))
            changes.Add(new(path, DefinitionSchemaChange.Sensitivity));
        CompareConstraints(before: before.Keywords, after: after.Keywords, path, changes);
        CompareExtensions(before: Extension(before), after: Extension(after), path, changes);
        CompareProperties(before: before, after: after, path, changes);
        CompareCollection(before: before.Items, after: after.Items, path + "/items", changes);
        CompareCollection(before: before.AdditionalProperties, after: after.AdditionalProperties, path + "/additionalProperties", changes);
        if (before.Variants.Count != after.Variants.Count) changes.Add(new(path, DefinitionSchemaChange.Variant));
        for (int index = 0; index < Math.Min(val1: before.Variants.Count, val2: after.Variants.Count); index++)
            Visit(before: before.Variants[index], after: after.Variants[index],
                path + "/oneOf/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), changes);
    }

    private static void CompareProperties(DefinitionNode before, DefinitionNode after, string path,
        List<DefinitionSchemaDelta> changes)
    {
        foreach (string name in before.Properties.Keys.Union(after.Properties.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            string childPath = path + "/properties/" + Escape(name);
            if (!before.Properties.TryGetValue(name, out DefinitionNode? left))
                changes.Add(new(childPath, after.Required.Contains(name, StringComparer.Ordinal)
                    ? DefinitionSchemaChange.AddedRequired : DefinitionSchemaChange.AddedOptional));
            else if (!after.Properties.TryGetValue(name, out DefinitionNode? right))
                changes.Add(new(childPath, DefinitionSchemaChange.Removed));
            else Visit(before: left, after: right, childPath, changes);
        }
    }

    private static void CompareCollection(DefinitionNode? before, DefinitionNode? after, string path,
        List<DefinitionSchemaDelta> changes)
    {
        if (before is null || after is null)
        {
            if (before != after) changes.Add(new(path, DefinitionSchemaChange.Collection));
        }
        else Visit(before: before, after: after, path, changes);
    }

    private static void CompareConstraints(JsonElement before, JsonElement after, string path, List<DefinitionSchemaDelta> changes)
    {
        Check(["minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "minLength", "maxLength",
            "minItems", "maxItems", "minProperties", "maxProperties"], DefinitionSchemaChange.Range);
        Check(["enum", "const"], DefinitionSchemaChange.Choice);
        Check(["if", "then", "else"], DefinitionSchemaChange.Activation);
        Check(["format", "uniqueItems", "dependentRequired", "readOnly", "writeOnly"], DefinitionSchemaChange.OtherConstraint);

        void Check(string[] keywords, DefinitionSchemaChange kind)
        {
            if (keywords.Any(keyword => !Same(left: before, right: after, keyword))) changes.Add(new(path, kind));
        }
    }

    private static void CompareExtensions(JsonElement before, JsonElement after, string path, List<DefinitionSchemaDelta> changes)
    {
        foreach (string keyword in new[] { "notBlank", "readOnly", "acquisition", "initialValue", "suggestedFrom" })
            if (!Same(left: before, right: after, keyword)) Add(DefinitionSchemaChange.OtherConstraint);
        foreach (string keyword in new[] { "applicableWhen", "requiredWhen" })
            if (!Same(left: before, right: after, keyword)) Add(DefinitionSchemaChange.Activation);
        if (!Same(left: before, right: after, "secret")) Add(DefinitionSchemaChange.SecretPolicy);
        if (!Same(left: before, right: after, "uniqueBy")) Add(DefinitionSchemaChange.Collection);

        void Add(DefinitionSchemaChange kind)
        {
            var delta = new DefinitionSchemaDelta(path, kind);
            if (!changes.Contains(delta)) changes.Add(delta);
        }
    }

    internal static string Escape(string value) => value.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
        .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);

    internal static JsonElement Extension(DefinitionNode node) =>
        node.Keywords.TryGetProperty("x-configurator", out JsonElement extension) ? extension : default;

    internal static bool Same(JsonElement left, JsonElement right, string keyword)
    {
        bool hasLeft = left.ValueKind == JsonValueKind.Object && left.TryGetProperty(keyword, out _);
        bool hasRight = right.ValueKind == JsonValueKind.Object && right.TryGetProperty(keyword, out _);
        return hasLeft == hasRight && (!hasLeft || JsonElement.DeepEquals(element1: left.GetProperty(keyword), element2: right.GetProperty(keyword)));
    }
}
