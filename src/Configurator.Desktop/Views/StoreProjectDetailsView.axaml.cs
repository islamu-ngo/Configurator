namespace Configurator.Desktop.Views;

using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Configurator.Desktop.Resources;
using Configurator.Presentation.Store;

internal sealed record StoreProjectDetailsContent(
    StoreProjectCardViewModel Card,
    DesktopStrings Strings,
    ICommand CloseCommand,
    ICommand InspectCommand,
    ICommand ConfigureCommand);

internal sealed partial class StoreProjectDetailsView : UserControl
{
    public StoreProjectDetailsView() => AvaloniaXamlLoader.Load(this);
}
