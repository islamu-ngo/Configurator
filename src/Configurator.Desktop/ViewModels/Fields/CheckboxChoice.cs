namespace Configurator.Desktop.ViewModels.Fields;

using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Configurator.Core.Definitions;

internal sealed class CheckboxChoice : ObservableObject
{
    private readonly Action<CheckboxChoice, bool> _update;
    private bool _selected;

    internal CheckboxChoice(DefinitionChoice choice, Action<CheckboxChoice, bool> update)
    {
        Value = choice.Value;
        Label = choice.DisplayLabel;
        Explanation = choice.Explanation;
        _update = update;
    }

    internal JsonElement Value { get; }
    public string Label { get; }
    public string? Explanation { get; }
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (value != _selected)
            {
                _update(this, value);
                OnPropertyChanged(nameof(IsSelected));
            }
        }
    }

    internal void Sync(bool selected) => SetProperty(ref _selected, selected, nameof(IsSelected));
}
