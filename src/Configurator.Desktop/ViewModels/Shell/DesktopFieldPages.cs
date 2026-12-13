namespace Configurator.Desktop.ViewModels.Shell;

using System.Collections.ObjectModel;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;

/// <summary>Keeps stable collection identities for the selected page, ungrouped fields and all sections.</summary>
internal sealed class DesktopFieldPages
{
    private readonly ObservableCollection<FieldViewModel> _visibleFields = [];
    private readonly ObservableCollection<FieldViewModel> _ungroupedFields = [];
    private readonly ObservableCollection<FieldViewModel> _allSectionsFields = [];

    internal DesktopFieldPages()
    {
        VisibleFields = new(_visibleFields);
        UngroupedFields = new(_ungroupedFields);
        AllSectionsFields = new(_allSectionsFields);
    }

    internal ReadOnlyObservableCollection<FieldViewModel> VisibleFields { get; }
    internal ReadOnlyObservableCollection<FieldViewModel> UngroupedFields { get; }
    internal ReadOnlyObservableCollection<FieldViewModel> AllSectionsFields { get; }

    internal void SynchronizePage(DesktopSectionViewModel? selected, int pageIndex, int pageSize)
    {
        FieldViewModel[] page = selected?.Fields.Skip(pageIndex * pageSize).Take(pageSize).ToArray() ?? [];
        FieldProjectionCollection.Synchronize(_visibleFields, page);
        FieldViewModel[] ungrouped;
        if (selected is { HasGroups: true } section)
        {
            var grouped = section.Groups.SelectMany(group => group.Fields).ToHashSet();
            ungrouped = page.Where(field => !grouped.Contains(field)).ToArray();
        }
        else ungrouped = [];
        FieldProjectionCollection.Synchronize(_ungroupedFields, ungrouped);
    }

    internal void RefreshAllSections(IEnumerable<DesktopSectionViewModel> sections)
    {
        FieldViewModel[] flattened = sections.SelectMany(section => section.Fields).Distinct().ToArray();
        FieldProjectionCollection.Synchronize(_allSectionsFields, flattened);
    }

    internal void Clear()
    {
        _visibleFields.Clear();
        _ungroupedFields.Clear();
        _allSectionsFields.Clear();
    }
}
