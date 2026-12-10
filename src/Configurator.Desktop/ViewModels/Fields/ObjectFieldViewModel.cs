namespace Configurator.Desktop.ViewModels.Fields;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;

public sealed class ObjectFieldViewModel : FieldViewModel
{
    private readonly ObservableCollection<FieldViewModel> _visibleChildren = [];
    private bool _isExpanded;
    internal ObjectFieldViewModel(DefinitionNode schema, string name, bool required,
        FieldViewModel? parent, bool listItem, bool inheritedMasking = false)
        : base(schema, name, required, parent, listItem, inheritedMasking)
    {
        _isExpanded = parent is null or RootFieldViewModel;
        VisibleChildren = new(_visibleChildren);
        Children = Array.AsReadOnly(schema.OrderedPropertyNames
            .Select(name => FormFieldFactory.Project(schema.Properties[name], name,
                schema.Required.Contains(name, StringComparer.Ordinal), this, listItem: false)).ToArray());
    }
    public IReadOnlyList<FieldViewModel> Children { get; }
    public ReadOnlyObservableCollection<FieldViewModel> VisibleChildren { get; }
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!IsDisposed && SetProperty(ref _isExpanded, value)) RefreshChildren();
        }
    }
    internal override IEnumerable<FieldViewModel> Descendants => Children;
    protected override void OnRefreshed() => RefreshChildren();
    private void RefreshChildren() =>
        FieldProjectionCollection.Synchronize(_visibleChildren, IsExpanded ? Children.ToArray() : []);
    public override void Dispose()
    {
        if (IsDisposed) return;
        _visibleChildren.Clear();
        base.Dispose();
    }
}
