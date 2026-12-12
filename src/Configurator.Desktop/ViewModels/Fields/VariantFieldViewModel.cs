namespace Configurator.Desktop.ViewModels.Fields;

using System.Collections.ObjectModel;
using System.Text.Json;
using Configurator.Core.Definitions;

internal sealed class VariantFieldViewModel : FieldViewModel
{
    private readonly ObservableCollection<FieldViewModel> _children = [];
    private DefinitionNode? _branch;
    private VariantChoice? _selectedChoice;
    private bool _loading;
    private readonly ObservableCollection<FieldViewModel> _visibleChildren = [];
    private bool _isExpanded;

    internal VariantFieldViewModel(FieldProjection projection)
        : base(projection)
    {
        _isExpanded = Parent is null or RootFieldViewModel;
        VisibleChildren = new(_visibleChildren);
        Children = new(_children);
        Choices = Array.AsReadOnly(Schema.Variants.Select((_, index) => new VariantChoice(index)).ToArray());
    }

    public ReadOnlyObservableCollection<FieldViewModel> Children { get; }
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
    public IReadOnlyList<VariantChoice> Choices { get; }
    public VariantChoice? SelectedChoice
    {
        get => _selectedChoice;
        set
        {
            if (IsDisposed || !CanEdit || _loading) return;
            if (value is null) Form.SetValue(FullPath(), null);
            else Form.SelectVariant(FullPath(), value.Index);
        }
    }

    internal override void Load(JsonElement? value)
    {
        _loading = true;
        try
        {
            DefinitionNode? branch = value is { } supplied ? DefinitionValidator.SelectVariant(Schema, supplied) : null;
            if (!ReferenceEquals(objA: branch, objB: _branch))
            {
                foreach (FieldViewModel child in _children) child.Dispose();
                _children.Clear();
                _branch = branch;
                if (branch is not null)
                    foreach (string name in branch.Properties.Keys)
                        _children.Add(CreateChild(branch, name));
            }
            for (int index = 0; index < Choices.Count; index++)
                Choices[index].UpdateTitle(Form.GetVariantTitle(FullPath(), index)!);
            SetProperty(ref _selectedChoice, branch is null ? null :
                Choices.Single(choice => ReferenceEquals(objA: Schema.Variants[choice.Index], objB: branch)), nameof(SelectedChoice));
            base.Load(value);
            RefreshChildren();
        }
        finally { _loading = false; }
    }

    private void RefreshChildren() =>
        FieldProjectionCollection.Synchronize(_visibleChildren, IsExpanded ? Children.ToArray() : []);
    public override void RequestFocus()
    {
        IsExpanded = true;
        if (Children.Any(child => child.IsVisible && child.HasError)) base.RequestFocus();
        else SignalFocus();
    }
    private FieldViewModel CreateChild(DefinitionNode branch, string name)
    {
        var child = FormFieldFactory.Project(FieldProjection.Property(this, branch, name));
        child.AdoptRoot(Root);
        return child;
    }

    public override void Dispose()
    {
        if (IsDisposed) return;
        _visibleChildren.Clear();
        base.Dispose();
        _children.Clear();
        _branch = null;
        SetProperty(ref _selectedChoice, null, nameof(SelectedChoice));
    }

}
