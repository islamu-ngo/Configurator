namespace Configurator.Desktop.ViewModels.Fields;

using System.Collections.ObjectModel;

internal sealed class ObjectFieldViewModel : FieldViewModel
{
    private readonly ObservableCollection<FieldViewModel> _visibleChildren = [];
    private bool _isExpanded;
    internal ObjectFieldViewModel(FieldProjection projection)
        : base(projection)
    {
        _isExpanded = Parent is null or RootFieldViewModel;
        VisibleChildren = new(_visibleChildren);
        Children = Array.AsReadOnly(Schema.OrderedPropertyNames
            .Select(name => FormFieldFactory.Project(FieldProjection.Property(this, Schema, name))).ToArray());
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
