namespace Configurator.Presentation.Commands;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Finds old branch tokens while the original document still owns their editor identities.</summary>
internal readonly struct DefinitionBranchChanges(DefinitionFormModel form)
{
    internal List<string> Retired(IReadOnlyDictionary<string, JsonElement> original,
        IReadOnlyDictionary<string, JsonElement> replacement)
    {
        var retired = new List<string>();
        Visit(form.Definition.Configuration, before: JsonSerializer.SerializeToElement(original),
            after: JsonSerializer.SerializeToElement(replacement), [], retired);
        return retired;
    }

    private void Visit(DefinitionNode schema, JsonElement? before, JsonElement? after, string[] path, List<string> retired)
    {
        if (schema.Variants.Count > 0)
        {
            if (RetainedBranch(schema, before: before, after: after, path, retired) is not { } branch) return;
            schema = branch;
        }
        if (before is { ValueKind: JsonValueKind.Object } mapping)
            VisitProperties(schema, mapping, after, path, retired);
        else if (before is { ValueKind: JsonValueKind.Array } rows && schema.Items is { } item)
            for (int index = 0; index < rows.GetArrayLength(); index++)
                Visit(item, before: rows[index], after: after is { ValueKind: JsonValueKind.Array } next && index < next.GetArrayLength()
                    ? next[index] : null, [.. path, index.ToString(CultureInfo.InvariantCulture)], retired);
    }

    private DefinitionNode? RetainedBranch(DefinitionNode schema, JsonElement? before, JsonElement? after,
        string[] path, List<string> retired)
    {
        DefinitionNode? old = before is { } previous ? DefinitionValidator.SelectVariant(schema, previous) : null;
        DefinitionNode? next = after is { } current ? DefinitionValidator.SelectVariant(schema, current) : null;
        if (ReferenceEquals(objA: old, objB: next)) return old;
        if (old is not null && form.TryRootMetadata(path, out _, out _)) retired.Add(form.RootEditorIdentity(path));
        return null;
    }

    private void VisitProperties(DefinitionNode schema, JsonElement mapping, JsonElement? after, string[] path,
        List<string> retired)
    {
        foreach (JsonProperty property in mapping.EnumerateObject())
        {
            DefinitionNode? child = schema.Properties.GetValueOrDefault(property.Name) ?? schema.AdditionalProperties;
            if (child is null) continue;
            Visit(child, before: property.Value, after: after is { ValueKind: JsonValueKind.Object } next &&
                next.TryGetProperty(property.Name, out JsonElement value) ? value : null, [.. path, property.Name], retired);
        }
    }
}
