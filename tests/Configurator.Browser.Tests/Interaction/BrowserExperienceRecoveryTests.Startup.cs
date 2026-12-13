namespace Configurator.Browser.Tests;

using Bunit;
using Configurator.Browser.Pages;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserExperienceRecoveryTests
{
    [Test]
    public async Task DistinctPhasesDistinguishAdmissionStartupMountingAndPrivateOperations()
    {
        Definition definition = CreateRecoveryDefinition();
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var pwa = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        pwa.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = true });
        pwa.Setup<string[]>("retainedDigests").SetResult([]);
        var sourceModule = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        var pendingFetch = sourceModule.Setup<byte[]>("fetchDefinition", _ => true);

        context.Services.GetRequiredService<NavigationManager>()
            .NavigateTo("open#src=https%3A%2F%2Fpublisher.example%2Fapp.json");

        // 1. Definition admission in-flight: distinct phase + cancel button keeping source URL intact.
        var openPage = context.Render<Open>();
        await Assert.That(openPage.Find("[data-workspace-phase='definition-admission']").GetAttribute("data-admission-state"))
            .IsEqualTo("loading");
        await Assert.That(openPage.FindAll("[data-startup-state], [data-configuration-mount]")).IsEmpty();
        await openPage.Find("[data-action='cancel-source-load']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(openPage.Find("[data-workspace-phase='definition-admission']").GetAttribute("data-admission-state"))
            .IsEqualTo("cancelled");
        await Assert.That(openPage.Find("#source-url").GetAttribute("value"))
            .IsEqualTo("https://publisher.example/app.json");
        await Assert.That(openPage.FindAll("[data-action='retry-source'], [data-action='choose-local-source']")).Count().IsEqualTo(2);

        // 2. Public app startup & custody gate: distinct from admission and mounting; cancel returns to BeforeEntry.
        var startupContext = BrowserFixture.Context();
        await using var startupContextLifetime = startupContext.ConfigureAwait(continueOnCapturedContext: true);
        var startupAndMount = new RecoveryJsBoundary(startupContext.JSInterop.JSRuntime);
        await using var startupLifetime = startupAndMount.ConfigureAwait(continueOnCapturedContext: true);
        startupAndMount.HoldBeginWorkspace = true;
        startupContext.Services.AddSingleton<IJSRuntime>(startupAndMount);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(startupAndMount);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        startupContext.Services.AddSingleton(policy);

        var editor = startupContext.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, definition));

        await startupAndMount.StartupRenderEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[data-workspace-phase='app-startup']").GetAttribute("data-startup-state"))
            .IsEqualTo("preparing");
        await Assert.That(editor.FindAll("[data-configuration-mount], [data-field]")).IsEmpty();
        await editor.Find("[data-action='cancel-startup']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await startupAndMount.ReleaseStartupFrameAsync(editor).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[data-workspace-phase='app-startup']").GetAttribute("data-startup-state"))
            .IsEqualTo("before-entry");
        await Assert.That(policy.IsWorkspaceActive).IsFalse();

        // 3. Ready workspace while incremental mounting is still pending: mount status distinct from private operations.
        startupAndMount.HoldBeginWorkspace = false;
        await editor.Find("[data-action='start-workspace']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await editor.InvokeAsync(() => startupAndMount.ReleaseMountStep()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(editor.Find(".configuration-editor").GetAttribute("data-workspace-phase")).IsEqualTo("ready");
        await Assert.That(editor.Find("[data-configuration-mount]").GetAttribute("data-mount-state")).IsEqualTo("pending");
        await Assert.That(editor.Find("[role='status'][data-mount-status='pending']").TextContent).IsNotEmpty();
        await Assert.That(editor.Find("[data-workspace-phase='private-workspace']")).IsNotNull();

        await startupAndMount.DrainAllMountsAsync(editor).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[data-configuration-mount]").GetAttribute("data-mount-state")).IsEqualTo("complete");
        await Assert.That(editor.FindAll("[data-mount-status='pending']")).IsEmpty();
    }

    [Test]
    public async Task OfflineFailedStartupExplainsPreservedStateWithoutRawExceptionsAndRecoversOnRetry()
    {
        Definition definition = CreateRecoveryDefinition();
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var js = new RecoveryJsBoundary(context.JSInterop.JSRuntime)
        {
            OfflineState = new() { AppPrepared = false, OfflineReady = false, Online = false },
            AcceptWorkspace = false
        };
        await using var jsLifetime = js.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(js);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(js);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);

        var editor = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, definition));

        await js.ReleaseStartupFrameAsync(editor).ConfigureAwait(continueOnCapturedContext: true);

        var gate = editor.Find("[data-workspace-phase='app-startup']");
        await Assert.That(gate.GetAttribute("data-startup-state")).IsEqualTo("failed");
        await Assert.That(gate.GetAttribute("data-offline-state")).IsEqualTo("offline-incomplete");
        await Assert.That(gate.TextContent).Contains("No");
        await Assert.That(gate.TextContent).DoesNotContain("Exception");
        await Assert.That(editor.Find("[data-action='start-workspace']")).IsNotNull();
        await Assert.That(editor.Find("a[href='']")).IsNotNull();

        // Recovery after reconnection/preparation: retry enters ready workspace cleanly.
        js.OfflineState = new() { AppPrepared = true, OfflineReady = true, Online = true };
        js.AcceptWorkspace = true;
        policy.ConnectivityChanged(online: true);
        await editor.Find("[data-action='start-workspace']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await js.DrainAllMountsAsync(editor).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(editor.FindAll("[data-startup-state]")).IsEmpty();
        await Assert.That(editor.Find(".configuration-editor").GetAttribute("data-workspace-phase")).IsEqualTo("ready");
    }

    [Test]
    public async Task RenderingModuleFailureOffersStartupRetryWithoutOpeningWorkspace()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var js = new RecoveryJsBoundary(context.JSInterop.JSRuntime)
        {
            FailRenderingImport = true
        };
        await using var jsLifetime = js.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(js);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(js);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);

        var editor = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, CreateRecoveryDefinition()));

        await Assert.That(editor.Find("[data-startup-state='failed']").TextContent).DoesNotContain("Exception");
        await Assert.That(editor.FindAll("[data-field]")).IsEmpty();
        js.FailRenderingImport = false;
        await editor.Find("[data-action='start-workspace']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await js.DrainAllMountsAsync(editor).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find(".configuration-editor").GetAttribute("data-workspace-phase")).IsEqualTo("ready");
    }
}
