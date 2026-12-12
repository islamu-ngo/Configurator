namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using AngleSharp.Html.Dom;
using Bunit;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserDeveloperEditingTests
{
    [Test]
    public async Task RootVariantDeveloperApplyReturnsToTheSameLiteralWorkspace()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var root = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition,
            BrowserRootEditingTests.Definition("Conformance.RootVariant")));
        await BrowserFixture.SetSecretConsentAsync(root, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserRootEditingTests.Choose(root, [], "0").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserRootEditingTests.Type(root, ["directory"], "spool").ConfigureAwait(continueOnCapturedContext: true);
        var form = BrowserRootEditingTests.Field(root).Instance.Form;
        await BrowserFixture.OpenWorkspaceUtilityAsync(root, "document").ConfigureAwait(continueOnCapturedContext: true);
        var panel = root.FindComponent<ConfigurationDeveloper>();
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await panel.InvokeAsync(() => engine.ChangeAsync("""
            {"answerContractVersion":"0.0.1","values":{"mode":"disk","directory":"changed-spool"},"omitted":[]}
            """)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(panel, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Click(panel, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.CloseWorkspaceUtilityAsync(root).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(BrowserRootEditingTests.Field(root).Instance.Form).IsSameReferenceAs(form);
        await Assert.That(form.Snapshot().Values["directory"].GetString()).IsEqualTo("changed-spool");
        await Assert.That(BrowserRootEditingTests.Field(root, "directory").Find("input").GetAttribute("value")).IsEqualTo("changed-spool");
        await Assert.That(engine.Active).IsFalse();
    }

    [Test]
    public async Task MissingConsentBindingNeverAcquiresSource()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationDeveloper>(parameters => parameters.Add(item => item.Form, form));
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(engine.MountSource).IsNull();
        await Assert.That(component.Find("[data-developer-status]").GetAttribute("data-code")).IsEqualTo("developer-unavailable");
    }

    [Test]
    [Arguments("revoke")]
    [Arguments("replacement")]
    [Arguments("dispose")]
    public async Task RetirementClearsFormattingTransferBeforeHeldReplacementReturns(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        using var replacement = Form(consent: false);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        engine.ReplaceRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task formatting = actions.Start(async () =>
            await Click(component, "developer-format").ConfigureAwait(continueOnCapturedContext: true));
        await engine.ReplaceStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        if (transition == "revoke") await component.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: false)).ConfigureAwait(continueOnCapturedContext: true);
        else if (transition == "replacement")
            await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.Form, replacement))).ConfigureAwait(continueOnCapturedContext: true);
        else await component.InvokeAsync(async () => await component.Instance.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true)).ConfigureAwait(continueOnCapturedContext: true);
        bool clearedBeforeReturn = engine.LastReplacement!.All(value => value == 0);
        engine.ReplaceRelease.TrySetResult();
        await formatting.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(clearedBeforeReturn).IsTrue();
        await Assert.That(component.Instance.HasWork).IsFalse();
        await Assert.That(form.Snapshot().Values).IsEmpty();
    }

    [Test]
    public async Task RootSuppliesExactCustodyAnchorAndEditorLifetimes()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var root = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.OpenWorkspaceUtilityAsync(root, "document").ConfigureAwait(continueOnCapturedContext: true);
        var panel = root.FindComponent<ConfigurationDeveloper>();
        await panel.InvokeAsync(() => panel.Instance.Form.SetSecretEntryEnabled(enabled: true)).ConfigureAwait(continueOnCapturedContext: true);
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(engine.Options!.CustodyAnchor.Id).IsNotNull();
        var workspaceSection = root.Find("section.configuration-editor");
        await Assert.That(engine.Options.WorkspaceLifetime).IsEqualTo(workspaceSection.GetAttribute("data-workspace-lifetime"));
        await Assert.That(workspaceSection.GetAttribute("data-secret-consent")).IsEqualTo("enabled");
        await Assert.That(engine.Options.EditorLifetime).IsEqualTo(panel.Find("[data-developer-editor]").GetAttribute("data-editor-lifetime"));
    }

    [Test]
    public async Task UninitializedCustodyAnchorRejectsMountWithoutAcquiringSource()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationDeveloper>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.CustodyAnchor, () => default)
            .Add(item => item.WorkspaceLifetime, "synthetic-workspace"));
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(engine.MountSource).IsNull();
        await Assert.That(component.Find("[data-developer-status]").GetAttribute("data-code")).IsEqualTo("developer-unavailable");
    }

    [Test]
    public async Task ConsentRevocationRetiresDeveloperSynchronouslyBeforeFormRevokesSecrets()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var root = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(root, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(root, "document").ConfigureAwait(continueOnCapturedContext: true);
        var panel = root.FindComponent<ConfigurationDeveloper>();
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionFormModel form = panel.Instance.Form;
        bool? activeAtFormInputChanged = null;
        form.InputChanged += (_, _) =>
        {
            if (form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                activeAtFormInputChanged ??= engine.Active;
        };

        await root.Find("[data-action='revoke-secret-entry']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(activeAtFormInputChanged).IsEqualTo(expected: false);
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(root.Find("section.configuration-editor").GetAttribute("data-secret-consent")).IsEqualTo("locked");
    }

    [Test]
    [Arguments("apply")]
    [Arguments("discard")]
    [Arguments("stay")]
    public async Task DeploymentSelectionResolvesPendingDocumentBeforeChangingContext(string decision)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var root = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserDeploymentScopeTests.Deployment()));
        var form = root.FindComponent<ConfigurationConfigurePanel>().Instance.Form;
        await root.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: true)).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(root, "document").ConfigureAwait(continueOnCapturedContext: true);
        var panel = root.FindComponent<ConfigurationDeveloper>();
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await panel.InvokeAsync(() => engine.ChangeAsync("""
            {"answerContractVersion":"0.0.1","values":{"dashboard":"synthetic-pending"},"omitted":[]}
            """)).ConfigureAwait(continueOnCapturedContext: true);
        Task? transition = null;
        await root.InvokeAsync(() => { transition = root.Find("#configuration-recipe").ChangeAsync(new ChangeEventArgs { Value = "split" }); }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(transition!.IsCompleted).IsFalse();
        await Click(panel, "developer-resolve-" + decision).ConfigureAwait(continueOnCapturedContext: true);
        await transition.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ConfigurationContext!.RecipeId).IsEqualTo(decision == "stay" ? "standalone" : "split");
        if (decision == "stay")
        {
            await Assert.That(panel.Instance.IsDirty).IsTrue();
            await Assert.That(engine.CurrentText).Contains("synthetic-pending");
        }
        else await Assert.That(form.Snapshot().Values.ContainsKey("dashboard")).IsEqualTo(decision == "apply");
    }

    [Test]
    public async Task EventProviderPreviewRejectsUnknownChoiceAndAppliesCorrectedWireValue()
    {
        var definition = BrowserDefinitionRegistry.LoadBundled().Current.Resolve(Guid.Parse("f79259e8-af23-49b0-8d8d-6e371cc96080"));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(definition.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        const string source = """
            {"answerContractVersion":"0.0.1","values":{"operation":"environment",
             "authentication":{"credentialAuthority":"unsupported-synthetic-provider","atproto":{"enabled":false}}},"omitted":[]}
            """;
        long revision = form.InputRevision;
        await component.InvokeAsync(() => engine.ChangeAsync(source)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-developer-diagnostic]").Count > 0).IsTrue();
        await Assert.That(component.FindAll("[data-action='developer-apply']:not([disabled])")).IsEmpty();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.Markup).DoesNotContain("unsupported-synthetic-provider");

        await component.InvokeAsync(() => engine.ChangeAsync(source.Replace(oldValue: "unsupported-synthetic-provider", newValue: "local", StringComparison.Ordinal))).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["authentication"].GetProperty("credentialAuthority").GetString()).IsEqualTo("local");
        await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
    }

    private const string Pending = """{ "answerContractVersion":"0.0.1", "values":{"mode":"single","hostname":"pending.test"}, "omitted":[] }""";

    [Test]
    public async Task StayingWithPendingTextRestoresTheVisibleRepresentationChoice()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(EnvironmentDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form, "environment");
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        Task? transition = null;
        await component.InvokeAsync(() =>
        {
            var choice = (IHtmlSelectElement)component.Find("[data-developer-representation]");
            // Native selection changes before Blazor handles its change event.
            choice.Value = "environment";
            transition = choice.ChangeAsync(new ChangeEventArgs { Value = "environment" });
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(transition!.IsCompleted).IsFalse();
        await Click(component, "developer-resolve-stay").ConfigureAwait(continueOnCapturedContext: true);
        await transition.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(((IHtmlSelectElement)component.Find("[data-developer-representation]")).Value).IsEqualTo("canonical");
        await Assert.That(component.FindAll("[data-developer-mode]")).IsEmpty();
        await Assert.That(engine.CurrentText).IsEqualTo(Pending);
        await Assert.That(component.Instance.IsDirty).IsTrue();
        await Assert.That(engine.MountCount).IsEqualTo(1);
        await Assert.That(form.Snapshot().Values).IsEmpty();
    }

    [Test]
    public async Task BothDeveloperLanguagesAreAvailableWithoutSatelliteLoading()
    {
        string[] resources = typeof(ConfigurationDeveloper).Assembly.GetManifestResourceNames();
        await Assert.That(resources.Contains("Configurator.Browser.Resources.BrowserStrings.resources", StringComparer.Ordinal)).IsTrue();
        await Assert.That(resources.Contains("Configurator.Browser.Resources.BrowserStrings.ar.resources", StringComparer.Ordinal)).IsTrue();
    }

    [Test]
    [Arguments("apply")]
    [Arguments("discard")]
    [Arguments("stay")]
    public async Task WorkspaceNavigationResolvesTextBeforeConfirmingAcceptedAnswerLoss(string decision)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var definition = BrowserFixture.Definition;
        var root = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await root.InvokeAsync(() => BrowserFixture.OpenWorkspaceUtilityAsync(root, "document")).ConfigureAwait(continueOnCapturedContext: true);
        var panel = root.FindComponent<ConfigurationDeveloper>();
        await panel.InvokeAsync(() => panel.Instance.Form.SetSecretEntryEnabled(enabled: true)).ConfigureAwait(continueOnCapturedContext: true);
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await panel.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        var navigation = context.Services.GetRequiredService<BrowserNavigationState>();
        Task<bool>? leaving = null;
        int confirmations = 0;
        await root.InvokeAsync(() =>
        {
            leaving = navigation.TryLeaveAsync(() =>
            {
                confirmations++;
                return Task.FromResult(result: true);
            });
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(leaving!.IsCompleted).IsFalse();
        await Assert.That(confirmations).IsEqualTo(0);
        await Click(panel, "developer-resolve-" + decision).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await leaving.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(decision != "stay");
        await Assert.That(confirmations).IsEqualTo(decision == "apply" ? 1 : 0);
        await Assert.That(navigation.IsActive).IsEqualTo(decision == "stay");
        await Assert.That(engine.Active).IsEqualTo(decision == "stay");
    }

    [Test]
    [Arguments("form", "apply")]
    [Arguments("form", "discard")]
    [Arguments("form", "stay")]
    [Arguments("review", "apply")]
    [Arguments("review", "discard")]
    [Arguments("review", "stay")]
    public async Task WorkspaceTransitionsResolvePendingTextBeforeUnmounting(string destination, string decision)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var definition = BrowserFixture.Definition;
        var root = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await root.InvokeAsync(() => BrowserFixture.OpenWorkspaceUtilityAsync(root, "document")).ConfigureAwait(continueOnCapturedContext: true);
        var panel = root.FindComponent<ConfigurationDeveloper>();
        DefinitionFormModel form = panel.Instance.Form;
        await panel.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: true)).ConfigureAwait(continueOnCapturedContext: true);
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await panel.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);

        Task? transition = null;
        await root.InvokeAsync(() =>
        {
            transition = root.Find(destination == "form" ? "[data-utility-rail-action='document']" : "[data-workflow-step='review']")
                .ClickAsync(new MouseEventArgs());
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(transition!.IsCompleted).IsFalse();
        await Assert.That(root.FindAll("[data-developer-resolution]")).Count().IsEqualTo(1);
        await Click(panel, "developer-resolve-" + decision).ConfigureAwait(continueOnCapturedContext: true);
        await transition.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(root.FindComponents<ConfigurationDeveloper>().Count).IsEqualTo(decision == "stay" ? 1 : 0);
        await Assert.That(form.Snapshot().Values.ContainsKey("hostname")).IsEqualTo(decision == "apply");
        await Assert.That(engine.Active).IsEqualTo(decision == "stay");
    }

    [Test]
    public async Task DeniedConsentKeepsCoverageWithoutAcquiringAnEditor()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form(consent: false);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await Assert.That(component.FindAll("[data-developer-coverage]")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-developer-editor]")).IsEmpty();
        await Assert.That(component.Find("[data-developer-status]").GetAttribute("data-code")).IsEqualTo("developer-consent-required");
        await Assert.That(engine.Mounted.Task.IsCompleted).IsFalse();
        await Assert.That(form.Snapshot().Values).IsEmpty();
    }

    [Test]
    public async Task ConsentRequestDoesNotGrantConsentOrAcquireSource()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form(consent: false);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        bool requested = false;
        var component = context.Render<ConfigurationDeveloper>(parameters => parameters
            .Add(item => item.Form, form).Add(item => item.RequestConsent, () => requested = true));
        await Click(component, "developer-request-consent").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(requested).IsTrue();
        await Assert.That(form.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(component.Instance.HasWork).IsFalse();
    }

    [Test]
    public async Task ExplicitCancellationLeavesAFocusableRecoveryNoticeWithoutPendingSource()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        form.EditValue(["hostname"], "accepted.test");
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);

        await Click(component, "developer-cancel").ConfigureAwait(continueOnCapturedContext: true);

        var recovery = component.Find("[data-developer-retired]");
        await Assert.That(recovery.GetAttribute("tabindex")).IsEqualTo("-1");
        await Assert.That(recovery.QuerySelector("[data-action='developer-reopen']") is not null).IsTrue();
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(component.Instance.IsDirty).IsFalse();
        await Assert.That(component.FindAll("[data-developer-preview]")).IsEmpty();
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("accepted.test");
    }

    private static DefinitionFormModel Form(bool consent = true) => new(BrowserFixture.Definition.Preparation,
        consent ? DefinitionSessionPrivacy.BrowserSecretsEnabled : DefinitionSessionPrivacy.BrowserNoSecrets);
    private static EditorBoundary Boundary(BunitContext context)
    {
        var boundary = new EditorBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(boundary);
        return boundary;
    }
    private static IRenderedComponent<ConfigurationDeveloper> Render(BunitContext context, DefinitionFormModel form, string? artifact = null) =>
        context.Render<ConfigurationDeveloper>(parameters => parameters.Add(item => item.Form, form).Add(item => item.EnvironmentArtifactId, artifact)
            .Add(item => item.CustodyAnchor, () => new ElementReference("synthetic-custody"))
            .Add(item => item.WorkspaceLifetime, "synthetic-workspace"));
    private static Task Click(IRenderedComponent<ConfigurationDeveloper> component, string action) =>
        component.Find($"[data-action='{action}']").ClickAsync(new MouseEventArgs());

    private static Definition EnvironmentDefinition()
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(source, name: "plain", schema: """{"type":"string","x-configurator":{"sensitivity":"public","detail":"standard"}}""");
        JsonNode artifact = source["artifacts"]![0]!;
        artifact["id"] = "environment";
        artifact["format"] = "dotenv";
        artifact["fileName"] = ".env";
        artifact["projection"]!["members"] = JsonNode.Parse("""
            {"MODE":{"op":"copy","reference":{"scope":"root","path":"/mode"}},
             "HOST":{"op":"copy","reference":{"scope":"root","path":"/hostname"}},
             "REPLICAS":{"op":"copy","reference":{"scope":"root","path":"/replicas"}},
             "PLAIN":{"op":"copy","reference":{"scope":"root","path":"/plain"}},
             "SECRET":{"op":"copy","reference":{"scope":"root","path":"/credential"}}}
            """);
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }
}
