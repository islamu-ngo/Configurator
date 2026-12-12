namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

internal sealed partial class BrowserDeveloperEditingTests
{
    [Test]
    public async Task NewTextInvalidatesTheOldParseWithoutLosingTheNewDocument()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        engine.ReadRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task old = actions.Start(async () =>
            await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true));
        await engine.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending.Replace(oldValue: "pending.test", newValue: "newer.test", StringComparison.Ordinal))).ConfigureAwait(continueOnCapturedContext: true);
        engine.ReadRelease.TrySetResult();
        await old.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-developer-preview]")).IsEmpty();
        await Assert.That(engine.LastRead!.All(value => value == 0)).IsTrue();
        engine.ReadRelease = null;
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("newer.test");
    }

    [Test]
    public async Task ApplySwapsOncePreservesProtectedAnswersAndReusesThePrivateEditor()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        form.EditValue(["credential"], "synthetic-protected-sentinel");
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await Assert.That(engine.CurrentText).DoesNotContain("synthetic-protected-sentinel");
        await Assert.That(engine.Completions.Any(item => item.Apply.Contains("credential", StringComparison.Ordinal))).IsFalse();
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        int changes = 0;
        form.InputChanged += (_, _) => changes++;
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.ContainsKey("hostname")).IsFalse();
        await Assert.That(component.Markup).DoesNotContain("pending.test");
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
        await Assert.That(changes).IsEqualTo(1);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("pending.test");
        await Assert.That(form.Snapshot().Values["credential"].GetString()).IsEqualTo("synthetic-protected-sentinel");
        await Assert.That(engine.CurrentText).IsEqualTo(Pending);
        await Assert.That(component.Instance.IsDirty).IsFalse();
        await Assert.That(engine.MountCount).IsEqualTo(1);
        await Assert.That(engine.ReplacementCount).IsEqualTo(0);
        await Assert.That(engine.MountSource!.All(value => value == 0)).IsTrue();
        await Assert.That(engine.LastRead!.All(value => value == 0)).IsTrue();
        await component.InvokeAsync(() => engine.ChangeAsync(Pending.Replace(oldValue: "pending.test", newValue: "second.test", StringComparison.Ordinal))).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("second.test");
        await Assert.That(form.InputRevision).IsEqualTo(revision + 2);
        await Assert.That(engine.MountCount).IsEqualTo(1);
    }

    [Test]
    [Arguments("{invalid synthetic-private-sentinel")]
    [Arguments("""{"answerContractVersion":"0.0.1","values":{"credential":"synthetic-private-sentinel"},"omitted":[]}""")]
    [Arguments("""{"answerContractVersion":"0.0.1","values":{"unknown":"synthetic-private-sentinel"},"omitted":[]}""")]
    public async Task RejectedOrInvalidDocumentsRemainPrivateAndUnchangedByFormat(string source)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(source)).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-developer-diagnostic]").Count > 0).IsTrue();
        await Assert.That(component.Markup).DoesNotContain("synthetic-private-sentinel");
        await Click(component, "developer-format").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(engine.CurrentText).IsEqualTo(source);
        await Assert.That(component.Instance.IsDirty).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values).IsEmpty();
    }

    [Test]
    public async Task CanonicalFormatPreservesTypedMeaningWithoutApplying()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync("""{"answerContractVersion":"0.0.1","values":{"mode":"cluster","replicas":false,"hostname":"format.test"},"omitted":[]}""")).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await Click(component, "developer-format").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values).IsEmpty();
        using JsonDocument formatted = JsonDocument.Parse(engine.CurrentText);
        await Assert.That(formatted.RootElement.GetProperty("values").GetProperty("replicas").GetBoolean()).IsFalse();
        await Assert.That(engine.LastReplacement!.All(value => value == 0)).IsTrue();
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["replicas"].GetBoolean()).IsFalse();
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("format.test");
    }

    [Test]
    [Arguments("apply")]
    [Arguments("discard")]
    [Arguments("stay")]
    public async Task DirtyTransitionsRequireAnExplicitDecision(string decision)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        Task<bool>? pending = null;
        await component.InvokeAsync(() => { pending = component.Instance.ResolvePendingAsync(); }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(pending!.IsCompleted).IsFalse();
        await Assert.That(component.FindAll("[data-developer-resolution]")).Count().IsEqualTo(1);
        await Click(component, "developer-resolve-" + decision).ConfigureAwait(continueOnCapturedContext: true);
        bool allowed = await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(allowed).IsEqualTo(decision != "stay");
        await Assert.That(form.Snapshot().Values.ContainsKey("hostname")).IsEqualTo(decision == "apply");
        await Assert.That(component.Instance.IsDirty).IsEqualTo(decision == "stay");
        await Assert.That(engine.Active).IsEqualTo(decision != "discard");
    }

    [Test]
    public async Task PreferencesPreservePendingTextAndPreviewAuthority()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        JsonNode definition = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        definition["locales"] = new JsonArray("ar", "en");
        definition["localization"] = JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        using var form = new DefinitionFormModel(
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(definition.ToJsonString())).Preparation,
            DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.SelectLocale("en");
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetAllSectionsExpanded(expanded: true)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SelectLocale("ar")).ConfigureAwait(continueOnCapturedContext: true);
        await engine.MetadataChanged.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.Form, form))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(engine.MetadataLocale).IsEqualTo("ar");
        await Assert.That(engine.MetadataPhrases).IsNotNull();
        foreach (string key in new[] { "Find", "next", "previous", "all", "match case", "regexp", "by word", "replace", "replace all", "close", "Completions" })
            await Assert.That(engine.MetadataPhrases!.ContainsKey(key)).IsTrue();
        await Assert.That(engine.CurrentText).IsEqualTo(Pending);
        await Assert.That(component.Instance.IsDirty).IsTrue();
        await Assert.That(component.FindAll("[data-developer-preview]")).Count().IsEqualTo(1);
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("pending.test");
    }

    [Test]
    public async Task SameVersionMetadataDoesNotInvalidateThePreview()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Instance.OnEditorChangedAsync(generation: engine.Generation, version: engine.Version, dirty: false, historyLimited: true)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Instance.IsDirty).IsTrue();
        await Assert.That(component.FindAll("[data-developer-history-limited]")).Count().IsEqualTo(1);
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("pending.test");
    }

    [Test]
    public async Task AChangedJsVersionCannotApplyAnOlderCandidate()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        engine.AdvanceWithoutNotification(Pending.Replace(oldValue: "pending.test", newValue: "racing.test", StringComparison.Ordinal));
        long revision = form.InputRevision;
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await Assert.That(component.Instance.IsDirty).IsTrue();
        await Assert.That(engine.CurrentText).Contains("racing.test");
    }

    [Test]
    public async Task RevocationWhileApplyIsFrozenCannotCommitOrResurrectTheEditor()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        engine.FreezeRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task applying = actions.Start(async () =>
            await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true));
        await engine.FreezeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: false)).ConfigureAwait(continueOnCapturedContext: true);
        engine.FreezeRelease.TrySetResult();
        await applying.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(component.Instance.HasWork).IsFalse();
    }

    [Test]
    public async Task ObserverFailureAfterCommitIsSuccessfulAndKeepsTheSameModel()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        form.InputChanged += (_, _) => throw new InvalidOperationException("synthetic-observer-failure");
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("pending.test");
        await Assert.That(component.Find("[data-developer-status]").GetAttribute("data-code")).IsEqualTo("developer-applied");
        await Assert.That(component.Instance.IsDirty).IsFalse();
        await Assert.That(engine.CurrentText).IsEqualTo(Pending);
    }

    [Test]
    [Arguments("merge")]
    [Arguments("replace")]
    public async Task EnvironmentMissingKeysHaveExactMergeOrOmissionMeaning(string mode)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(EnvironmentDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(["mode"], "cluster");
        form.EditValue(["replicas"], "true");
        form.EditValue(["hostname"], "retained.test");
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form, "environment");
        await component.Find("[data-developer-representation]").ChangeAsync(new ChangeEventArgs { Value = "environment" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-developer-mode]").ChangeAsync(new ChangeEventArgs { Value = mode }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => engine.ChangeAsync("HOST=changed.test\n")).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-developer-change='Omit']").Count > 0).IsEqualTo(mode == "replace");
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("changed.test");
        await Assert.That(form.Snapshot().Values.ContainsKey("replicas")).IsEqualTo(mode == "merge");
        await Assert.That(form.Snapshot().Omitted.Contains(DefinitionPath.Parse("/replicas"))).IsEqualTo(mode == "replace");
        await Assert.That(form.Snapshot().Values["mode"].GetString()).IsEqualTo("cluster");
    }

    [Test]
    public async Task EnvironmentFormatNormalizesWithoutChangingEmptyAndBooleanValues()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(EnvironmentDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(["mode"], "cluster");
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form, "environment");
        await component.Find("[data-developer-representation]").ChangeAsync(new ChangeEventArgs { Value = "environment" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => engine.ChangeAsync("\uFEFF# source comment\r\nPLAIN=\"\"\r\nREPLICAS=true\r\nHOST=formatted.test\r\n")).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await Click(component, "developer-format").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(engine.CurrentText).DoesNotContain("\r");
        await Assert.That(engine.CurrentText).DoesNotContain("\uFEFF");
        await Assert.That(engine.CurrentText).DoesNotContain("# source comment");
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["plain"].GetString()).IsEqualTo("");
        await Assert.That(form.Snapshot().Values["replicas"].GetBoolean()).IsTrue();
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("formatted.test");
    }

    [Test]
    public async Task DiagnosticsRemainBoundedAndValueFree()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(EnvironmentDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(["mode"], "single");
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form, "environment");
        await component.Find("[data-developer-representation]").ChangeAsync(new ChangeEventArgs { Value = "environment" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => engine.ChangeAsync(string.Join('\n',
            Enumerable.Range(start: 0, count: 105).Select(index => $"UNKNOWN{index}=synthetic-private-sentinel")))).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-developer-diagnostic]")).Count().IsEqualTo(100);
        await Assert.That(component.FindAll("[data-developer-diagnostics-truncated]")).Count().IsEqualTo(1);
        await Assert.That(component.Markup).DoesNotContain("synthetic-private-sentinel");
        await Assert.That(form.Snapshot().Values.ContainsKey("hostname")).IsFalse();
    }

    [Test]
    public async Task ModeLabelsAreLocalizedWithoutChangingMachineIdentifiers()
    {
        await Assert.That(ConfigurationDeveloper.ModeLabel(developer: false, "en")).IsNotEqualTo(ConfigurationDeveloper.ModeLabel(developer: false, "ar"));
        await Assert.That(ConfigurationDeveloper.ModeLabel(developer: true, "en")).IsNotEqualTo(ConfigurationDeveloper.ModeLabel(developer: true, "ar"));
    }
}
