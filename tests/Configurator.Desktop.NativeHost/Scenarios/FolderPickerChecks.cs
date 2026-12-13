namespace Configurator.Desktop.NativeHost;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task CheckFolderPickerAsync(MainWindow window, DesktopShellViewModel shell, string directory)
    {
        _currentStep = "managed-folder-open";
        const string folderName = "synthetic-destination";
        const string title = "Synthetic folder selection";
        Directory.CreateDirectory(Path.Combine(path1: directory, path2: folderName));
        using var start = await window.StorageProvider.TryGetFolderFromPathAsync(directory)
            .ConfigureAwait(continueOnCapturedContext: true) ?? throw new QualificationException("picker-start-unavailable");
        int previous = shell.AppearanceIndex;
        try
        {
            shell.AppearanceIndex = 2;
            var opened = new TaskCompletionSource<Window>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var subscription = Window.WindowOpenedEvent.AddClassHandler<Window>((candidate, _) =>
            {
                if (candidate.Title == title) opened.TrySetResult(candidate);
            });
            Task<IReadOnlyList<IStorageFolder>> selection = window.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = start });
            Window picker = await opened.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            _currentStep = "managed-folder-row";
            try
            {
                TextBlock row = await VisibleRowAsync(picker, folderName).ConfigureAwait(continueOnCapturedContext: true);
                Require(row.Foreground is ISolidColorBrush ink && picker.Background is ISolidColorBrush surface &&
                    Readable(text: ink.Color, background: surface.Color), "picker-row-contrast");
            }
            finally
            {
                _currentStep = "managed-folder-dismiss";
                picker.Close();
                var result = await selection.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                foreach (var item in result) item.Dispose();
                Require(result.Count == 0, "picker-close-selected-folder");
            }
        }
        finally { shell.AppearanceIndex = previous; }
    }

    private static async Task<TextBlock> VisibleRowAsync(Window picker, string name)
    {
        var visible = new TaskCompletionSource<TextBlock>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe(object? sender, EventArgs args)
        {
            var row = picker.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(text =>
                text.IsEffectivelyVisible && text.Bounds.Width > 0 && text.Text == name);
            if (row is not null) visible.TrySetResult(row);
        }

        picker.LayoutUpdated += Observe;
        try
        {
            Observe(picker, EventArgs.Empty);
            return await visible.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { picker.LayoutUpdated -= Observe; }
    }

    private static bool Readable(Color text, Color background)
    {
        static double Linear(byte value)
        {
            double channel = value / 255d;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow(x: (channel + 0.055) / 1.055, y: 2.4);
        }
        static double Luminance(Color color) =>
            0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        double ink = Luminance(text), surface = Luminance(background);
        return (Math.Max(val1: ink, val2: surface) + 0.05) / (Math.Min(val1: ink, val2: surface) + 0.05) >= 4.5;
    }
}
