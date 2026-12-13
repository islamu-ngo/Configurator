namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed class BrowserTypedPrivacyTests
{
    [Test]
    public async Task VisibleChoicesPreserveEmptyStringFalseAndAbsence()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, WithField(name: "emptyChoice", schema: """
            {"type":"string","title":"Empty choice","enum":["","other"],"x-configurator":{"sensitivity":"public","detail":"standard"}}
            """)));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SetDisclosureOverride(FieldDisclosure.Guided)).ConfigureAwait(continueOnCapturedContext: true);
        async Task ClearAsync(string field) => await component.InvokeAsync(() =>
        {
            var editor = component.FindComponents<ConfigurationField>().Single(item => string.Join('.', item.Instance.Path) == field);
            return field == "replicas"
                ? editor.FindComponent<MudBlazor.MudRadioGroup<string>>().Instance.ValueChanged.InvokeAsync(string.Empty)
                : editor.FindComponent<MudBlazor.MudSelect<string>>().Instance.ValueChanged.InvokeAsync(string.Empty);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "emptyChoice", value: string.Empty).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["emptyChoice"].GetString()).IsEqualTo("");
        await ClearAsync("emptyChoice").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.ContainsKey("emptyChoice")).IsFalse();
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "cluster").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "replicas", value: "false").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["replicas"].GetBoolean()).IsFalse();
        var control = component.Find("[data-field='replicas'] [role=radiogroup]");
        string labelId = control.GetAttribute("aria-labelledby")!;
        await Assert.That(component.Find("#" + labelId).TextContent).IsNotEmpty();
        await ClearAsync("replicas").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.ContainsKey("replicas")).IsFalse();
    }

    [Test]
    public async Task EmptyEnumSelectionAndAccessibleOmissionHaveDistinctIdentities()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, WithField(name: "emptyChoice", schema: """
            {"type":"string","title":"Empty choice","enum":["","other"],"x-configurator":{"sensitivity":"public","detail":"standard"}}
            """)));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        var editor = component.FindComponents<ConfigurationField>().Single(item => item.Instance.Path.SequenceEqual(["emptyChoice"]));
        var options = editor.FindComponents<MudBlazor.MudSelectItem<string>>();
        await Assert.That(options[0].Instance.Value).IsNotEqualTo(options[1].Instance.Value);
        await component.InvokeAsync(() => editor.FindComponent<MudBlazor.MudSelect<string>>().Instance.ValueChanged.InvokeAsync(options[1].Instance.Value)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["emptyChoice"].GetRawText()).IsEqualTo("\"\"");
        var omit = await BrowserFixture.OpenOmissionAsync(context, component, "emptyChoice").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(omit.GetAttribute("aria-label")).IsEqualTo("Omit Empty choice");
        await Assert.That(omit.GetAttribute("role")).IsEqualTo("menuitem");
        await omit.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.ContainsKey("emptyChoice")).IsFalse();
        await Assert.That(editor.FindComponent<MudBlazor.MudSelect<string>>().Instance.Value).IsEqualTo("");
    }

    [Test]
    public async Task NestedSecretOmissionStaysAbsentAndOrdinaryEmptyStringStaysSupplied()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, WithField(name: "settings", schema: """
            {"type":"object","title":"Settings","additionalProperties":false,"x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
              "ordinary":{"type":"string","title":"Ordinary setting","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "secret":{"type":"string","title":"Secret setting","x-configurator":{"sensitivity":"secret","detail":"standard"}}}}
            """)));
        await component.Find("[data-field='settings.ordinary'] input").InputAsync(new ChangeEventArgs { Value = "erase" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='settings.ordinary'] input").InputAsync(new ChangeEventArgs { Value = "" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.Snapshot().Values["settings"].GetProperty("ordinary").GetRawText()).IsEqualTo("\"\"");
        var (secretMenu, secretIdentity) = await BrowserFixture.OpenFieldActionsAsync(context, component, "settings.secret").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(secretMenu.FindAll("[data-action='copy-wire-key']")).Count().IsEqualTo(1);
        await Assert.That(secretMenu.FindAll($"[data-omit-owner='{secretIdentity}']")).IsEmpty();
        await Assert.That(secretMenu.Find("[data-action='reset']").ClassList).Contains("mud-disabled");
        await BrowserFixture.OmitAsync(context, component, "settings.ordinary").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["settings"].GetRawText()).IsEqualTo("{}");
    }

    [Test]
    public async Task RejectedNestedEditFencesImportBeforeAnyTypedValueExists()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, WithField(name: "settings", schema: """
            {"type":"object","title":"Settings","additionalProperties":false,"x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
              "enabled":{"type":"boolean","title":"Enabled","x-configurator":{"sensitivity":"sensitive","detail":"standard"}}}}
            """)));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long before = form.InputRevision;
        var read = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportResult> import = form.ImportAsync("config", _ =>
        {
            entered.SetResult();
            return read.Task;
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='settings.enabled'] input").InputAsync(new ChangeEventArgs { Value = "invalid" }).ConfigureAwait(continueOnCapturedContext: true);
        read.SetResult("""{"mode":"single","hostname":"late.example","credential":"synthetic"}"""u8.ToArray());
        await Assert.That(form.InputRevision).IsEqualTo(before + 1);
        await Assert.That(form.HasInputErrors).IsTrue();
        await Assert.That((await import.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo("import-stale");
    }

    [Test]
    public async Task LocallyCompiledNestedSecretsRequireConsentAndRevocationClearsOutput()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(new BrowserDefinitionRegistry([]), javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(BrowserDefinitionSourceTests.AuthoringJson));
        Definition definition = await source.ReadLocalAsync(input).ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await component.Find("[data-field='HOST'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='settings.secret'] input")).IsEmpty();
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='settings.secret'] input").InputAsync(new() { Value = "synthetic-local-nested-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["settings"].TryGetProperty("secret", out _)).IsFalse();
        await Assert.That(component.Markup).DoesNotContain("synthetic-local-nested-secret");
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await Assert.That(context.JSInterop.Invocations.Any(invocation => invocation.Identifier is "fetchDefinition" or "retainDefinition")).IsFalse();
    }

    [Test]
    public async Task SensitiveChildrenAreMaskedButEditableWithoutSecretConsent()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, WithField(name: "settings", schema: """
            {"type":"object","title":"Settings","additionalProperties":false,"x-configurator":{"sensitivity":"sensitive","detail":"standard"},"properties":{
              "ordinary":{"type":"string","title":"Private setting","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "secret":{"type":"string","title":"Secret setting","x-configurator":{"sensitivity":"secret","detail":"standard"}}}}
            """)));
        var ordinary = component.Find("[data-field='settings.ordinary'] input");
        await Assert.That(ordinary.GetAttribute("type")).IsEqualTo("password");
        await Assert.That(ordinary.HasAttribute("disabled")).IsFalse();
        await ordinary.InputAsync(new() { Value = "synthetic-private-value" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='settings.secret'] input")).IsEmpty();
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='settings.secret'] input").InputAsync(new() { Value = "synthetic-nested-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.Snapshot().Values["settings"].GetProperty("ordinary").GetString()).IsEqualTo("synthetic-private-value");
        await Assert.That(form.Snapshot().Values["settings"].TryGetProperty("secret", out _)).IsFalse();
        await Assert.That(component.Markup).DoesNotContain("synthetic-nested-secret");
    }

    [Test]
    public async Task TypedFalseAndExplicitEmptyCollectionsRemainDistinctFromAbsence()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, WithField(name: "settings", schema: """
            {"type":"object","title":"Settings","additionalProperties":false,"x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
              "enabled":{"type":"boolean","title":"Enabled","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "names":{"type":"array","title":"Names","x-configurator":{"sensitivity":"public","detail":"standard"},
                "items":{"type":"string","x-configurator":{"sensitivity":"public"}},"maxItems":3}}}
            """, "schema.array", "schema.bounds")));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.Snapshot().Values.ContainsKey("settings")).IsFalse();
        await BrowserFixture.NotifyChoiceAsync(component, @field: "settings.enabled", value: "false").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["settings"].GetProperty("enabled").GetBoolean()).IsFalse();
        await BrowserFixture.NotifyChoiceAsync(component, @field: "settings.enabled", value: "").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["settings"].EnumerateObject().Count()).IsEqualTo(0);
        await component.Find("[data-field='settings.names'] [data-action='supply-list']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        JsonElement settings = form.Snapshot().Values["settings"];
        await Assert.That(settings.GetProperty("names").ValueKind).IsEqualTo(JsonValueKind.Array);
        await Assert.That(settings.GetProperty("names").GetArrayLength()).IsEqualTo(0);
    }

    [Test]
    public async Task SuppliedOptionalCompoundWithRequiredSecretOffersDraftOrConsentRecovery()
    {
        JsonNode document = JsonNode.Parse(WithField(name: "settings", schema: """
            {"type":"object","title":"Settings","additionalProperties":false,"required":["secret"],
             "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
              "ordinary":{"type":"string","title":"Ordinary setting","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "secret":{"type":"string","title":"Required secret","x-configurator":{"sensitivity":"secret","detail":"standard"}}}}
            """).CanonicalBytes.Span)!;
        document["configuration"]!["properties"]!.AsObject().Remove("credential");
        document["configuration"]!["required"] = new JsonArray("mode", "replicas", "hostname");
        var members = document["artifacts"]![0]!["projection"]!["members"]!.AsObject();
        members.Remove("credential");
        members["settings"] = JsonNode.Parse("""{"op":"copy","reference":{"scope":"root","path":"/settings"}}""");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='settings.ordinary'] input").InputAsync(new() { Value = "synthetic-ordinary-setting" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-action='enable-secret-entry']")).Count().IsEqualTo(1);
        await component.Find("[data-action='enable-secret-entry']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='settings.secret'] input").InputAsync(new() { Value = "synthetic-compound-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await Assert.That(component.Find(".configuration-editor__artifact [data-prepared-file]").GetAttribute("data-readiness")).IsEqualTo("complete");
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await Assert.That(component.Markup).DoesNotContain("synthetic-compound-secret");
    }

    private static Definition WithField(string name, string schema, params string[] capabilities)
    {
        JsonNode document = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(document, name: name, schema: schema, capabilities);
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));
    }
}
