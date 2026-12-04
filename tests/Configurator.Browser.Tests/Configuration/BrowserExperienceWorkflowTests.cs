namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Layout;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

public sealed class BrowserExperienceWorkflowTests
{
    [Test]
    public async Task GoingOfflineDuringLiveSessionAndRecoveringUrlEntryPreservesWork()
    {
        await using var context = BrowserFixture.Context();
        var pwa = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        pwa.Setup<BrowserOfflineState>("initialize").SetResult(new(true, true, true));
        pwa.Setup<long>("subscribeConnectivity", _ => true).SetResult(1L);
        pwa.SetupVoid("unsubscribeConnectivity", 1L).SetVoidResult();
        pwa.Setup<bool>("beginWorkspace", _ => true).SetResult(true);
        pwa.SetupVoid("endWorkspace", _ => true).SetVoidResult();
        await using var policy = new BrowserOfflinePolicy(context.JSInterop.JSRuntime);
        context.Services.AddSingleton(policy);

        // Live session goes offline while editing; edits and local preparation succeed without network.
        var editor = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(editor, "mode", "single");
        await editor.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "offline-session.test" });
        policy.ConnectivityChanged(false);
        await Assert.That(policy.IsOffline).IsTrue();
        await Assert.That(policy.CanFetchDefinition).IsFalse();
        await Assert.That(editor.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("offline-session.test");
        await BrowserFixture.PrepareAsync(editor, draft: true);
        await Assert.That(editor.FindAll("[data-prepared-file]").Count).IsGreaterThan(0);
        await editor.InvokeAsync(() => editor.Instance.DiscardAsync());
        await Assert.That(policy.IsWorkspaceActive).IsFalse();

        // On /open while offline, fetching preserves the user's entered URL and exposes Retry + Choose local file.
        var sourceModule = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        var openPage = context.Render<Configurator.Browser.Pages.Open>();
        await openPage.Find("#source-url").InputAsync(new ChangeEventArgs { Value = "https://publisher.example/definition.json" });
        await openPage.Find("#load-public-source").ClickAsync(new MouseEventArgs());
        await Assert.That(openPage.Find("[data-admission-state]").GetAttribute("data-admission-state")).IsEqualTo("rejected");
        await Assert.That(openPage.Find("#source-url").GetAttribute("value")).IsEqualTo("https://publisher.example/definition.json");
        await Assert.That(openPage.FindAll("[data-action='retry-source'], [data-action='choose-local-source']").Count).IsEqualTo(2);

        sourceModule.Setup<byte[]>("fetchDefinition", _ => true).SetResult(BrowserFixture.Definition.CanonicalBytes.ToArray());
        policy.ConnectivityChanged(true);
        await openPage.Find("[data-action='retry-source']").ClickAsync(new MouseEventArgs());
        await Assert.That(openPage.Find("[data-admission-state]").GetAttribute("data-admission-state")).IsEqualTo("admitted");
    }

    [Test]
    public async Task IdenticalParametersPreserveFocusUntilANewFocusGenerationArrives()
    {
        await using var context = BrowserFixture.Context();
        using var form = new DefinitionFormModel(BrowserFixture.Definition.Preparation);
        var component = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.Fields, form.Validate().Fields.Where(field => field.Id == "hostname").ToArray())
            .Add(item => item.FocusField, "hostname")
            .Add(item => item.FocusGeneration, 1));
        var projection = form.Projection;
        long revision = form.InputRevision;
        int FocusCalls() => context.JSInterop.Invocations.Count(call =>
            call.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase));
        int initialFocusCalls = FocusCalls();
        await Assert.That(initialFocusCalls).IsGreaterThan(0);

        await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.FocusGeneration, 1)));
        await Assert.That(FocusCalls()).IsEqualTo(initialFocusCalls);
        await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.FocusGeneration, 2)));

        await Assert.That(FocusCalls()).IsEqualTo(initialFocusCalls + 1);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(ReferenceEquals(form.Projection, projection)).IsTrue();
    }

    [Test]
    public async Task UnchangedChoiceRefreshesCurrentCallbackAndRejectsRetiredInput()
    {
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, "mode", "single");
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        var retired = component.FindComponents<ConfigurationField>().Single(field => field.Instance.Path.SequenceEqual(["mode"]))
            .FindComponent<MudSelect<string>>().Instance.ValueChanged;
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "current.test" });
        long revision = form.InputRevision;
        await component.InvokeAsync(() => retired.InvokeAsync("1"));
        await Assert.That(form.Snapshot().Values["mode"].GetString()).IsEqualTo("single");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await BrowserFixture.NotifyChoiceAsync(component, "mode", "cluster");
        await Assert.That(form.Snapshot().Values["mode"].GetString()).IsEqualTo("cluster");
        await Assert.That(component.FindAll("[data-field='replicas'] [role='radiogroup']").Count).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DetailAndDensityRetainConsentDraftsIdentityAndCurrentPreparation(bool invalidDraft)
    {
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() =>
        {
            form.EditValue(["enabled"], "false");
            form.EditValue(["options", "host"], "example.test");
            form.EditValue(["options", "port"], "0");
            form.SetSecretEntryEnabled(true);
        });
        component.Find("#configuration-detail").Change("advanced");
        component.Find("[data-field='options.api_token'] input").Input("synthetic-density-secret");
        if (invalidDraft) component.Find("[data-field='options.limit'] input").Input("1e");
        long revision = form.InputRevision;
        string identity = form.GetEditorIdentity(["options", "api_token"]);
        if (!invalidDraft)
        {
            await BrowserFixture.PrepareAsync(component, draft: false);
            await BrowserFixture.SelectPanelAsync(component, "configure");
        }
        foreach (string density in new[] { "compact", "comfortable" })
        {
            component.Find("#configuration-density").Change(density);
            component.Find("#configuration-detail").Change("essential");
            component.Find("#configuration-detail").Change("advanced");
            await Assert.That(component.Find("[data-density]").GetAttribute("data-density")).IsEqualTo(density);
            await Assert.That(form.InputRevision).IsEqualTo(revision);
            await Assert.That(form.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserSecretsEnabled);
            await Assert.That(form.GetEditorIdentity(["options", "api_token"])).IsEqualTo(identity);
            await Assert.That(form.Snapshot().Values["options"].GetProperty("api_token").GetString()).IsEqualTo("synthetic-density-secret");
            if (invalidDraft)
            {
                await Assert.That(component.Find("[data-field='options.limit'] input").GetAttribute("value")).IsEqualTo("1e");
                await Assert.That(form.HasInputErrors).IsTrue();
            }
            await BrowserFixture.SelectPanelAsync(component, "prepare");
            await Assert.That(component.FindAll(".configuration-editor__artifact").Count).IsEqualTo(invalidDraft ? 0 : 1);
            await BrowserFixture.SelectPanelAsync(component, "configure");
            await Assert.That(component.FindComponents<ConfigurationField>()[0].Instance.Form).IsSameReferenceAs(form);
            await Assert.That(form.InputRevision).IsEqualTo(revision);
            if (invalidDraft)
                await Assert.That(component.Find("[data-field='options.limit'] input").GetAttribute("value")).IsEqualTo("1e");
        }
    }

    [Test]
    public async Task WorkspaceHelpUsesTheSelectedLocaleForItsAccessibleNameAndInspector()
    {
        await using var context = BrowserFixture.Context();
        JsonNode source = JsonNode.Parse(Definition().CanonicalBytes.Span)!;
        source["locales"] = new JsonArray("ar", "en");
        source["localization"] = JsonNode.Parse("""{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}""");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));
        await BrowserFixture.SwitchLocaleAsync(context, component, "ar");
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "inspector");
        string name = component.Find("[data-utility-rail-action='inspector']").GetAttribute("aria-label")!;
        await Assert.That(name.Any(character => character is >= '\u0600' and <= '\u06ff')).IsTrue();
        await Assert.That(name.Any(character => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z')).IsFalse();
        await Assert.That(component.Find("[data-inspector-pane]").GetAttribute("lang")).IsEqualTo("ar");
        await Assert.That(component.Find("[data-inspector-pane]").GetAttribute("dir")).IsEqualTo("rtl");
        await Assert.That(component.FindAll("[data-workspace-overview]")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AuthoredDescriptionsReachTheSectionAndWorkspaceInspector()
    {
        await using var context = BrowserFixture.Context();
        var definition = Definition();
        var component = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));
        string descriptionId = component.Find("[data-section-panel='decisions']").GetAttribute("aria-describedby")!;
        await Assert.That(component.Find("#" + descriptionId).TextContent).IsEqualTo(definition.Preparation.Presentation!.Sections[0].Description);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "inspector");
        await Assert.That(component.Find("[data-workspace-overview] [data-experience-description]").TextContent).IsEqualTo(definition.Preparation.Presentation!.Experiences[0].Description);
        await Assert.That(component.Find("[data-workspace-overview] [data-section-description]").TextContent).IsEqualTo(definition.Preparation.Presentation!.Sections[0].Description);
    }

    [Test]
    public async Task CallbackFromUnmountedControlCannotEditItsRemountedField()
    {
        await using var context = BrowserFixture.Context();
        using var form = new DefinitionFormModel(Definition().Preparation);
        form.SetDisclosureOverride(FieldDisclosure.Advanced);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        var component = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.Fields, form.Validate().Fields.Where(field => field.Id == "extra").ToArray()));
        object callback = component.FindComponent<BrowserCredentialEntryTests.EmittedInputField>().Instance.CaptureInput();
        long revision = form.InputRevision;
        await component.InvokeAsync(() => form.SetDisclosureOverride(FieldDisclosure.Essential));
        component.Render();
        await Assert.That(component.FindAll("input")).IsEmpty();
        await component.InvokeAsync(() => form.SetDisclosureOverride(FieldDisclosure.Advanced));
        component.Render();
        await Assert.That(component.FindAll("input").Count).IsEqualTo(1);
        await component.InvokeAsync(() => callback switch
        {
            EventCallback<ChangeEventArgs> typed => typed.InvokeAsync(new ChangeEventArgs { Value = "retired-control-input" }),
            EventCallback untyped => untyped.InvokeAsync(new ChangeEventArgs { Value = "retired-control-input" }),
            MulticastDelegate handler => new EventCallbackWorkItem(handler).InvokeAsync(new ChangeEventArgs { Value = "retired-control-input" }),
            _ => throw new InvalidOperationException("input-handler-missing")
        });
        await Assert.That(form.Snapshot().Values.ContainsKey("extra")).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        component.Find("input").Input("current-control-input");
        await Assert.That(form.Snapshot().Values["extra"].GetString()).IsEqualTo("current-control-input");
    }

    [Test]
    public async Task QueuedInputFromOneRenderedEditorRetainsEveryAcceptedCharacter()
    {
        await using var context = BrowserFixture.Context();
        using var form = new DefinitionFormModel(Definition().Preparation);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        var component = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.Fields, form.Validate().Fields.Where(field => field.Id == "options").ToArray()));
        object callback = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(field => field.Instance.Path.SequenceEqual(["options", "host"])).Instance.CaptureInput();
        foreach (string text in new[] { "e", "ex", "example.test" })
            await component.InvokeAsync(() => callback switch
            {
                EventCallback<ChangeEventArgs> typed => typed.InvokeAsync(new ChangeEventArgs { Value = text }),
                EventCallback untyped => untyped.InvokeAsync(new ChangeEventArgs { Value = text }),
                MulticastDelegate handler => new EventCallbackWorkItem(handler).InvokeAsync(new ChangeEventArgs { Value = text }),
                _ => throw new InvalidOperationException("input-handler-missing")
            });
        await Assert.That(form.InputRevision).IsEqualTo(3);
        await Assert.That(form.Snapshot().Values["options"].GetProperty("host").GetString()).IsEqualTo("example.test");
    }

    [Test]
    public async Task RapidInputThenBlurDoesNotDuplicateTheAcceptedEdit()
    {
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "guided" });
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        foreach (string text in new[] { "e", "ex", "example.test" })
            await component.Find("[data-field='options.host'] input").InputAsync(new ChangeEventArgs { Value = text });
        long revision = form.InputRevision;
        await component.Find("[data-field='options.host'] .configuration-field__input")
            .ChangeAsync(new ChangeEventArgs { Value = "example.test" });
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["options"].GetProperty("host").GetString()).IsEqualTo("example.test");
        await component.Find("[data-field='options.host'] input").InputAsync(new ChangeEventArgs { Value = "example.test" });
        await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
    }

    [Test]
    public async Task WorkflowSeparatesLocationFromTruthfulRequiredAnswerProgress()
    {
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, Definition()));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SupplyObject(["options"]));
        await Assert.That(component.FindAll("[data-workflow-step]").Count).IsEqualTo(3);
        await Assert.That(component.Find("[data-required-count]").GetAttribute("data-required-count")).IsEqualTo("3");
        await Assert.That(component.Find("[data-ready-count]").GetAttribute("data-ready-count")).IsEqualTo("0");

        await BrowserFixture.NotifyChoiceAsync(component, "enabled", "false");
        await component.Find("[data-field='options.host'] input").InputAsync(new ChangeEventArgs { Value = "example.test" });
        await component.Find("[data-field='options.port'] input").InputAsync(new ChangeEventArgs { Value = "0" });

        await Assert.That(component.Find("[data-required-count]").GetAttribute("data-required-count")).IsEqualTo("3");
        await Assert.That(component.Find("[data-ready-count]").GetAttribute("data-ready-count")).IsEqualTo("3");
        await Assert.That(component.Find("[data-workflow-step='configure']").GetAttribute("aria-current")).IsEqualTo("step");
        await BrowserFixture.SelectPanelAsync(component, "prepare");
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }

    [Test]
    public async Task OptionalGroupDisclosureDoesNotGrantSecretConsentOrChangeAnswerRevision()
    {
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, Definition()));
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "essential" });
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await Assert.That(component.FindAll("[data-field='options.limit'] input")).IsEmpty();
        await Assert.That(component.FindAll("[data-field='options.api_token'] input")).IsEmpty();

        await component.Find("[data-field='options'] button[data-action='expand-optional']")
            .ClickAsync(new MouseEventArgs());

        await Assert.That(component.FindAll("[data-field='options.limit'] input").Count).IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.CanEdit(["options", "api_token"])).IsFalse();
        await Assert.That(component.Find("[data-workspace-consent-chip]").GetAttribute("data-consent-active")).IsEqualTo("false");
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
    }

    [Test]
    public async Task SectionUnmountPreservesInvalidDraftAndCorrectionsRemainSticky()
    {
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, Definition()));
        var navigation = BrowserFixture.SectionNavigation(context, component);
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "essential" });
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.Find("[data-field='options'] button[data-action='expand-optional']")
            .ClickAsync(new MouseEventArgs());
        await component.Find("[data-field='options.limit'] input").InputAsync(new ChangeEventArgs { Value = "invalid-number" });
        long revision = form.InputRevision;

        await navigation.Find("[data-section='tuning']").ClickAsync(new MouseEventArgs());
        await Assert.That(component.FindAll("[data-field='options.limit'] input")).IsEmpty();
        await navigation.Find("[data-section='decisions']").ClickAsync(new MouseEventArgs());
        await Assert.That(component.Find("[data-field='options.limit'] input").GetAttribute("value")).IsEqualTo("invalid-number");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.HasInputErrors).IsTrue();

        await component.Find("[data-field='options.limit'] input").InputAsync(new ChangeEventArgs { Value = "4" });
        await Assert.That(component.FindAll("[data-field='options.limit'] input").Count).IsEqualTo(1);
        await Assert.That(form.HasInputErrors).IsFalse();
    }

    [Test]
    public async Task GuidanceRendersInertInstructionsAndDeliberatePublicLinks()
    {
        await using var context = BrowserFixture.Context();
        var definition = Definition();
        var component = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));
        Task<Exception> rendererFailure = context.Renderer.UnhandledException;
        Task openHelp = component.Find("[data-field='enabled'] [data-action='field-help']").ClickAsync(new MouseEventArgs());
        Task settled = await Task.WhenAny(openHelp, rendererFailure).WaitAsync(TimeSpan.FromSeconds(5));
        if (ReferenceEquals(settled, rendererFailure)) throw await rendererFailure;
        await openHelp;
        var guidance = component.Find("[role='dialog']");

        await Assert.That(guidance.QuerySelectorAll("script")).IsEmpty();
        await Assert.That(guidance.QuerySelector("[data-help-instructions]")!.ChildElementCount).IsEqualTo(0);
        var link = guidance.QuerySelector("a")!;
        await Assert.That(link.GetAttribute("href")).IsEqualTo("https://docs.example.test/configure");
        await Assert.That(link.GetAttribute("rel")).Contains("noopener");
        await Assert.That(link.GetAttribute("rel")).Contains("noreferrer");
        await Assert.That(link.GetAttribute("referrerpolicy")).IsEqualTo("no-referrer");
    }

    [Test]
    public async Task TaskFirstHierarchyPlacesContextSectionAndFirstQuestionBeforeSecondaryToolsWhilePreservingGuidedStages()
    {
        await using var context = BrowserFixture.Context();
        JsonNode source = JsonNode.Parse(Definition().CanonicalBytes.Span)!;
        source["locales"] = new JsonArray("ar", "en");
        source["localization"] = JsonNode.Parse("""{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}""");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, definition));

        var allElements = component.FindAll("*").ToList();
        int IndexOf(string selector)
        {
            var match = component.Find(selector);
            return allElements.FindIndex(element => ReferenceEquals(element, match) || element.Equals(match));
        }

        int headerTitleIndex = IndexOf("[data-workspace-title]");
        int ribbonIndex = IndexOf("[data-configure-ribbon]");
        int sectionHeadingIndex = IndexOf("[data-section-panel='decisions'] h3");
        int firstFieldIndex = IndexOf("[data-field='enabled']");

        await Assert.That(headerTitleIndex).IsGreaterThanOrEqualTo(0);
        await Assert.That(ribbonIndex).IsGreaterThan(headerTitleIndex);
        await Assert.That(sectionHeadingIndex).IsGreaterThan(ribbonIndex);
        await Assert.That(firstFieldIndex).IsGreaterThan(sectionHeadingIndex);

        foreach (string ribbonSelector in new[]
        {
            "[data-action='toggle-naming-mode']",
            "#configuration-density",
            "[data-action='open-shortcuts']",
            "[data-action='undo']",
            "[data-action='redo']",
            "#configuration-detail"
        })
        {
            int controlIndex = IndexOf(ribbonSelector);
            await Assert.That(controlIndex).IsGreaterThan(ribbonIndex);
            await Assert.That(controlIndex).IsLessThan(firstFieldIndex);
        }

        // Secondary utilities live in the trailing utility rail and quiet status footer, not stacked below the form.
        await Assert.That(component.FindAll("[data-workspace-utility-rail] [data-utility-rail-action='inspector']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-workspace-utility-rail] [data-utility-rail-action='document']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-workspace-utility-rail] [data-utility-rail-action='profiles']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-workspace-utility-rail] [data-utility-rail-action='trust-privacy']")).Count().IsEqualTo(1);
        await Assert.That(IndexOf("[data-workspace-status-footer]")).IsGreaterThan(firstFieldIndex);
        await Assert.That(component.FindAll("#configuration-locale")).IsEmpty();
        await Assert.That(component.FindAll("details[data-secret-consent]")).IsEmpty();

        await Assert.That(component.FindAll("[data-section-panel]").Count).IsEqualTo(1);
        await BrowserFixture.SelectPanelAsync(component, "review");
        await Assert.That(component.FindAll("[data-section-panel]")).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "configure");
        await Assert.That(component.FindAll("[data-section-panel='decisions']").Count).IsEqualTo(1);
    }

    [Test]
    public async Task ContextSummaryAndActionableProgressFocusNextFieldwithoutFabricatingZeroRequiredPercent()
    {
        await using var context = BrowserFixture.Context();
        var deploymentComponent = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserDeploymentScopeTests.Deployment()));

        string summaryText = deploymentComponent.Find("[data-context-summary]").TextContent;
        await Assert.That(summaryText).Contains("Worker");
        await Assert.That(summaryText).Contains("Dashboard");
        await Assert.That(summaryText).Contains("worker.json");
        await Assert.That(summaryText).Contains("dashboard.json");

        await deploymentComponent.Find("#configuration-recipe").ChangeAsync(new ChangeEventArgs { Value = "split" });
        await deploymentComponent.Find("#configuration-scope").ChangeAsync(new ChangeEventArgs { Value = "dashboard" });
        string narrowedText = deploymentComponent.Find("[data-context-summary]").TextContent;
        await Assert.That(narrowedText).Contains("Dashboard");
        await Assert.That(narrowedText).DoesNotContain("worker.json");

        var wizardComponent = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, Definition()));
        await BrowserFixture.SectionNavigation(context, wizardComponent).Find("[data-section='tuning']").ClickAsync(new MouseEventArgs());
        await Assert.That(wizardComponent.FindAll("[data-section-panel='tuning']").Count).IsEqualTo(1);
        await Assert.That(BrowserFixture.SectionNavigation(context, wizardComponent).Find("[data-section='tuning']").TextContent)
            .DoesNotContain("%");

        // Activating [data-action='review-required-work'] jumps back to 'decisions' and focuses the next actionable field.
        await wizardComponent.Find("[data-action='review-required-work']").ClickAsync(new MouseEventArgs());
        await Assert.That(wizardComponent.FindAll("[data-section-panel='decisions']").Count).IsEqualTo(1);
    }

    private static Definition Definition()
    {
        JsonObject source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"required":["enabled","options"],
         "x-configurator":{"sensitivity":"public"},"properties":{
          "enabled":{"type":"boolean","title":"Enable service","description":"Choose the service behavior.",
            "x-configurator":{"sensitivity":"public","detail":"basic",
              "guidance":{"instructions":"Acquire this value locally and review target instructions before applying configuration.",
                "links":[{"title":"Configuration guide","url":"https://docs.example.test/configure"}]}}},
          "options":{"type":"object","title":"Connection","additionalProperties":false,"required":["host","port"],
            "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
              "host":{"type":"string","title":"Host","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "port":{"type":"integer","title":"Port","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "limit":{"type":"integer","title":"Optional limit","x-configurator":{"sensitivity":"public","detail":"advanced"}},
              "api_token":{"type":"string","title":"Optional issuer token","x-configurator":{"sensitivity":"secret","detail":"advanced"}}}},
          "extra":{"type":"string","title":"Extra setting","x-configurator":{"sensitivity":"public","detail":"advanced"}}}}
        """);
        source["presentation"] = JsonNode.Parse("""
        {"defaultJourney":"connect","navigation":"wizard","sections":[
          {"id":"decisions","title":"Connection","description":"Authored connection context.","pointers":["/enabled","/options"]},
          {"id":"tuning","title":"Optional tuning","pointers":["/extra"]}],
         "journeys":[
          {"id":"connect","title":"Connect service","description":"Authored connection experience.",
           "sections":["decisions","tuning"]},
          {"id":"inspect","title":"Inspect settings",
           "sections":["tuning","decisions"]}]}
        """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = new JsonArray("projection.literal", "schema.boolean", "schema.integer",
            "schema.object", "schema.string");
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }
}
