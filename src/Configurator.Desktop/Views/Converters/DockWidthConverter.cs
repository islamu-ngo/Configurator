namespace Configurator.Desktop.Views.Converters;

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;

/// <summary>Only a pixel width from the inline splitter updates the remembered dock size.</summary>
internal sealed class DockWidthConverter : IValueConverter
{
    public static DockWidthConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double pixels ? new GridLength(pixels, GridUnitType.Pixel) : GridLength.Auto;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is GridLength { IsAbsolute: true } width ? width.Value : null;
}
