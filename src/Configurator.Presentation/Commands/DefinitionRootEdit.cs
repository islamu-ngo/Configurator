namespace Configurator.Presentation.Commands;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

/// <summary>Checks custody and document limits before a root edit can replace the accepted document.</summary>
internal readonly struct DefinitionRootEdit(DefinitionFormModel form, DefinitionPath location, JsonElement? value)
{
    internal (Dictionary<string, JsonElement> Values, DefinitionPath[] Omissions)? Propose(
        DefinitionEditingState editing, bool clearDrafts, IReadOnlyCollection<DefinitionPath> originalOmissions)
    {
        if (!CanSupply()) return null;
        var root = JsonNode.Parse(JsonSerializer.SerializeToElement(editing.Root).GetRawText())!.AsObject();
        if (location.Segments.Count == 0)
        {
            if (value is not { ValueKind: JsonValueKind.Object } mapping) return null;
            root = JsonNode.Parse(mapping.GetRawText())!.AsObject();
        }
        else if (new DefinitionContainerEdit(form, location.Segments, EditorCoordinates.Literal).Apply(root, value)
            != ContainerEditResult.Updated) return null;
        var values = DefinitionDocumentEditing.Values(root);
        DefinitionPath[] omissions = RetainedOmissions(originalOmissions, location, clearDrafts: clearDrafts, supplied: value is not null);
        try { _ = new AnswerSnapshot(form.InputRevision, values, omissions); }
        catch (DefinitionException) { return null; }
        return (values, omissions);
    }

    private bool CanSupply()
    {
        if (form.ProfileBlocks(location) ||
            !form.TryRootMetadata(location.Segments, out DefinitionFormIndex.Node metadata, out bool inheritedSecret))
            return false;
        if (value is not { } supplied || form.SessionPrivacy != DefinitionSessionPrivacy.BrowserNoSecrets) return true;
        return !DefinitionSecretPolicy.IsSecret(metadata.Schema, inheritedSecret)
            && !DefinitionSecretPolicy.ContainsSecret(metadata.Schema, supplied, inheritedSecret);
    }

    private static DefinitionPath[] RetainedOmissions(IReadOnlyCollection<DefinitionPath> omissions, DefinitionPath path,
        bool clearDrafts, bool supplied) =>
        omissions.Where(omitted => (!clearDrafts || !path.IsPrefixOf(omitted)) &&
            !(supplied && omitted.IsPrefixOf(path))).ToArray();
}
