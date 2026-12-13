namespace Configurator.Desktop.Contracts;

using System.ComponentModel;

internal interface IDesktopAppearance : INotifyPropertyChanged
{
    int AppearanceIndex { get; set; }
    int AccentIndex { get; set; }
}
