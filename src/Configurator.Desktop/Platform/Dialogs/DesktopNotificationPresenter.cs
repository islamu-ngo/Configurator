namespace Configurator.Desktop.Platform.Dialogs;

using Avalonia.Threading;
using Configurator.Desktop.Resources;
using SukiUI.Controls;
using SukiUI.Toasts;

internal enum DesktopNotification
{
    DefinitionLoaded,
    ValidationPassed,
    ComparisonReady
}

/// <summary>Shows fixed, non-authoritative status alongside the workspace.</summary>
internal sealed class DesktopNotificationPresenter : IDisposable
{
    private const byte MaximumVisible = 3;
    private readonly SukiToastManager _manager = new();
    private bool _disposed;

    public DesktopNotificationPresenter(SukiWindow window) =>
        window.Hosts.Add(new SukiToastHost { Manager = _manager, MaxToasts = MaximumVisible });

    public bool Show(DesktopNotification outcome, DesktopStrings strings)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_disposed) return false;
        string? key = outcome switch
        {
            DesktopNotification.DefinitionLoaded => "StatusCodeDefinitionLoaded",
            DesktopNotification.ValidationPassed => "StatusCodeValidationReady",
            DesktopNotification.ComparisonReady => "StatusCodeImportComparisonReady",
            _ => null
        };
        if (key is null) return false;

        _manager.EnsureMaximum(MaximumVisible - 1);
        _manager.CreateSimpleInfoToast().WithTitle(strings.Read(key))
            .Dismiss().After(TimeSpan.FromSeconds(4)).Queue();
        return true;
    }

    public void Clear()
    {
        if (!_disposed) _manager.DismissAll();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Clear();
        _disposed = true;
        _manager.Dispose();
    }
}
