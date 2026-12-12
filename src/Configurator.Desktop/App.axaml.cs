namespace Configurator.Desktop;

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Desktop.Services;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.Views;
using Configurator.Presentation.Intake;
using Configurator.Presentation.Store;
using Microsoft.Extensions.DependencyInjection;
using SukiUI;

internal sealed partial class App : Application, IDisposable
{
    private ServiceProvider? _services;
    public DesktopSukiThemeService Appearance { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Appearance = new DesktopSukiThemeService(this, Styles.OfType<SukiTheme>().Single());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new ServiceCollection();
            services.AddSingleton(Appearance);
            services.AddSingleton<IProtectedArtifactWriter, ProtectedArtifactWriter>();
            services.AddSingleton<IMessenger, WeakReferenceMessenger>();
            services.AddSingleton<IStorageDialogService>(provider =>
                new AvaloniaStorageDialogService(() => provider.GetRequiredService<MainWindow>().StorageProvider,
                    () => provider.GetRequiredService<FormWorkspaceViewModel>().Form?.Locale));
            services.AddSingleton<ISecretClipboardService>(provider =>
                new AvaloniaSecretClipboardService(() => provider.GetRequiredService<MainWindow>().Clipboard));
            services.AddSingleton<ISecretGeneratorDialogService>(provider =>
                new AvaloniaSecretGeneratorDialogService(() => provider.GetRequiredService<MainWindow>(),
                    provider.GetService<ISecretClipboardService>()));
            services.AddSingleton<IDefinitionRemoteFetcher, DefinitionRemoteFetcher>();
            services.AddSingleton<IDefinitionStoreProvider, EmbeddedDefinitionStoreProvider>();
            services.AddSingleton<DefinitionLoaderViewModel>();
            services.AddSingleton<FormWorkspaceViewModel>();
            services.AddSingleton<Func<CancellationToken, ValueTask>>(
                DesktopImportReviewViewModel.YieldDispatcherAsync);
            services.AddSingleton<ArtifactPublisherViewModel>();
            services.AddSingleton<DesktopImportReviewViewModel>();
            services.AddSingleton<DesktopShellViewModel>();
            services.AddSingleton(provider => new MainWindow
            {
                DataContext = provider.GetRequiredService<DesktopShellViewModel>()
            });
            _services = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });
            var window = _services.GetRequiredService<MainWindow>();
            desktop.MainWindow = window;
            var shell = _services.GetRequiredService<DesktopShellViewModel>();
            string[] args = desktop.Args ?? [];
            bool loadDefinition = args.Length is 1 or 2;
            if (loadDefinition)
                shell.Loader.DefinitionPath = args[0];
            if (args.Length == 2) shell.Publisher.OutputDirectory = args[1];
            window.Opened += (_, _) => { _ = LoadStartupAsync(window, shell, loadDefinition); };
            desktop.Exit += (_, _) => Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task LoadStartupAsync(MainWindow window, DesktopShellViewModel shell, bool loadDefinition)
    {
        try
        {
            await shell.Loader.LoadStoreAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (loadDefinition && ReferenceEquals(objA: window.DataContext, objB: shell))
                await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: report startup faults without exposing implementation details or changing a retired shell.
            if (ReferenceEquals(objA: window.DataContext, objB: shell))
                shell.ReportStartupFailure();
        }
    }

    public void Dispose()
    {
        _services?.Dispose();
        _services = null;
    }
}
