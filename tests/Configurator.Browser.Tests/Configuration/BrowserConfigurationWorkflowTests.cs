namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Resources;
using Configurator.Browser.Services;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

internal sealed class BrowserConfigurationWorkflowTests
{
    [Test]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task OutputVisibilityNoticeFollowsTheExistingPreviewState(string locale)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(BrowserFixture.Definition.Preparation);
        var metadata = new DefinitionPreparationMetadata
        {
            Succeeded = true,
            ArtifactId = "synthetic-preview",
            FileName = "synthetic.json",
            MediaType = "application/json",
            Digest = ArtifactDigest.Compute("{}"u8),
            InputRevision = form.InputRevision,
            DiagnosticCodes = []
        };
        var component = context.Render<ConfigurationFiles>(parameters => parameters
            .Add(item => item.Metadata, metadata)
            .Add(item => item.Form, form)
            .Add(item => item.Locale, locale));

        await Assert.That(component.Find("p").TextContent).Contains(BrowserStrings.Get(key: "PrivateOutputHidden", locale: locale));
        await Assert.That(component.Find("pre").HasAttribute("hidden")).IsTrue();

        component.Render(parameters => parameters.Add(item => item.Revealed, value: true));
        await Assert.That(component.Find("p").TextContent).Contains(BrowserStrings.Get(key: "PrivateOutputRevealed", locale: locale));
        await Assert.That(component.Find("[data-action='reveal-file']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(component.Find("pre").HasAttribute("hidden")).IsFalse();

        component.Render(parameters => parameters.Add(item => item.Revealed, value: false));
        await Assert.That(component.Find("p").TextContent).Contains(BrowserStrings.Get(key: "PrivateOutputHidden", locale: locale));
        await Assert.That(component.Find("[data-action='reveal-file']").GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(component.Find("pre").HasAttribute("hidden")).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RetiringEditorDismissesPendingClearDecision(bool dispose)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var confirmation = new DiscardPrompt(context);
        var host = context.Render<CascadingValue<bool>>(parameters => parameters
            .Add(item => item.Value, value: true)
            .Add(item => item.ChildContent, builder =>
            {
                builder.OpenComponent<ConfigurationEditor>(0);
                builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), BrowserFixture.Definition);
                builder.CloseComponent();
            }));
        var component = host.FindComponent<ConfigurationEditor>();
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        Task clearing = component.Find("#clear-workspace").ClickAsync(new MouseEventArgs());
        await confirmation.Opened.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            if (dispose) host.Render(parameters => parameters.Add(item => item.Value, value: true).Add(item => item.ChildContent, (RenderFragment?)null));
            else component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
            await clearing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(confirmation.IsOpen).IsFalse();
        }
        finally
        {
            if (confirmation.IsOpen) await confirmation.DecideAsync(discard: false).ConfigureAwait(continueOnCapturedContext: true);
            await clearing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task ClearDecisionRetiresBeforeReplacementWorkspaceCanBeEdited()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var confirmation = new DiscardPrompt(context);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "original.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        Task clearing = component.Find("#clear-workspace").ClickAsync(new MouseEventArgs());
        await confirmation.Opened.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
        await clearing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "replacement.test" }).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionFormModel replacement = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        await Assert.That(confirmation.IsOpen).IsFalse();
        await Assert.That(replacement.Snapshot().Values["hostname"].GetString()).IsEqualTo("replacement.test");
        await Assert.That(component.Find(".configuration-editor__controls").HasAttribute("disabled")).IsFalse();
    }

    [Test]
    public async Task InactiveInvalidDraftStillRequiresLossConfirmation()
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        source["configuration"] = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
          "enabled":{"type":"boolean","x-configurator":{"initialValue":false,"sensitivity":"public"}},
          "attempts":{"type":"integer","x-configurator":{"sensitivity":"public",
            "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}}}}
        """);
        source.AsObject().Remove("presentation");
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = new JsonArray("predicate.root", "projection.literal", "schema.boolean", "schema.integer", "schema.object", "values.initial");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var confirmation = new DiscardPrompt(context);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "enabled", value: "true").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='attempts'] input").InputAsync(new ChangeEventArgs { Value = "unfinished-number" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.ResetValue(["enabled"])).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(form.HasInputErrors).IsFalse();
        await Assert.That(form.ReadDraftText(["attempts"])).IsEqualTo("unfinished-number");
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);

        Task clearing = component.Find("#clear-workspace").ClickAsync(new MouseEventArgs());
        await confirmation.DecideAsync(discard: false).ConfigureAwait(continueOnCapturedContext: true);
        await clearing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(confirmation.Count).IsEqualTo(1);
        await Assert.That(form.ReadDraftText(["attempts"])).IsEqualTo("unfinished-number");
    }

    [Test]
    public async Task CleanWorkspaceNavigationDoesNotAskForLossConfirmation()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        var navigation = context.Services.GetRequiredService<BrowserNavigationState>();
        int confirmations = 0;
        bool left = false;
        await Assert.That(navigation.IsActive).IsTrue();

        await component.InvokeAsync(async () => left = await navigation.TryLeaveAsync(() =>
        {
            confirmations++;
            return Task.FromResult(result: false);
        }).ConfigureAwait(continueOnCapturedContext: true)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(left).IsTrue();
        await Assert.That(confirmations).IsEqualTo(0);
        await Assert.That(navigation.IsActive).IsFalse();
    }

    [Test]
    public async Task ReviewDistinguishesOrdinaryBlockersFromSecretDeferredReadiness()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        source["configuration"]!["properties"]!["optionalSetting"] = JsonNode.Parse(
            """{"type":"string","x-configurator":{"sensitivity":"public"}}""");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;

        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-review-readiness]").GetAttribute("data-review-readiness"))
            .IsEqualTo("blocked");
        await Assert.That(component.Find("[data-review-optional-missing]").GetAttribute("data-review-optional-missing"))
            .IsEqualTo("1");
        await Assert.That(component.FindAll("[data-action='prepare-reviewed']")).IsEmpty();
        await Assert.That(component.FindAll("[data-action='prepare-reviewed-draft']")).IsEmpty();
        await Assert.That(component.FindAll("[data-correction='hostname']").Count).IsGreaterThan(0);
        await Assert.That(form.InputRevision).IsEqualTo(revision);

        await component.Find("[data-correction='hostname']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-action='return-to-review']").Count).IsEqualTo(1);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        revision = form.InputRevision;
        await component.Find("[data-action='return-to-review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-review-readiness]").GetAttribute("data-review-readiness"))
            .IsEqualTo("deferred");
        await Assert.That(component.FindAll("[data-action='prepare-reviewed']")).IsEmpty();
        await Assert.That(component.Find("[data-action='prepare-reviewed-draft']").HasAttribute("disabled")).IsFalse();
        await Assert.That(form.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
        await Assert.That(form.InputRevision).IsEqualTo(revision);

        await component.Find("[data-action='prepare-reviewed-draft']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-readiness='draft']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-completion-required='true']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-readiness='complete']")).IsEmpty();
        DefinitionPreparationMetadata prepared = component.FindComponent<ConfigurationFiles>().Instance.Metadata;
        await Assert.That(prepared.IsDraft).IsTrue();
        await Assert.That(prepared.Completions.Single())
            .IsEqualTo(new DefinitionDraftCompletion(ArtifactId: "config", FieldPath: "/credential", OutputPath: "/credential"));

        await component.Find("#prepare-complete").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindComponents<ConfigurationFiles>()).IsEmpty();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task ClearConfirmsOnlyWhenItWouldDiscardWorkAndCancellationPreservesIt()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var confirmation = new DiscardPrompt(context);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);

        await component.Find("#clear-workspace").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(confirmation.Count).IsEqualTo(0);
        await component.Find("[data-action='start-workspace']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);

        Task cancelled = component.Find("#clear-workspace").ClickAsync(new MouseEventArgs());
        await confirmation.DecideAsync(discard: false).ConfigureAwait(continueOnCapturedContext: true);
        await cancelled.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(confirmation.Count).IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("retained.test");
        await Assert.That(component.Find(".configuration-editor__controls").HasAttribute("disabled")).IsFalse();

        Task confirmed = component.Find("#clear-workspace").ClickAsync(new MouseEventArgs());
        await confirmation.DecideAsync(discard: true).ConfigureAwait(continueOnCapturedContext: true);
        await confirmed.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(confirmation.Count).IsEqualTo(2);
        await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("before-entry");
        await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }

    [Test]
    public async Task SupersededCorrectionCannotFocusRetiredPanel()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "original.test" }).ConfigureAwait(continueOnCapturedContext: true);
        var original = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        DefinitionDiagnostic correction = original.Validate().Diagnostics.Single(item => item.FieldId == "credential");
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        EventCallback<DefinitionDiagnostic> retiredCorrection = component.FindComponent<ConfigurationReview>().Instance.CorrectField;

        component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "replacement.test" }).ConfigureAwait(continueOnCapturedContext: true);
        var replacement = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(replacement.InputRevision).IsEqualTo(correction.Location!.InputRevision);
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        int focusCalls = context.JSInterop.Invocations.Count(call =>
            call.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase));

        await component.InvokeAsync(() => retiredCorrection.InvokeAsync(correction)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-workflow-step='review']").GetAttribute("aria-current")).IsEqualTo("step");
        await Assert.That(context.JSInterop.Invocations.Count(call =>
            call.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase))).IsEqualTo(focusCalls);
        await Assert.That(replacement.Snapshot().Values["hostname"].GetString()).IsEqualTo("replacement.test");
        await Assert.That(replacement.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
    }

    [Test]
    public async Task PanelRoundTripPreservesAcceptedAndDraftState()
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(source, name: "attempts",
            schema: """{"type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}}""",
            "schema.integer");
        source["configuration"]!["required"]!.AsArray().Add("attempts");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='attempts'] input").InputAsync(new ChangeEventArgs { Value = "7" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='attempts'] input").InputAsync(new ChangeEventArgs { Value = "unfinished-number" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='credential'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-roundtrip-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        string identity = form.GetEditorIdentity(["attempts"]);

        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-section-panel]")).IsEmpty();
        await Assert.That(component.FindAll("[data-field]")).IsEmpty();
        await Assert.That(component.FindAll("#configuration-review-stage-heading").Count).IsEqualTo(1);
        await Assert.That(form.ReadDraftText(["attempts"])).IsEqualTo("unfinished-number");
        await component.Find("[data-workflow-step='prepare']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("#configuration-review-stage-heading")).IsEmpty();
        await Assert.That(component.FindAll("[data-field]")).IsEmpty();
        await Assert.That(component.FindAll("#prepare-complete").Count).IsEqualTo(1);
        await component.Find("[data-workflow-step='configure']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='attempts'] input").GetAttribute("value")).IsEqualTo("unfinished-number");
        await Assert.That(form.Snapshot().Values["attempts"].GetInt32()).IsEqualTo(7);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("retained.test");
        await Assert.That(form.Snapshot().Values["credential"].GetString()).IsEqualTo("synthetic-roundtrip-secret");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.GetEditorIdentity(["attempts"])).IsEqualTo(identity);
        await Assert.That(form.Definition).IsSameReferenceAs(definition.Preparation);
        await Assert.That(component.FindComponents<ConfigurationField>()[0].Instance.Form).IsSameReferenceAs(form);
    }

    [Test]
    public async Task DraftOrdinaryMissingValueHasConnectedErrorWhileSecretDeferralRemainsValid()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        var hostname = component.Find("[data-field='hostname'] input");
        string errorId = hostname.Id + "-error";
        await Assert.That(hostname.GetAttribute("aria-invalid")).IsEqualTo("true");
        await Assert.That(hostname.GetAttribute("aria-describedby")).Contains(errorId);
        await Assert.That(component.Find($"[id='{errorId}']").TextContent).Contains("value-required");
        await Assert.That(component.FindAll("[data-field='credential'] input")).IsEmpty();
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task DraftAndCompleteUseSharedProjectionAndOnlyExplicitCopyExposesBytes()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var module = context.JSInterop.SetupModule("./js/browser-artifacts.js");
        module.SetupVoid("open", _ => true).SetVoidResult();
        module.Setup<bool>("copy", _ => true).SetResult(result: true);
        module.SetupVoid("invalidate", _ => true).SetVoidResult();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await Assert.That(component.Markup).Contains("Draft");
        await Assert.That(module.Invocations.Count).IsEqualTo(0);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        byte[] draft = (byte[])module.Invocations.Single(call => call.Identifier == "open").Arguments[2]!;
        using JsonDocument draftDocument = JsonDocument.Parse(draft);
        await Assert.That(draftDocument.RootElement.GetProperty("hostname").GetString()).IsEqualTo("example.test");
        await Assert.That(draftDocument.RootElement.GetProperty("credential").GetString()).IsEqualTo("");
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='credential'] input").InputAsync(new() { Value = "synthetic-secret-canary" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await Assert.That(component.Find("pre").TextContent).IsEqualTo("");
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        byte[] complete = (byte[])module.Invocations.Last(call => call.Identifier == "open").Arguments[2]!;
        using JsonDocument completeDocument = JsonDocument.Parse(complete);
        await Assert.That(completeDocument.RootElement.GetProperty("credential").GetString()).IsEqualTo("synthetic-secret-canary");
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "changed.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await Assert.That(module.Invocations.Any(call => call.Identifier == "invalidate")).IsTrue();
    }

    [Test]
    public async Task ClipboardFailureProvidesValueSafeDownloadAlternative()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var module = context.JSInterop.SetupModule("./js/browser-artifacts.js");
        module.Setup<bool>("copy", _ => true).SetResult(result: false);
        module.Setup<bool>("download", _ => true).SetResult(result: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(".configuration-editor__artifact [data-file-status]").GetAttribute("data-file-status"))
            .IsEqualTo("clipboard-unavailable");
        await Assert.That(component.Find(".configuration-editor__artifact [data-action='download-file']").HasAttribute("disabled"))
            .IsFalse();
        await Assert.That(component.Markup).DoesNotContain("example.test");

        await component.Find(".configuration-editor__artifact [data-action='download-file']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(module.Invocations.Count(call => call.Identifier == "download")).IsEqualTo(1);
        await Assert.That(component.Find(".configuration-editor__artifact [data-file-status]").GetAttribute("data-file-status"))
            .IsEqualTo("download-requested");
    }

    [Test]
    public async Task CorrectionRejectsStaleRevisionAfterSameSessionEdit()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        DefinitionDiagnostic staleDiagnostic = form.Validate().Diagnostics.Single(item => item.FieldId == "hostname");

        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "updated.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        EventCallback<DefinitionDiagnostic> reviewCorrection = component.FindComponent<ConfigurationReview>().Instance.CorrectField;

        await component.InvokeAsync(() => reviewCorrection.InvokeAsync(staleDiagnostic)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-workflow-step='review']").GetAttribute("aria-current")).IsEqualTo("step");
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("updated.test");
    }
}
