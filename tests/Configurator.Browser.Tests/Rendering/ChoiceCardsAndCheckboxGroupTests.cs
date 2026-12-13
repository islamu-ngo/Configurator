namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

internal sealed class ChoiceCardsAndCheckboxGroupTests
{
    private static readonly string[] s_emailAndSms = ["email", "sms"];
    private static readonly string[] s_smsOnly = ["sms"];
    private static readonly string[] s_constraintTargets = ["/mode", "/label"];

    [Test]
    public async Task ChoiceCardsUseNativeRadiosInLabelledCardsAndDiscloseWithoutMovingFocus()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        IElement group = component.Find("[data-field='plan'] fieldset[data-widget='choice-cards']");
        await Assert.That(group.QuerySelector("legend")!.TextContent).Contains("Plan");
        IElement[] cards = group.QuerySelectorAll("label[data-choice-card]").ToArray();
        await Assert.That(cards.Length).IsEqualTo(2);
        foreach (IElement card in cards)
        {
            await Assert.That(card.QuerySelectorAll("input[type='radio']").Length).IsEqualTo(1);
            await Assert.That(card.QuerySelector("[data-choice-explanation]")!.TextContent.Length).IsGreaterThan(0);
            await Assert.That(card.GetAttribute("data-selected")).IsEqualTo("false");
        }
        await Assert.That(component.FindAll("[data-field='premiumNote']")).IsEmpty();

        int invocations = context.JSInterop.Invocations.Count;
        await cards[1].QuerySelector("input[type='radio']")!.ChangeAsync(new ChangeEventArgs { Value = "1" }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(form.Snapshot().Values["plan"].GetString()).IsEqualTo("premium");
        IElement selected = component.Find("[data-field='plan'] label[data-choice-card='1']");
        await Assert.That(selected.GetAttribute("data-selected")).IsEqualTo("true");
        await Assert.That(selected.QuerySelector("input[type='radio']")!.HasAttribute("checked")).IsTrue();
        await Assert.That(selected.QuerySelector("[data-choice-selected-indicator]")!.TextContent.Trim().Length).IsGreaterThan(0);
        await Assert.That(component.FindAll("[data-field='plan'] [data-choice-selected-indicator]").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-field='premiumNote']").Count).IsEqualTo(1);
        await Assert.That(context.JSInterop.Invocations.Skip(invocations)
            .Any(call => call.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase))).IsFalse();
    }

    [Test]
    public async Task CheckboxGroupTogglesUniqueEnumerationValuesWithLabelledNativeCheckboxes()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        IElement group = component.Find("[data-field='channels'] fieldset[data-widget='checkbox-group']");
        await Assert.That(group.QuerySelector("legend")!.TextContent).Contains("Channels");
        IElement[] boxes = group.QuerySelectorAll("label input[type='checkbox']").ToArray();
        await Assert.That(boxes.Length).IsEqualTo(3);
        await Assert.That(boxes.All(box => box.ParentElement!.TextContent.Trim().Length > 0)).IsTrue();

        await Checkbox(component, "email").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Checkbox(component, "sms").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Checkbox(component, "email").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Values(form)).IsEquivalentTo(s_emailAndSms);
        await Assert.That(Checkbox(component, "sms").HasAttribute("checked")).IsTrue();

        await Checkbox(component, "email").ChangeAsync(new ChangeEventArgs { Value = false }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Values(form)).IsEquivalentTo(s_smsOnly);
        await Assert.That(Checkbox(component, "email").HasAttribute("checked")).IsFalse();
        await Assert.That(form.Validate().Diagnostics.Any(item => item.FieldId == "channels")).IsFalse();
    }

    [Test]
    public async Task ErrorSummaryLinksEveryCrossFieldConstraintTargetAndMarksTargetsInvalid()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SetValue(["label"], JsonSerializer.SerializeToElement("draft"))).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true))).ConfigureAwait(continueOnCapturedContext: true);

        IElement relationship = component.Find("[data-error-summary] [data-error-summary-constraint='required-mode']");
        await Assert.That(relationship.TextContent).Contains("Choose the mode.");
        IElement[] links = relationship.QuerySelectorAll("[data-error-summary-target]").ToArray();
        await Assert.That(links.Select(link => link.GetAttribute("data-error-summary-target")!))
            .IsEquivalentTo(s_constraintTargets);

        IElement input = component.Find("[data-field='label'] input");
        await Assert.That(input.GetAttribute("aria-invalid")).IsEqualTo("true");
        string describedBy = input.GetAttribute("aria-describedby")!;
        string errorId = describedBy.Split(' ').Single(id => id.EndsWith("-error", StringComparison.Ordinal));
        await Assert.That(component.Find("#" + errorId).TextContent).Contains("Choose the mode.");

        await links.Single(link => link.GetAttribute("data-error-summary-target") == "/label").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        var target = component.FindComponents<ConfigurationField>().Single(field => string.Join('.', field.Instance.Path) == "label");
        await Assert.That(target.Instance.FocusFirstControl).IsTrue();
    }

    [Test]
    public async Task FreshlyDisclosedFieldWaitsForBlurBeforeShowingInlineRequiredCorrection()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SetValue(["label"], JsonSerializer.SerializeToElement("ready"))).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true))).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(ModeInput(component).GetAttribute("aria-invalid")).IsEqualTo("false");
        await Assert.That(ModeError(component)).IsEqualTo(string.Empty);

        await component.Find("[data-field='mode']").FocusOutAsync(new FocusEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(ModeInput(component).GetAttribute("aria-invalid")).IsEqualTo("true");
        await Assert.That(ModeError(component).Length).IsGreaterThan(0);
        await Assert.That(form.Validate().IsReady).IsFalse();
    }

    [Test]
    public async Task SubmissionRevealsUntouchedDisclosedCorrection()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SetValue(["label"], JsonSerializer.SerializeToElement("ready"))).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.GetFieldValidation(["mode"]).Reasons.Contains(DefinitionFieldCorrectionReason.Required)).IsFalse();

        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(form.GetFieldValidation(["mode"]).Reasons.Contains(DefinitionFieldCorrectionReason.Required)).IsTrue();
        await Assert.That(ModeInput(component).GetAttribute("aria-invalid")).IsEqualTo("true");
        await Assert.That(ModeError(component).Length).IsGreaterThan(0);
    }

    [Test]
    public async Task ArabicRightToLeftRenderingKeepsAnswersOutOfInteropAndSecretsLocked()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.SwitchLocaleAsync(context, component, "ar").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(form.Locale).IsEqualTo("ar");
        await Assert.That(component.FindAll("[dir='rtl']").Count).IsGreaterThan(0);
        await Assert.That(component.Find("[data-field='plan'] fieldset[data-widget='choice-cards'] legend").TextContent).Contains("الخطة");
        await Assert.That(component.Find("[data-field='channels'] fieldset[data-widget='checkbox-group'] legend").TextContent).Contains("القنوات");

        await component.Find("[data-field='plan'] label[data-choice-card='1'] input").ChangeAsync(new ChangeEventArgs { Value = "1" }).ConfigureAwait(continueOnCapturedContext: true);
        await Checkbox(component, "push").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetValue(["label"], JsonSerializer.SerializeToElement("draft"))).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true))).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-error-summary] [data-error-summary-constraint='required-mode']").TextContent).Contains("اختر الوضع.");
        await Assert.That(form.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
        await Assert.That(context.JSInterop.Invocations.Any(call =>
            call.Identifier.Contains("fetch", StringComparison.OrdinalIgnoreCase) ||
            call.Arguments.Any(argument => argument?.ToString() is { } text &&
                (text.Contains("premium", StringComparison.Ordinal) || text.Contains("push", StringComparison.Ordinal) ||
                 text.Contains("draft", StringComparison.Ordinal))))).IsFalse();
    }

    private static IElement Checkbox<T>(IRenderedComponent<T> component, string value) where T : class, IComponent =>
        component.Find($"[data-field='channels'] input[type='checkbox'][data-choice-value='{value}']");

    private static IElement ModeInput<T>(IRenderedComponent<T> component) where T : class, IComponent =>
        component.Find("[data-field='mode'] input");

    private static string ModeError<T>(IRenderedComponent<T> component) where T : class, IComponent
    {
        string describedBy = ModeInput(component).GetAttribute("aria-describedby")!;
        string errorId = describedBy.Split(' ').Single(id => id.EndsWith("-error", StringComparison.Ordinal));
        return component.FindAll("#" + errorId).SingleOrDefault()?.TextContent.Trim() ?? string.Empty;
    }

    private static string[] Values(DefinitionFormModel form) =>
        form.Snapshot().Values["channels"].EnumerateArray().Select(item => item.GetString()!).ToArray();

    private static Definition Definition() => DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes("""
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"6a3c0b0e-37a5-4d4b-9f0f-2f6b8c3e5d11","revision":1},
         "project":{"id":"choice-widgets","name":"Choice widgets"},"applicationVersions":["1"],
         "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
           "/configuration/properties/plan/title":"الخطة",
           "/configuration/properties/channels/title":"القنوات",
           "/configuration/x-configurator/constraints/0/title":"راجع الوضع",
           "/configuration/x-configurator/constraints/0/message":"اختر الوضع."
         } } } },
         "configuration":{"type":"object","additionalProperties":false,
         "x-configurator":{"sensitivity":"public","constraints":[
           {"id":"required-mode","severity":"error","title":"Review mode","message":"Choose the mode.",
            "targets":["/mode","/label"],
            "when":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true},
            "assert":{"op":"equals","reference":{"scope":"root","path":"/label"},"value":"ready"}}]},
         "properties":{
           "plan":{"type":"string","title":"Plan","enum":["standard","premium"],"x-configurator":{"sensitivity":"public","widget":"choice-cards",
             "choices":[{"value":"standard","label":"Standard","explanation":"Shared capacity."},
                        {"value":"premium","label":"Premium","explanation":"Dedicated capacity."}]}},
           "premiumNote":{"type":"string","title":"Premium note","x-configurator":{
             "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/plan"},"value":"premium"}}},
           "channels":{"type":"array","title":"Channels","uniqueItems":true,
             "items":{"type":"string","enum":["email","sms","push"],"x-configurator":{"sensitivity":"public"}},
             "x-configurator":{"sensitivity":"public","widget":"checkbox-group"}},
           "enabled":{"type":"boolean","x-configurator":{"sensitivity":"public","initialValue":false}},
           "mode":{"type":"string","x-configurator":{
             "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true},
             "requiredWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}},
           "label":{"type":"string"}
         }},"outputs":{"config.json":{"format":"json"}}}
        """));
}
