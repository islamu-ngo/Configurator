namespace Configurator.Desktop.Views.Dialogs;

using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Configurator.Desktop.Resources;
using Configurator.Presentation.Store;

internal sealed record StoreProjectDetailsContent
{
    public required StoreProjectCardViewModel Card { get; init; }
    public required DesktopStrings Strings { get; init; }
    public required ICommand CloseCommand { get; init; }
    public required ICommand InspectCommand { get; init; }
    public required ICommand ConfigureCommand { get; init; }
}

internal sealed partial class StoreProjectDetailsView : UserControl
{
    public StoreProjectDetailsView() => AvaloniaXamlLoader.Load(this);
}
