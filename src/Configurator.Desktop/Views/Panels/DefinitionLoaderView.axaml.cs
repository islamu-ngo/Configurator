namespace Configurator.Desktop.Views.Panels;

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

internal sealed partial class DefinitionLoaderView : UserControl
{
    public DefinitionLoaderView() => AvaloniaXamlLoader.Load(this);
}
