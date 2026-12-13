namespace Configurator.Presentation;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

/// <summary>Secret custody is explicitly enabled for each browser workspace; native forms remain complete.</summary>
public enum DefinitionSessionPrivacy
{
    NativeComplete,
    BrowserNoSecrets,
    BrowserSecretsEnabled
}

internal static class DefinitionSecretPolicy
{
    /// <summary>Whether the schema or any static descendant, including every variant branch, is non-public.</summary>
    internal static bool IsProtected(DefinitionNode schema) =>
        DefinitionSensitivityPolicy.SensitivityOf(schema) != FieldSensitivity.Public ||
        schema.Properties.Values.Concat(schema.Variants)
            .Concat(schema.Items is null ? [] : new[] { schema.Items })
            .Concat(schema.AdditionalProperties is null ? [] : new[] { schema.AdditionalProperties })
            .Any(IsProtected);

    /// <summary>Whether the node itself declares a non-public sensitivity; undeclared nodes default to sensitive.</summary>
    internal static bool DeclaresProtected(DefinitionNode schema) =>
        DefinitionSensitivityPolicy.SensitivityOf(schema) != FieldSensitivity.Public;

    /// <summary>
    /// Prunes every declared non-public subtree of a public value in place and keeps public members.
    /// Returns <see langword="true"/> when the whole value must be removed instead: the node is declared non-public,
    /// its shape does not match a protected schema, a selected branch or list row is protected as a whole, or no
    /// branch matches while any branch is protected. Whole-list removal keeps row positions from shifting.
    /// </summary>
    internal static bool RemoveProtected(DefinitionNode schema, JsonNode? node)
    {
        if (DeclaresProtected(schema)) return true;
        if (node is null) return false;
        if (schema.Variants.Count > 0)
            return DefinitionValidator.SelectVariant(schema, JsonSerializer.SerializeToElement(node)) is { } branch
                ? RemoveProtected(branch, node) : IsProtected(schema);
        return RemoveProtectedChildren(schema, node);
    }

    private static bool RemoveProtectedChildren(DefinitionNode schema, JsonNode node)
    {
        switch (node)
        {
            case JsonArray rows when schema.Items is { } items:
                return rows.Any(row => RemoveProtected(items, row));
            case JsonObject mapping when schema.Type == DefinitionNodeType.Mapping:
                RemoveProtectedMembers(schema, mapping);
                return false;
            case JsonArray or JsonObject:
                return IsProtected(schema);
            default:
                return schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence && IsProtected(schema);
        }
    }

    private static void RemoveProtectedMembers(DefinitionNode schema, JsonObject mapping)
    {
        foreach (string name in mapping.Select(property => property.Key).ToArray())
            if ((schema.Properties.GetValueOrDefault(name) ?? schema.AdditionalProperties) is not { } declared ||
                RemoveProtected(declared, mapping[name]))
                mapping.Remove(name);
    }

    internal static bool IsSecret(DefinitionNode schema, bool inherited = false) => inherited ||
        DefinitionSensitivityPolicy.SensitivityOf(schema) == FieldSensitivity.Secret;

    internal static bool ContainsSecret(DefinitionNode schema, JsonElement value, bool inherited = false)
    {
        if (IsSecret(schema, inherited)) return true;
        if (schema.Variants.Count > 0)
            return DefinitionValidator.SelectVariant(schema, value) is { } branch
                ? ContainsSecret(branch, value)
                : schema.Variants.Any(variant => ContainsSecret(variant, value));
        if (value.ValueKind == JsonValueKind.Array && schema.Items is { } items)
            return value.EnumerateArray().Any(item => ContainsSecret(items, item));
        return value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Any(property =>
            (schema.Properties.TryGetValue(property.Name, out DefinitionNode? child)
                ? child : schema.AdditionalProperties) is { } declared && ContainsSecret(declared, property.Value));
    }

    internal static JsonNode? RemoveSecrets(DefinitionNode schema, JsonNode? node, bool inherited = false)
    {
        if (IsSecret(schema, inherited)) return null;
        if (schema.Variants.Count > 0 && node is not null)
            return RemoveVariantSecrets(schema, node);
        if (node is JsonArray rows && schema.Items is { } items)
        {
            for (int index = 0; index < rows.Count; index++)
            {
                JsonNode? current = rows[index];
                JsonNode? retained = RemoveSecrets(items, current);
                if (!ReferenceEquals(objA: retained, objB: current)) rows[index] = retained;
            }
        }
        else if (node is JsonObject mapping)
            RemoveSecretMembers(schema, mapping);
        return node;
    }

    private static JsonNode? RemoveVariantSecrets(DefinitionNode schema, JsonNode node)
    {
        JsonElement value = JsonSerializer.SerializeToElement(node);
        if (DefinitionValidator.SelectVariant(schema, value) is not { } branch)
        {
            JsonNode? retained = node;
            foreach (DefinitionNode variant in schema.Variants)
                retained = RemoveSecrets(variant, retained);
            return retained;
        }

        JsonNode? selected = RemoveSecrets(branch, node);
        if (selected is JsonObject mapping)
            foreach (DefinitionNode other in schema.Variants)
                if (!ReferenceEquals(objA: other, objB: branch))
                    RemoveSecretMembers(other, mapping, branch);
        return selected;
    }

    // Only explicit members unique to an inactive branch can contribute additional secrets.
    private static void RemoveSecretMembers(DefinitionNode schema, JsonObject mapping, DefinitionNode? active = null)
    {
        foreach (string name in mapping.Select(property => property.Key).ToArray())
        {
            if (active?.Properties.ContainsKey(name) == true) continue;
            if (!schema.Properties.TryGetValue(name, out DefinitionNode? child) && active is null)
                child = schema.AdditionalProperties;
            if (child is not null && (IsSecret(child) || mapping[name] is { } value && RemoveSecrets(child, value) is null))
                mapping.Remove(name);
        }
    }
}
