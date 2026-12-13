namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;

internal sealed class DefinitionDocumentCoverageBuilder(DefinitionConfigurationContext? context, AnswerSnapshot? answers)
{
    private readonly List<DefinitionDocumentCoverage> _result = [];
    private readonly HashSet<DefinitionPath>? _selected = context?.RelevantLocations.ToHashSet();

    internal IReadOnlyList<DefinitionDocumentCoverage> Capture(DefinitionNode root)
    {
        FieldSensitivity sensitivity = DefinitionSensitivityPolicy.SensitivityOf(root);
        if (root.AdditionalProperties is not null || root.Variants.Count > 0)
        {
            DefinitionPath path = DefinitionPath.FromSegments([]);
            DefinitionNode? represented = root.Variants.Count == 0 ? root : SelectBranch(root);
            if (represented is null) _result.Add(new(path, sensitivity == FieldSensitivity.Public));
            else Visit(represented, path, sensitivity);
        }
        else
        {
            foreach ((string name, DefinitionNode node) in root.Properties)
                Visit(node, DefinitionPath.FromSegments([name]), sensitivity);
        }
        return Array.AsReadOnly(_result.ToArray());
    }

    private DefinitionNode? SelectBranch(DefinitionNode root) => answers is null ? null :
        DefinitionValidator.SelectVariant(root, JsonSerializer.SerializeToElement(answers.Values));

    private void Visit(DefinitionNode node, DefinitionPath path, FieldSensitivity inherited)
    {
        if (!IsPublicAndSelected(node, path, inherited))
        {
            _result.Add(new(path, Editable: false));
            return;
        }

        bool entirelyPublic = DefinitionSensitivityPolicy.SubtreeSensitivity(node) == FieldSensitivity.Public;
        if (entirelyPublic && (_selected is null || node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)))
            _result.Add(new(path, Editable: true));
        else if (node.Type == DefinitionNodeType.Mapping && node.Variants.Count == 0)
        {
            foreach ((string name, DefinitionNode child) in node.Properties)
                Visit(child, DefinitionPath.FromSegments([.. path.Segments, name]), FieldSensitivity.Public);
            if (node.AdditionalProperties is not null) _result.Add(new(path, Editable: false));
        }
        else _result.Add(new(path, entirelyPublic && FullySelected(path)));
    }

    private bool IsPublicAndSelected(DefinitionNode node, DefinitionPath path, FieldSensitivity inherited) =>
        inherited == FieldSensitivity.Public && DefinitionSensitivityPolicy.SensitivityOf(node) == FieldSensitivity.Public
        && (_selected is null || _selected.Contains(path));

    private bool FullySelected(DefinitionPath path) =>
        answers is not null && DefinitionDocumentEditing.TryRead(answers.Values, path, out JsonElement supplied)
        && SelectedTree(supplied, path)
        && answers.Omitted.Where(omitted => path.IsPrefixOf(omitted)).All(omitted => _selected!.Contains(omitted));

    private bool SelectedTree(JsonElement value, DefinitionPath path)
    {
        if (!_selected!.Contains(path)) return false;
        if (value.ValueKind == JsonValueKind.Object)
            return value.EnumerateObject().All(member => SelectedTree(member.Value,
                DefinitionPath.FromSegments([.. path.Segments, member.Name])));
        if (value.ValueKind == JsonValueKind.Array)
            return value.EnumerateArray().Select((item, index) => SelectedTree(item,
                DefinitionPath.FromSegments([.. path.Segments, index.ToString(System.Globalization.CultureInfo.InvariantCulture)]))).All(active => active);
        return true;
    }
}
