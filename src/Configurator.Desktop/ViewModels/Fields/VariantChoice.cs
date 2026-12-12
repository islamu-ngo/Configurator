namespace Configurator.Desktop.ViewModels.Fields;

using CommunityToolkit.Mvvm.ComponentModel;

internal sealed class VariantChoice : ObservableObject
{
    private string _title = "";
    internal VariantChoice(int index) => Index = index;
    public int Index { get; }
    public string Title => _title;
    internal void UpdateTitle(string title) => SetProperty(ref _title, newValue: title, propertyName: nameof(Title));
}
