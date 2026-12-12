namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;

internal sealed class BrowserProviderJourneyTests
{
    [Test]
    [Arguments("text")]
    [Arguments("choice")]
    [Arguments("boolean")]
    public async Task RequiredControlsFollowDependencyChangesWithoutAdditionalEdits(string kind)
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(source, name: "requirement", schema: kind switch
        {
            "choice" => """{"type":"string","enum":["alpha","beta"],"x-configurator":{"sensitivity":"public","detail":"basic"}}""",
            "boolean" => """{"type":"boolean","x-configurator":{"sensitivity":"public","detail":"basic"}}""",
            _ => """{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}"""
        });
        BrowserFixture.WithField(source, name: "requireAdditional", schema: """{"type":"boolean","x-configurator":{"sensitivity":"public","detail":"basic"}}""", "relationship.presence");
        source["configuration"]!["dependentRequired"] = JsonNode.Parse("""{"requireAdditional":["requirement"]}""");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(definition.Preparation);
        form.EditValue(["requireAdditional"], "true");
        long revision = form.InputRevision;
        var component = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.Fields, form.Validate().Fields.Where(field => field.Id == DefinitionFieldId.Parse("requirement")).ToArray()));

        string selector = kind == "boolean" ? "[role='radiogroup']" : "input";
        await Assert.That(component.Find(selector).GetAttribute("aria-required")).IsEqualTo("true");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        component.Render(parameters => parameters.Add(item => item.Validation, form.Validate()));
        await Assert.That(component.Find(selector).GetAttribute("aria-invalid")).IsEqualTo("true");
        await component.InvokeAsync(() => form.EditValue(["requireAdditional"], null)).ConfigureAwait(continueOnCapturedContext: true);
        revision = form.InputRevision;
        component.Render(parameters => parameters.Add(item => item.Validation, form.Validate()));
        await Assert.That(component.Find(selector).GetAttribute("aria-required")).IsEqualTo("false");
        await Assert.That(component.Find(selector).GetAttribute("aria-invalid")).IsEqualTo("false");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task AuthorityCardsPreserveWireIdentitySwitchBackAndSecretRevocation()
    {
        var definition = BrowserDefinitionRegistry.LoadBundled().Current.Resolve(Guid.Parse("f79259e8-af23-49b0-8d8d-6e371cc96080"));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = new DefinitionFormModel(definition.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.SetDisclosureOverride(FieldDisclosure.Advanced);
        form.EditValue(["secrets", "provider"], "Environment");
        form.EditValue(["recipientAuthorities", "bffSession", "redisEndpoint"], "redis://session.example.test:6379");
        form.EditValue(["recipientAuthorities", "bffSession", "namespace"], "synthetic-event");
        form.EditValue(["recipientAuthorities", "bffSession", "redisPassword"], "synthetic-bff-session-password");
        form.EditValue(["recipientAuthorities", "dataProtection", "combined", "ring"], "synthetic-combined-authority-ring");
        form.EditValue(["recipientAuthorities", "dataProtection", "combined", "admission"], "synthetic-combined-authority-admission");
        form.EditValue(["recipientAuthorities", "dataProtection", "combined", "admissionSha256"], new string('a', 64));
        form.EditValue(["recipientAuthorities", "dataProtection", "combined", "minimumGeneration"], "1");
        var component = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.Fields, form.Validate().Fields.Where(field => field.Id == DefinitionFieldId.Parse("authentication")).ToArray()));
        await Assert.That(Provider().FindAll("input[type='radio']").Count).IsEqualTo(3);
        await Choose("1").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Authority()).IsEqualTo("keycloak");
        var retired = Provider().FindComponent<ChoiceCardsField>().Instance.SelectionChanged;
        await component.InvokeAsync(() =>
        {
            form.EditValue(["keycloak", "endpoint"], "https://identity.example.test");
            form.EditValue(["keycloak", "realm"], "synthetic-realm");
            form.EditValue(["keycloak", "clientId"], "synthetic-client");
            form.EditValue(["keycloak", "blazorClientSecret"], "synthetic-switch-back-secret");
            form.SelectLocale("ar");
        }).ConfigureAwait(continueOnCapturedContext: true);
        component.Render();
        await Assert.That(form.GetFieldValidation(CredentialAuthorityPath).RequiresMasking).IsFalse();
        await Assert.That(form.GetFieldValidation(["platform"]).RequiresMasking).IsTrue();
        await Assert.That(form.GetFieldValidation(["keycloak", "blazorClientSecret"]).RequiresMasking).IsTrue();
        await Assert.That(Authority()).IsEqualTo("keycloak");
        await Choose("0").ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await component.InvokeAsync(() => retired.InvokeAsync("2")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(Authority()).IsEqualTo("local");
        await Assert.That(form.Snapshot().Values["keycloak"].GetProperty("blazorClientSecret").GetString()).IsEqualTo("synthetic-switch-back-secret");
        DefinitionArtifactResult complete = DefinitionArtifactComposer.Compose(definition.Preparation, "environment-standalone", form.Snapshot());
        using DefinitionArtifact? completeArtifact = complete.Artifact;
        await Assert.That(complete.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(completeArtifact!.Bytes.Span)).DoesNotContain("KEYCLOAK_");
        using DefinitionDraftArtifactResult draft = DefinitionDraftArtifactComposer.Compose(definition.Preparation, "environment-standalone", form.Snapshot());
        await Assert.That(draft.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(draft.Artifact!.Bytes.Span)).DoesNotContain("KEYCLOAK_");
        await Assert.That(draft.Completions.Any(item => item.FieldPath.Contains("KEYCLOAK", StringComparison.Ordinal))).IsFalse();
        await Choose("1").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/keycloak/blazorClientSecret"), out JsonElement restored)).IsTrue();
        await Assert.That(restored.GetString()).IsEqualTo("synthetic-switch-back-secret");
        await Choose("0").ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.TryGetValue("keycloak", out JsonElement keycloak) && keycloak.TryGetProperty("blazorClientSecret", out _)).IsFalse();
        await Assert.That(Authority()).IsEqualTo("local");

        async Task Choose(string ordinal)
        {
            await Provider().Find($"input[type='radio'][value='{ordinal}']")
                .ChangeAsync(new ChangeEventArgs { Value = ordinal }).ConfigureAwait(continueOnCapturedContext: true);
            component.Render();
        }

        string? Authority() => form.Snapshot().Values["authentication"].GetProperty("credentialAuthority").GetString();

        IRenderedComponent<ConfigurationField> Provider() => component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(CredentialAuthorityPath));
    }

    private static readonly string[] CredentialAuthorityPath = ["authentication", "credentialAuthority"];
}
