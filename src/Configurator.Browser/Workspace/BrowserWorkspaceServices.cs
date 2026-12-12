namespace Configurator.Browser;

using Configurator.Browser.Services.Accessibility;
using Configurator.Browser.Services.Docking;
using Configurator.Presentation.Store;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

public static class BrowserWorkspaceServices
{
    public static IServiceCollection AddBrowserWorkspace(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddBrowserWorkspace(BrowserDefinitionRegistry.LoadBundled());
    }

    internal static IServiceCollection AddBrowserWorkspace(this IServiceCollection services, BrowserDefinitionRegistry registry)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(registry);
        services.AddScoped<BrowserOfflinePolicy>();
        services.AddScoped<AppearanceThemeService>();
        services.AddScoped<AccessibilityFocusService>();
        services.AddScoped<AccessibilityAnnouncerService>();
        services.AddScoped<DockLayoutState>();
        services.AddScoped<IDockPanelRegistry>(provider => provider.GetRequiredService<DockLayoutState>());
        services.AddScoped<IDockLayoutPersistence, LocalStorageDockLayoutPersistence>();
        services.AddScoped<BrowserNavigationState>();
        services.AddScoped<WorkspaceSearchState>();
        services.AddSingleton<IDefinitionStoreProvider, EmbeddedDefinitionStoreProvider>();
        services.AddScoped<DefinitionStoreCatalog>();
        services.AddMudServices(config =>
        {
            config.ResizeOptions.NotifyOnBreakpointOnly = false;
            config.ResizeOptions.ReportRate = 100;
        });
        return services;
    }

    /// <summary>Establish offline policy before the first workspace can collect answers.</summary>
    public static ValueTask InitializeBrowserWorkspaceAsync(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetRequiredService<BrowserOfflinePolicy>().InitializeAsync();
    }
}
