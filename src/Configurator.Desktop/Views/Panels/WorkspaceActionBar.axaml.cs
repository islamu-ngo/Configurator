namespace Configurator.Desktop.Views.Panels;

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

internal sealed partial class WorkspaceActionBar : UserControl
{
    public WorkspaceActionBar() => AvaloniaXamlLoader.Load(this);

    private void OnStatusScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is ScrollViewer details && ReferenceEquals(objA: e.Source, objB: details))
            details.IsTabStop = details.ScrollBarMaximum.Y > 0;
    }
}
