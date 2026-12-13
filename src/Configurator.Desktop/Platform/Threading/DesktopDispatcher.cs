namespace Configurator.Desktop.Platform.Threading;

using Avalonia.Threading;

internal static class DesktopDispatcher
{
    internal static void Deliver(Action update)
    {
        if (Dispatcher.UIThread.CheckAccess()) update();
        else Dispatcher.UIThread.Post(update);
    }

    internal static async ValueTask YieldDispatcherAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.NativeImportComparisonProbe.Checkpoint?.Invoke();
#endif
        await Dispatcher.Yield(DispatcherPriority.Background);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.NativeImportComparisonProbe.Checkpoint?.Invoke();
#endif
        cancellationToken.ThrowIfCancellationRequested();
    }
}
