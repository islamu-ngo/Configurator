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
    public async Task CompactScalarEditSectionJumpAndGroupToggleSkipUnchangedSiblingFieldRendersWhilePropagatingDependentChanges()
    {
        var root = new JsonObject
        {
            ["schemaVersion"] = "0.0.1",
            ["profile"] = "bounded-v0.0.1",
            ["familyId"] = "d66d02af-6a66-4396-9717-452e8eb9541b",
            ["revision"] = 1,
            ["project"] = JsonNode.Parse("""{"id":"compact-render-skip","publisher":"example","name":"Compact Render Skip Test"}"""),
            ["applicationVersions"] = new JsonArray("1.0.0"),
            ["entryPoints"] = new JsonArray("setup"),
            ["locales"] = new JsonArray("en"),
            ["requiredCapabilities"] = new JsonArray("predicate.root", "projection.literal", "schema.bounds", "schema.enum", "schema.integer", "schema.object", "schema.string"),
            ["configuration"] = JsonNode.Parse("""
            {
              "type": "object",
              "additionalProperties": false,
              "x-configurator": { "sensitivity": "public" },
              "required": ["mode"],
              "properties": {
                "mode": {
                  "type": "string",
                  "title": "Mode",
                  "enum": ["local", "remote"],
                  "x-configurator": { "sensitivity": "public", "detail": "basic" }
                },
                "endpoint": {
                  "type": "string",
                  "title": "Endpoint",
                  "x-configurator": {
                    "sensitivity": "public",
                    "detail": "basic",
                    "applicableWhen": { "op": "equals", "reference": { "scope": "root", "path": "/mode" }, "value": "remote" }
                  }
                },
                "host": {
                  "type": "string",
                  "title": "Host",
                  "x-configurator": { "sensitivity": "public", "detail": "basic" }
                },
                "port": {
                  "type": "integer",
                  "title": "Port",
                  "minimum": 1,
                  "maximum": 65535,
                  "x-configurator": { "sensitivity": "public", "detail": "advanced" }
                },
                "workerNote": {
                  "type": "string",
                  "title": "Worker note",
                  "x-configurator": { "sensitivity": "public", "detail": "basic" }
                }
              }
            }
            """),
            ["presentation"] = JsonNode.Parse("""
            {
              "defaultJourney": "essential",
              "navigation": "sections",
              "sections": [
                {
                  "id": "core",
                  "title": "Core",
                  "detail": "basic",
                  "pointers": ["/mode", "/endpoint", "/host", "/port"],
                  "groups": [
                    {
                      "id": "tuning",
                      "title": "Tuning",
                      "detail": "advanced",
                      "collapsed": true,
                      "pointers": ["/port"]
                    }
                  ]
                },
                {
                  "id": "worker",
                  "title": "Worker",
                  "detail": "basic",
                  "pointers": ["/workerNote"]
                }
              ],
              "journeys": [
                {
                  "id": "essential",
                  "title": "Essential",
                  "sections": ["core", "worker"]
                }
              ]
            }
            """),
            ["artifacts"] = JsonNode.Parse("""
            [
              {
                "id": "out",
                "format": "json",
                "fileName": "out.json",
                "targetUpdateMode": "create",
                "restartRequirement": "none",
                "projection": { "op": "literal", "value": {} }
              }
            ]
            """)
        };
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(root.ToJsonString()));

        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, definition);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        var hostField = component.FindComponents<ConfigurationSettingRow>().Single(field => field.Instance.Path.SequenceEqual(["host"]));
        var workerField = component.FindComponents<ConfigurationSettingRow>().Single(field => field.Instance.Path.SequenceEqual(["workerNote"]));
        string initialMountGeneration = component.Find("[data-section-panel='worker'] [data-configuration-mount]").GetAttribute("data-mount-generation")!;
        int hostRendersBaseline = hostField.RenderCount;
        int workerRendersBaseline = workerField.RenderCount;

        // Editing host re-renders host only; sibling workerNote skips redundant re-render without bumping mount generation.
        await component.Find("[data-field='host'] input").InputAsync(new ChangeEventArgs { Value = "api.internal" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(hostField.RenderCount).IsGreaterThan(hostRendersBaseline);
        await Assert.That(workerField.RenderCount).IsEqualTo(workerRendersBaseline);
        await Assert.That(component.Find("[data-section-panel='worker'] [data-configuration-mount]").GetAttribute("data-mount-generation"))
            .IsEqualTo(initialMountGeneration);

        int hostAfterOwnEdit = hostField.RenderCount;

        // Section jump via left rail and group toggle do not re-render unchanged scalar siblings or bump mount generation.
        await BrowserFixture.SectionNavigation(context, component).Find("[data-section='worker']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-group='tuning'] [data-group-toggle]").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(hostField.RenderCount).IsEqualTo(hostAfterOwnEdit);
        await Assert.That(workerField.RenderCount).IsEqualTo(workerRendersBaseline);
        await Assert.That(component.Find("[data-section-panel='worker'] [data-configuration-mount]").GetAttribute("data-mount-generation"))
            .IsEqualTo(initialMountGeneration);

        // Search filter "Host" omits non-matching worker section cleanly without re-rendering host; unchecking restores worker.
        await component.InvokeAsync(() => form.SetDiscovery("Host")).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-compact-matches-only]").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(hostField.RenderCount).IsEqualTo(hostAfterOwnEdit);
        await Assert.That(component.FindAll("[data-section-panel='worker']")).IsEmpty();

        await component.Find("[data-compact-matches-only]").ChangeAsync(new ChangeEventArgs { Value = false }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-group='tuning'] [data-group-toggle]").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        // Editing workerNote after skipping sibling updates applies cleanly via synchronized revision without re-rendering host.
        workerField = component.FindComponents<ConfigurationSettingRow>().Single(field => field.Instance.Path.SequenceEqual(["workerNote"]));
        int workerBeforeOwnEdit = workerField.RenderCount;
        await component.Find("[data-field='workerNote'] input").InputAsync(new ChangeEventArgs { Value = "worker-ready" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workerField.RenderCount).IsGreaterThan(workerBeforeOwnEdit);
        await Assert.That(hostField.RenderCount).IsEqualTo(hostAfterOwnEdit);
        await Assert.That(component.Find("[data-field='workerNote'] input").GetAttribute("value")).IsEqualTo("worker-ready");

        // Conditional activation mounts the newly applicable field cleanly while keeping settled siblings intact.
        await component.InvokeAsync(() => form.EditValue(["mode"], "remote")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationSettingRow>().Any(field => field.Instance.Path.SequenceEqual(["endpoint"]))).IsTrue();
        await Assert.That(hostField.RenderCount).IsEqualTo(hostAfterOwnEdit);

        // Undoing back across mode, workerNote, and host propagates the restored value to host even after earlier skips.
        await component.InvokeAsync(() =>
        {
            form.Undo();
            form.Undo();
            form.Undo();
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(hostField.RenderCount).IsGreaterThan(hostAfterOwnEdit);
        await Assert.That(component.Find("[data-field='host'] input").GetAttribute("value")).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task LeavingFilesStageInAllSectionsRetiresPreviewAndRejectsLateExportContinuation()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = new BrowserExportLifecycleTests.GatedJavascript(context.JSInterop.JSRuntime);
        var module = new BrowserExportLifecycleTests.RecordingModule
        {
            HoldOpening = true
        };
        await using var moduleLifetime = module.ConfigureAwait(continueOnCapturedContext: true);
        javascript.Release.TrySetResult(module);
        context.Services.AddSingleton<IJSRuntime>(javascript);

        var component = BrowserFixture.RenderWorkspace(context, CreateCompactDefinition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "compact.example" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='secretToken'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-secret-compact-key" }).ConfigureAwait(continueOnCapturedContext: true);

        // Open Review stage, then prepare complete output to transition to Files.
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-workflow-step='review']").GetAttribute("aria-current")).IsEqualTo("step");

        await component.Find("[data-action='prepare-reviewed']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-workflow-step='prepare']").GetAttribute("aria-current")).IsEqualTo("step");

        // Start an async copy in Files, then return to Configure before JS copy resolves.
        Task copying = component.Find("[data-action='copy-file']").ClickAsync(new MouseEventArgs());
        await module.OpeningStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await component.Find("[data-workflow-step='configure']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(module.OpeningBytes!.All(value => value == 0)).IsTrue();

        module.OpeningRelease.TrySetResult();
        await copying.ConfigureAwait(continueOnCapturedContext: true);

        // Late copy continuation was rejected by generation check; Configure remains in AllSections and no exposure was recorded.
        await Assert.That(component.FindAll("[data-layout-active='all-sections']").Count).IsEqualTo(1);
        await Assert.That(module.ExposureCount).IsEqualTo(0);
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsNotEqualTo("copied");
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("compact.example");

        // Re-opening Files shows the unrevealed prepared file is still retained.
        await component.Find("[data-workflow-step='prepare']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-prepared-file]").Count).IsEqualTo(1);
    }

    [Test]
    public async Task SixHundredSettingAllSectionsMountStaysBoundedWithin1400DomElementsWithWindowingAndVirtualization()
    {
        var definition = CreateLargeAllSectionsDefinition(sectionCount: 6, fieldsPerSection: 100);
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.JSInterop.SetupVoid("Blazor._internal.Virtualize.init", _ => true);
        var component = BrowserFixture.RenderWorkspace(context, definition);
        var panel = component.FindComponent<ConfigurationConfigurePanel>();

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        // Every section landmark heading remains statically present for outline navigation.
        await Assert.That(component.FindAll("[data-section-panel]").Count).IsEqualTo(6);
        int domNodeCount = component.Find(".configuration-configure-panel__fields").QuerySelectorAll("*").Length;
        await Assert.That(domNodeCount).IsLessThanOrEqualTo(1400);

        // Distant section (sec4) is outside [0 ± 1] window initially, so no active field input is mounted inside it.
        await Assert.That(component.FindAll("[data-section-panel='sec4'] input")).IsEmpty();

        // Scalar rows render lightweight HTML5 ConfigurationSettingRow controls without MudBlazor input wrappers.
        await Assert.That(component.FindAll(".configuration-setting-row").Count).IsGreaterThan(0);
        await Assert.That(component.FindAll("[data-layout-active='all-sections'] .mud-input-control")).IsEmpty();

        // Windowing slides cleanly when scrollspy centers sec4, hydrating sec4 and unloading sec0.
        await panel.InvokeAsync(() => panel.Instance.OnScrollspySectionChangedAsync("sec4")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-section-panel='sec4'] input").Count).IsGreaterThan(0);
        await Assert.That(component.FindAll("[data-section-panel='sec0'] input")).IsEmpty();
        int scrolledDomCount = component.Find(".configuration-configure-panel__fields").QuerySelectorAll("*").Length;
        await Assert.That(scrolledDomCount).IsLessThanOrEqualTo(1400);
    }

    [Test]
    public async Task ZeroMatchFilterRendersZeroHiddenInertNodesShowsPrivacySafeDiagnosisAndResetsFiltersInOneClick()
    {
        var definition = CreateMultiSectionContinuousDefinition(2);
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, definition);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.EditValue(["generalField0"], "keep-me")).ConfigureAwait(continueOnCapturedContext: true);
        long revisionBefore = form.InputRevision;

        await component.InvokeAsync(() => form.SetDiscovery("unmatched-query-token")).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-compact-matches-only]").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);

        // Filtered-out items consume zero hidden+inert DOM nodes.
        await Assert.That(component.FindAll("[hidden][inert][data-compact-slot], .configuration-section-fields__slot[hidden][inert]")).IsEmpty();
        await Assert.That(component.FindAll("[data-field='generalField0']")).IsEmpty();

        var emptyState = component.Find("[data-empty-matches-state]");
        await Assert.That(emptyState.GetAttribute("role")).IsEqualTo("status");
        await Assert.That(emptyState.TextContent).DoesNotContain("keep-me");

        // One-click Reset filters restores all fields cleanly without altering answers.
        await component.Find("[data-action='reset-discovery-filters']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.DiscoveryQuery).IsEqualTo(string.Empty);
        await Assert.That(component.FindAll("[data-field='generalField0'] input").Count).IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(revisionBefore);
        await Assert.That(form.Snapshot().Values["generalField0"].GetString()).IsEqualTo("keep-me");
    }
}
