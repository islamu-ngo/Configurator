namespace Configurator.Desktop.Tests;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Configurator.Desktop.ViewModels;
using Configurator.Presentation.Store;

[NotInParallel]
public sealed class DesktopStartupTests
{
    [Test]
    public async Task StoreStartupFaultKeepsWindowOpenAndDoesNotEscapeToDispatcher()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var failure = new InvalidOperationException("synthetic-startup-private-detail");
            var reported = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using var app = new App { ApplicationLifetime = lifetime };
            app.Initialize();
            app.OnFrameworkInitializationCompleted();
            Window window = lifetime.MainWindow ?? throw new InvalidOperationException("Startup did not create its main window.");
            var shell = (DesktopShellViewModel)window.DataContext!;
            StoreCatalogViewModel catalog = shell.Loader.StoreCatalog;
            catalog.PropertyChanged += FailWhenStoreSettles;
            shell.PropertyChanged += ObserveStatus;
            Dispatcher.UIThread.UnhandledException += ObserveEscapedFault;
            try
            {
                window.Show();
                bool contained = await reported.Task.WaitAsync(TimeSpan.FromSeconds(10));
                return (contained, retained: window.IsVisible && !catalog.IsLoading, shell.StatusDisplay);
            }
            finally
            {
                Dispatcher.UIThread.UnhandledException -= ObserveEscapedFault;
                shell.PropertyChanged -= ObserveStatus;
                catalog.PropertyChanged -= FailWhenStoreSettles;
                window.Close();
            }

            void FailWhenStoreSettles(object? sender, PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(StoreCatalogViewModel.IsLoading) && !catalog.IsLoading)
                    throw failure;
            }

            void ObserveStatus(object? sender, PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(DesktopShellViewModel.Status) && shell.Status == "startup-failed")
                    reported.TrySetResult(true);
            }

            void ObserveEscapedFault(object sender, DispatcherUnhandledExceptionEventArgs args)
            {
                if (!ReferenceEquals(args.Exception, failure)) return;
                args.Handled = true;
                reported.TrySetResult(false);
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(observed.contained).IsTrue().Because("the startup fault must not escape to the dispatcher");
        await Assert.That(observed.retained).IsTrue();
        await Assert.That(observed.StatusDisplay).DoesNotContain("synthetic-startup-private-detail");
    }
}
