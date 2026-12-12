namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components.Web.Virtualization;

/// <summary>Maps visible rows to the subset requiring recursive mounting or a virtualized slice.</summary>
internal sealed class ConfigurationSectionFieldsView
{
    internal static ConfigurationSectionFieldsView Empty { get; } = new([], planOnlyComplex: false);

    internal ConfigurationSectionFieldsView(IReadOnlyList<FieldState> fields, bool planOnlyComplex)
    {
        Active = fields.Where(state => state.IsActive).ToArray();
        Planned = planOnlyComplex ? Active.Where(state => IsComplexField(state.Definition.Node)).ToArray() : Active;
        Indices = Planned.Select((state, index) => (state.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index);
    }

    internal FieldState[] Active { get; }
    internal FieldState[] Planned { get; }
    internal IReadOnlyDictionary<DefinitionFieldId, int> Indices { get; }

    internal bool SameFields(ConfigurationSectionFieldsView previous) =>
        previous.Active.Select(item => item.Id).SequenceEqual(Active.Select(item => item.Id));

    internal bool HasComplexField => Active.Any(state => IsComplexField(state.Definition.Node));

    internal static bool IsComplexField(DefinitionNode schema) =>
        schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence || schema.Variants.Count > 0;

    internal static int ResolvePinnedFocusIndex(FieldState[] items, string? focusField)
    {
        if (!DefinitionFieldId.TryParse(focusField, out var id)) return -1;
        for (int index = 0; index < items.Length; index++)
            if (items[index].Id == id)
                return index;
        return -1;
    }

    internal static ValueTask<ItemsProviderResult<FieldState>> ProvideSlice(
        FieldState[] slice, ItemsProviderRequest request)
    {
        int start = Math.Clamp(value: request.StartIndex, min: 0, max: slice.Length);
        int count = Math.Clamp(value: request.Count, min: 0, max: slice.Length - start);
        FieldState[] page = count == 0 ? [] : slice[start..(start + count)];
        return ValueTask.FromResult(new ItemsProviderResult<FieldState>(page, slice.Length));
    }
}
