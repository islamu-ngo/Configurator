namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserContinuousWorkspaceTests
{
    [Test]
    public async Task ContinuousOptionalDisclosureLabelsStayConsistentWithExpandedState()
    {
        JsonObject doc = JsonNode.Parse(CreateCompactDefinition().CanonicalBytes.Span)!.AsObject();
        doc["configuration"]!["properties"]!["options"] = JsonNode.Parse("""
            {
              "type": "object",
              "title": "Options",
              "additionalProperties": false,
              "required": ["requiredHost"],
              "x-configurator": { "sensitivity": "public", "detail": "basic" },
              "properties": {
                "requiredHost": { "type": "string", "title": "Required host", "x-configurator": { "sensitivity": "public", "detail": "basic" } },
                "note": { "type": "string", "title": "Optional note", "x-configurator": { "sensitivity": "public", "detail": "advanced" } }
              }
            }
            """);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(doc.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, definition);

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='options'] [data-action='supply-object']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='options.note'] input").Count).IsEqualTo(1);

        var toggle = component.Find("[data-field='options'] [data-action='expand-optional']");
        await Assert.That(toggle.GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(toggle.TextContent).DoesNotContain("Show");

        await toggle.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='options.note'] input")).IsEmpty();
        await Assert.That(component.Find("[data-field='options'] [data-action='expand-optional']").GetAttribute("aria-expanded")).IsEqualTo("false");
    }

    [Test]
    public async Task DeveloperMountsWithTrustPrivacyUnmountedAndRetiresSynchronouslyOnHeaderRevoke()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var engine = new WorstBreakDeveloperBridge(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(engine);
        var component = BrowserFixture.RenderWorkspace(context, CreateCompactDefinition());

        // Step 1: Open Trust & Privacy via header consent chip and unlock secrets.
        await component.Find("header.workspace-header [data-workspace-consent-chip]").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#secret-consent").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='secretToken'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-worst-break-secret" }).ConfigureAwait(continueOnCapturedContext: true);

        // Step 2: Switch to Document (JSON) utility via right rail -> Trust & Privacy (#secret-consent) is UNMOUNTED!
        await component.Find("[data-utility-rail-action='document']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("#secret-consent")).IsEmpty();
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(engine.Active).IsTrue();
        await Assert.That(engine.Options!.CustodyAnchor.Id).IsNotNull();
        await Assert.That(engine.Options.WorkspaceLifetime)
            .IsEqualTo(component.Find("section.configuration-editor").GetAttribute("data-workspace-lifetime"));

        // Step 3: Click always-visible header Revoke -> retires JS bridge synchronously and clears secrets immediately!
        await component.Find("header.workspace-header [data-action='revoke-secret-entry']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(engine.SynchronousRetireCalls).IsGreaterThan(0);
        await Assert.That(component.Find("header.workspace-header [data-workspace-consent-chip]").GetAttribute("data-consent-active")).IsEqualTo("false");
        await Assert.That(component.FindAll("header.workspace-header [data-action='revoke-secret-entry']")).IsEmpty();
        await Assert.That(component.FindAll("[data-field='secretToken'] [data-secret-denied]")).Count().IsEqualTo(1);
    }

    private sealed class WorstBreakDeveloperBridge(IJSRuntime fallback) : IJSRuntime, IJSInProcessObjectReference
    {
        internal TaskCompletionSource Mounted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Active { get; private set; }
        internal int SynchronousRetireCalls { get; private set; }
        internal ConfigurationDeveloper.EditorOptions? Options { get; private set; }

        public TValue Invoke<TValue>(string identifier, params object?[]? args)
        {
            if (identifier == "retire")
            {
                SynchronousRetireCalls++;
                Active = false;
            }
            return default!;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import" && args?[0]?.ToString() is "./js/configuration-developer.js" or "./js/configuration-rendering.js")
                return (TValue)(object)this;
            if (identifier == "createBridge")
                return (TValue)(object)this;
            if (identifier is "nextFrame" or "nextTask")
                return default!;
            if (identifier == "mount")
            {
                Options = (ConfigurationDeveloper.EditorOptions)args![3]!;
                Active = true;
                Mounted.TrySetResult();
                return (TValue)(object)1L;
            }
            if (identifier == "retire")
            {
                Active = false;
                return default!;
            }
            return await fallback.InvokeAsync<TValue>(identifier, cancellationToken, args).ConfigureAwait(continueOnCapturedContext: true);
        }

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
