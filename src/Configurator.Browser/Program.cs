using Configurator.Browser;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

// Keep answers local and support offline work; hosting rationale: docs/internal/LAUNCH_CONTRACT.md.
WebAssemblyHostBuilder builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddBrowserWorkspace();
WebAssemblyHost host = builder.Build();
await host.Services.InitializeBrowserWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true);
await host.RunAsync().ConfigureAwait(continueOnCapturedContext: true);
