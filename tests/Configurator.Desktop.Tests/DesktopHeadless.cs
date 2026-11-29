namespace Configurator.Desktop.Tests;

using Avalonia.Headless;

internal static class DesktopHeadless
{
    // SukiUI shares geometry across applications. Keep it on one UI thread
    // while Avalonia creates a fresh application for each dispatch.
    internal static HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(
        typeof(DesktopApplicationTests), AvaloniaTestIsolationLevel.PerTest);
}
