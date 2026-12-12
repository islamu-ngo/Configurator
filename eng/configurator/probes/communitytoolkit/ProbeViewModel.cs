namespace Configurator.DependencyProbes.CommunityToolkit;

using global::CommunityToolkit.Mvvm.ComponentModel;
using global::CommunityToolkit.Mvvm.Input;

internal sealed partial class ProbeViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isReady;

    [RelayCommand]
    private void ToggleReady() => IsReady = !IsReady;

    private static int Main()
    {
        var model = new ProbeViewModel();
        var changes = new List<string?>();
        model.PropertyChanged += (_, change) => changes.Add(change.PropertyName);
        model.ToggleReadyCommand.Execute(null);
        return model.IsReady && changes is [nameof(IsReady)] ? 0 : 1;
    }
}
