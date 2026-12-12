namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;

internal sealed class BrowserMaskedChoiceTests
{
    [Test]
    [Arguments("sensitive")]
    [Arguments("secret")]
    public async Task MaskedChoicesOfferReplacementsWithoutRetainingTheSelectedAnswer(string sensitivity)
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(source, name: "protectedChoice", schema: $$$"""
            {"type":"string","enum":["alpha","beta"],"title":"Protected choice",
             "x-configurator":{"sensitivity":"{{{sensitivity}}}","detail":"basic"}}
            """);
        source["configuration"]!["required"]!.AsArray().Add("protectedChoice");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var workspace = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.SetSecretConsentAsync(workspace, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        var form = workspace.FindComponents<ConfigurationField>()[0].Instance.Form;
        await workspace.InvokeAsync(() => form.EditValue(["protectedChoice"], "beta")).ConfigureAwait(continueOnCapturedContext: true);
        var component = workspace.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["protectedChoice"]));
        var chooser = component.FindComponent<MudSelect<string>>().Instance;
        await Assert.That(component.Find("input").GetAttribute("aria-required")).IsEqualTo("true");
        await component.Find("input").BlurAsync(new FocusEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("input").GetAttribute("aria-invalid")).IsEqualTo("false");
        await Assert.That(chooser.Value).IsEqualTo("");
        await Assert.That(component.FindAll("input").Any(input => input.GetAttribute("value") is "beta" or "1")).IsFalse();
        var retired = chooser.ValueChanged;
        await component.InvokeAsync(() => retired.InvokeAsync("1")).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await Assert.That(ReferenceEquals(objA: component.FindComponent<MudSelect<string>>().Instance, objB: chooser)).IsFalse();
        await Assert.That(component.FindComponent<MudSelect<string>>().Instance.Value).IsEqualTo("");
        await component.InvokeAsync(() => retired.InvokeAsync("0")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["protectedChoice"].GetString()).IsEqualTo("beta");
        await component.InvokeAsync(() => component.FindComponent<MudSelect<string>>().Instance.ValueChanged.InvokeAsync("0")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["protectedChoice"].GetString()).IsEqualTo("alpha");
        await Assert.That(component.FindComponent<MudSelect<string>>().Instance.Value).IsEqualTo("");
        await Assert.That(component.FindAll("input").Any(input => input.GetAttribute("value") is "alpha" or "0")).IsFalse();
        if (sensitivity == "secret")
        {
            var beforeRevoke = component.FindComponent<MudSelect<string>>().Instance.ValueChanged;
            await component.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: false)).ConfigureAwait(continueOnCapturedContext: true);
            component.Render();
            await Assert.That(component.FindComponents<MudSelect<string>>()).IsEmpty();
            await component.InvokeAsync(() => beforeRevoke.InvokeAsync("1")).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(form.Snapshot().Values.ContainsKey("protectedChoice")).IsFalse();
        }
    }
}
