namespace Configurator.Browser.Tests;

using Bunit;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;

internal sealed partial class BrowserExperienceWorkflowTests
{
    [Test]
    public async Task CallbackFromUnmountedControlCannotEditItsRemountedField()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(Definition().Preparation);
        form.SetDisclosureOverride(FieldDisclosure.Advanced);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        var component = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.Fields, form.Validate().Fields.Where(field => field.Id == DefinitionFieldId.Parse("extra")).ToArray()));
        object callback = component.FindComponent<BrowserCredentialEntryTests.EmittedInputField>().Instance.CaptureInput();
        long revision = form.InputRevision;
        await component.InvokeAsync(() => form.SetDisclosureOverride(FieldDisclosure.Essential)).ConfigureAwait(continueOnCapturedContext: true);
        component.Render();
        await Assert.That(component.FindAll("input")).IsEmpty();
        await component.InvokeAsync(() => form.SetDisclosureOverride(FieldDisclosure.Advanced)).ConfigureAwait(continueOnCapturedContext: true);
        component.Render();
        await Assert.That(component.FindAll("input").Count).IsEqualTo(1);
        await component.InvokeAsync(() => callback switch
        {
            EventCallback<ChangeEventArgs> typed => typed.InvokeAsync(new ChangeEventArgs { Value = "retired-control-input" }),
            EventCallback untyped => untyped.InvokeAsync(new ChangeEventArgs { Value = "retired-control-input" }),
            MulticastDelegate handler => new EventCallbackWorkItem(handler).InvokeAsync(new ChangeEventArgs { Value = "retired-control-input" }),
            _ => throw new InvalidOperationException("input-handler-missing")
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.ContainsKey("extra")).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await component.Find("input").InputAsync(new() { Value = "current-control-input" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["extra"].GetString()).IsEqualTo("current-control-input");
    }

    [Test]
    public async Task QueuedInputFromOneRenderedEditorRetainsEveryAcceptedCharacter()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(Definition().Preparation);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        var component = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.Fields, form.Validate().Fields.Where(field => field.Id == DefinitionFieldId.Parse("options")).ToArray()));
        object callback = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(field => field.Instance.Path.SequenceEqual(["options", "host"])).Instance.CaptureInput();
        foreach (string text in new[] { "e", "ex", "example.test" })
            await component.InvokeAsync(() => callback switch
            {
                EventCallback<ChangeEventArgs> typed => typed.InvokeAsync(new ChangeEventArgs { Value = text }),
                EventCallback untyped => untyped.InvokeAsync(new ChangeEventArgs { Value = text }),
                MulticastDelegate handler => new EventCallbackWorkItem(handler).InvokeAsync(new ChangeEventArgs { Value = text }),
                _ => throw new InvalidOperationException("input-handler-missing")
            }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(3);
        await Assert.That(form.Snapshot().Values["options"].GetProperty("host").GetString()).IsEqualTo("example.test");
    }

    [Test]
    public async Task RapidInputThenBlurDoesNotDuplicateTheAcceptedEdit()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "guided" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        foreach (string text in new[] { "e", "ex", "example.test" })
            await component.Find("[data-field='options.host'] input").InputAsync(new ChangeEventArgs { Value = text }).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await component.Find("[data-field='options.host'] .configuration-field__input")
            .ChangeAsync(new ChangeEventArgs { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["options"].GetProperty("host").GetString()).IsEqualTo("example.test");
        await component.Find("[data-field='options.host'] input").InputAsync(new ChangeEventArgs { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
    }
}
