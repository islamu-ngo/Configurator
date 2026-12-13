namespace Configurator.Browser.Tests;

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

internal sealed partial class BrowserContinuousWorkspaceTests
{
    [Test]
    public async Task CompactModeLocksSecretsWithoutConsentAndMasksPrivateValuesInContinuousWorkspace()
    {
        var definition = CreateCompactDefinition();
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);

        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        var workspace = component.Find("[data-layout-active='all-sections']");
        await Assert.That(workspace).IsNotNull();
        await Assert.That(component.FindAll("[data-compact-table]")).IsEmpty();
        await Assert.That(component.FindAll("[data-compact-search]")).IsEmpty();

        // Opening Compact mode never grants secret entry consent.
        await Assert.That(form.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
        await Assert.That(component.Find("[data-workspace-consent-chip]").GetAttribute("data-consent-active")).IsEqualTo("false");

        var secretField = component.Find("[data-field='secretToken']");
        await Assert.That(secretField.QuerySelectorAll("[data-secret-denied]").Length).IsEqualTo(1);
        await Assert.That(secretField.QuerySelectorAll("input").Length).IsEqualTo(0);
        await Assert.That(secretField.QuerySelectorAll("[data-action='field-secret-consent']").Length).IsEqualTo(1);

        // Clicking locked secret consent action opens the single consent destination without auto-enabling consent.
        await secretField.QuerySelector("[data-action='field-secret-consent']")!.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
        await Assert.That(component.FindAll("[data-trust-privacy-panel]")).Count().IsEqualTo(1);

        // Enable secrets, supply secret and private map entry, and verify masking + metadata-only search.
        await component.Find("#secret-consent").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() =>
        {
            form.EditValue(["secretToken"], "synthetic-top-secret-value");
            form.AddMapEntry(["privateMap"], "canary-private-map-key");
            form.EditValue(["privateMap", "canary-private-map-key"], "canary-private-map-value");
        }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-field='secretToken'] input").GetAttribute("type")).IsEqualTo("password");
        await Assert.That(component.Find("[data-field='privateMap.canary-private-map-key'] input").GetAttribute("type")).IsEqualTo("password");
        string visibleText = string.Join(" ", component.FindAll("[data-layout-active='all-sections'] label, [data-layout-active='all-sections'] [data-compact-status], [data-layout-active='all-sections'] h3").Select(element => element.TextContent));
        await Assert.That(visibleText).DoesNotContain("synthetic-top-secret-value");
        await Assert.That(visibleText).DoesNotContain("canary-private-map-value");

        await component.InvokeAsync(() => form.SetDiscovery("canary-private")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Projection.Matches).IsEmpty();
    }

    [Test]
    public async Task CompactModeRoundTripsWithGuidedWithoutMaterializingOmittedOrDefaultText()
    {
        var definition = CreateCompactDefinition();
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);

        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "compact.example" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("compact.example");
        await Assert.That(form.Snapshot().Values.ContainsKey("timeout")).IsFalse();
        await Assert.That(form.Snapshot().Values.ContainsKey("optionalFlag")).IsFalse();

        await component.Find("[data-layout-mode='section-by-section']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("compact.example");
        await Assert.That(form.Snapshot().Values.ContainsKey("timeout")).IsFalse();
        await Assert.That(form.Snapshot().Values.ContainsKey("optionalFlag")).IsFalse();
    }

    [Test]
    public async Task AllSectionsRendersApplicableSectionsWithLightweightSettingRowsAndWindowedMounts()
    {
        var definition = CreateMultiSectionContinuousDefinition(8);
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, definition);

        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-section-panel]").Count).IsEqualTo(2);
        await Assert.That(component.FindAll("[data-section-panel][data-section-windowed='hydrated']").Count).IsEqualTo(2);
        await Assert.That(component.FindAll("[data-configuration-continuous] [data-configuration-mount]").Count).IsEqualTo(2);
        await Assert.That(BrowserFixture.SectionNavigation(context, component).FindAll("[data-section]").Count).IsEqualTo(2);

        // Collapsed group omits unexpanded setting rows (8 in general + 7 ungrouped in security = 15 rows, 0 heavy ConfigurationField cards).
        await Assert.That(component.FindComponents<ConfigurationField>().Count).IsEqualTo(0);
        await Assert.That(component.FindComponents<ConfigurationSettingRow>().Count).IsEqualTo(15);

        await component.Find("[data-group='security-advanced'] [data-group-toggle]").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationSettingRow>().Count).IsEqualTo(16);
    }

    [Test]
    public async Task CollapsingGroupAndFilteringMatchesInAllSectionsOmitCollapsedAndNonMatchingRowsWithoutMutatingExperience()
    {
        var definition = CreateMultiSectionContinuousDefinition(2);
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, definition);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.EditorVisibility).IsEqualTo(DefinitionEditorVisibilityPolicy.Continuous);
        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");

        // Both "general" and "security" sections are mounted even though SelectedExperienceId is "essential".
        await Assert.That(component.FindAll("[data-section-panel='general']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-section-panel='security']").Count).IsEqualTo(1);
        await Assert.That(component.FindComponents<ConfigurationSettingRow>().Count).IsEqualTo(3);

        // Edit a field in the non-essential "security" section.
        await component.Find("[data-field='securityField0'] input").InputAsync(new ChangeEventArgs { Value = "sec-zero" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["securityField0"].GetString()).IsEqualTo("sec-zero");

        // Collapse and expand the group in AllSections: omits collapsed group inputs without resetting saved answers.
        var groupSection = component.Find("[data-group='security-advanced']");
        await Assert.That(groupSection.GetAttribute("data-group-expanded")).IsEqualTo("false");
        await Assert.That(groupSection.QuerySelector(".configuration-section-group__fields")).IsNull();
        await Assert.That(component.FindAll("[data-field='securityField1']").Count).IsEqualTo(0);

        await groupSection.QuerySelector("[data-group-toggle]")!.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-group='security-advanced']").GetAttribute("data-group-expanded")).IsEqualTo("true");
        await Assert.That(component.FindAll("[data-field='securityField1'] input").Count).IsEqualTo(1);

        // Collapse again and verify edited answers in the section remain intact while the collapsed row unmounts.
        await component.Find("[data-group='security-advanced'] [data-group-toggle]").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='securityField1']").Count).IsEqualTo(0);
        await Assert.That(form.Snapshot().Values["securityField0"].GetString()).IsEqualTo("sec-zero");

        // Search filter "Show matches only" omits non-matching fields and sections cleanly (zero hidden+inert nodes).
        await component.InvokeAsync(() => form.SetDiscovery("generalField0")).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-compact-matches-only]").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-field='securityField0']").Count).IsEqualTo(0);
        await Assert.That(component.FindAll("[data-section-panel='security']").Count).IsEqualTo(0);
        await Assert.That(component.FindAll("[data-layout-active='all-sections'] [hidden][inert]").Count).IsEqualTo(0);

        // Triggering a correction/search locate in AllSections stays in AllSections, clears obstructing "Show matches only", and expands the group.
        await component.Find(".configuration-editor").KeyDownAsync(new KeyboardEventArgs { Key = "k", CtrlKey = true }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetDiscovery("securityField1")).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-discovery-result='securityField1'] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(form.ConfigureLayoutMode).IsEqualTo(ConfigureLayoutMode.AllSections);
        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");
        await Assert.That(component.Find("[data-group='security-advanced']").GetAttribute("data-group-expanded")).IsEqualTo("true");
        await Assert.That(component.FindAll("[data-field='securityField0']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-field='securityField1']").Count).IsEqualTo(1);

        // Returning to SectionBySection restores Authored visibility and original "essential" SelectedExperienceId while preserving edited answers.
        await component.Find("[data-layout-mode='section-by-section']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ConfigureLayoutMode).IsEqualTo(ConfigureLayoutMode.SectionBySection);
        await Assert.That(form.EditorVisibility).IsEqualTo(DefinitionEditorVisibilityPolicy.Authored);
        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");
        await Assert.That(form.Snapshot().Values["securityField0"].GetString()).IsEqualTo("sec-zero");
    }

    [Test]
    public async Task AllSectionsSettingRowsKeepMinimalistHumanizedRestStateAndExposeFieldActionsMenu()
    {
        var definition = CreateCompactDefinition();
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, definition);

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        var hostnameRow = component.Find("[data-field='hostname']");
        await Assert.That(hostnameRow.QuerySelectorAll("[data-wire-key]")).IsEmpty();
        await Assert.That(hostnameRow.QuerySelectorAll("[data-action='copy-wire-key']")).IsEmpty();
        await Assert.That(hostnameRow.QuerySelectorAll(".configuration-setting-row__help")).IsEmpty();

        string? describedBy = hostnameRow.QuerySelector("input")!.GetAttribute("aria-describedby");
        if (describedBy is not null)
            await Assert.That(describedBy).DoesNotContain("-help");

        // Opening ⋮ actions menu on ConfigurationSettingRow exposes Copy wire key cleanly.
        await hostnameRow.QuerySelector("[data-field-actions-id] button")!.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        var popover = BrowserFixture.PopoverSurface(context, component);
        await Assert.That(popover.FindAll("[data-action='copy-wire-key']")).Count().IsEqualTo(1);
    }

    private static Definition CreateLargeAllSectionsDefinition(int sectionCount, int fieldsPerSection)
    {
        var properties = new JsonObject();
        var sections = new JsonArray();
        var sectionIds = new JsonArray();
        for (int s = 0; s < sectionCount; s++)
        {
            string secId = $"sec{s}";
            sectionIds.Add(secId);
            var pointers = new JsonArray();
            for (int f = 0; f < fieldsPerSection; f++)
            {
                string fieldId = $"s{s}_f{f}";
                properties[fieldId] = new JsonObject
                {
                    ["type"] = "string",
                    ["title"] = $"Section {s} Field {f}",
                    ["x-configurator"] = new JsonObject { ["sensitivity"] = "public", ["detail"] = "basic" }
                };
                pointers.Add("/" + fieldId);
            }
            sections.Add(new JsonObject
            {
                ["id"] = secId,
                ["title"] = $"Section {s}",
                ["detail"] = "basic",
                ["pointers"] = pointers
            });
        }
        var root = new JsonObject
        {
            ["schemaVersion"] = "0.0.1",
            ["profile"] = "bounded-v0.0.1",
            ["familyId"] = "f16a4e93-6e21-4c9a-a2a0-4810a1a0f101",
            ["revision"] = 1,
            ["project"] = new JsonObject { ["id"] = "scaled-continuous-test", ["publisher"] = "example", ["name"] = "Scaled Continuous Test" },
            ["applicationVersions"] = new JsonArray("1.0.0"),
            ["entryPoints"] = new JsonArray("setup"),
            ["locales"] = new JsonArray("en"),
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = properties
            },
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "default",
                ["navigation"] = "sections",
                ["sections"] = sections,
                ["journeys"] = new JsonArray(new JsonObject
                {
                    ["id"] = "default",
                    ["title"] = "Default",
                    ["sections"] = sectionIds
                })
            },
            ["artifacts"] = JsonNode.Parse("""[{"id":"out","format":"json","fileName":"out.json","targetUpdateMode":"create","restartRequirement":"none","projection":{"op":"literal","value":{}}}]"""),
            ["requiredCapabilities"] = new JsonArray("projection.literal", "schema.object", "schema.string")
        };
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(root.ToJsonString()));
    }

    private static Definition CreateCompactDefinition()
    {
        JsonObject source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse("""
        {
          "type": "object",
          "additionalProperties": false,
          "x-configurator": { "sensitivity": "public" },
          "properties": {
            "hostname": {
              "type": "string",
              "title": "Host name",
              "x-configurator": { "sensitivity": "public", "detail": "basic" }
            },
            "timeout": {
              "type": "integer",
              "title": "Request timeout",
              "minimum": 1,
              "maximum": 300,
              "x-configurator": {
                "sensitivity": "public",
                "detail": "basic",
                "units": "seconds",
                "defaultText": "Server picks 30s if omitted."
              }
            },
            "optionalFlag": {
              "type": "boolean",
              "title": "Optional feature",
              "x-configurator": { "sensitivity": "public", "detail": "basic", "widget": "switch" }
            },
            "secretToken": {
              "type": "string",
              "title": "Secret token",
              "x-configurator": { "sensitivity": "secret", "detail": "basic", "secret": { "acquisition": "local", "kind": "password" } }
            },
            "privateMap": {
              "type": "object",
              "title": "Private map",
              "x-configurator": { "sensitivity": "secret", "detail": "basic" },
              "additionalProperties": {
                "type": "string",
                "title": "Entry value",
                "x-configurator": { "sensitivity": "secret" }
              }
            }
          },
          "required": ["hostname", "secretToken"]
        }
        """);
        source.Remove("presentation");
        source["artifacts"] = JsonNode.Parse("""
        [
          {
            "id": "config",
            "format": "json",
            "fileName": "service.json",
            "targetUpdateMode": "create",
            "restartRequirement": "process",
            "projection": {
              "op": "object",
              "members": {
                "hostname": { "op": "copy", "reference": { "scope": "root", "path": "/hostname" } }
              }
            }
          }
        ]
        """);
        source["requiredCapabilities"] = new JsonArray("projection.copy", "projection.object", "schema.boolean", "schema.bounds", "schema.integer", "schema.map", "schema.object", "schema.secret", "schema.string");
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }

    private static Definition CreateMultiSectionContinuousDefinition(int fieldsPerSection)
    {
        var properties = new JsonObject();
        var generalPointers = new JsonArray();
        var securityPointers = new JsonArray();
        var groupPointers = new JsonArray();

        for (int index = 0; index < fieldsPerSection; index++)
        {
            string generalName = "generalField" + index.ToString(CultureInfo.InvariantCulture);
            properties[generalName] = JsonNode.Parse($$"""
            {
              "type": "string",
              "title": "General Field {{index}}",
              "x-configurator": { "sensitivity": "public", "detail": "basic" }
            }
            """);
            generalPointers.Add("/" + generalName);

            string securityName = "securityField" + index.ToString(CultureInfo.InvariantCulture);
            properties[securityName] = JsonNode.Parse($$"""
            {
              "type": "string",
              "title": "Security Field {{index}}",
              "x-configurator": { "sensitivity": "public", "detail": "advanced" }
            }
            """);
            securityPointers.Add("/" + securityName);
            if (index == fieldsPerSection - 1)
                groupPointers.Add("/" + securityName);
        }

        var root = new JsonObject
        {
            ["schemaVersion"] = "0.0.1",
            ["profile"] = "bounded-v0.0.1",
            ["familyId"] = "8f84708c-227a-42db-a9a2-f5870a1eb303",
            ["revision"] = 1,
            ["project"] = JsonNode.Parse("""{"id":"multi-continuous","publisher":"example","name":"Multi Continuous Test"}"""),
            ["applicationVersions"] = new JsonArray("1.0.0"),
            ["entryPoints"] = new JsonArray("setup"),
            ["locales"] = new JsonArray("en"),
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["x-configurator"] = JsonNode.Parse("""{"sensitivity":"public"}"""),
                ["required"] = new JsonArray("generalField0"),
                ["properties"] = properties
            },
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "essential",
                ["navigation"] = "sections",
                ["sections"] = new JsonArray(
                    new JsonObject
                    {
                        ["id"] = "general",
                        ["title"] = "General",
                        ["detail"] = "basic",
                        ["pointers"] = generalPointers
                    },
                    new JsonObject
                    {
                        ["id"] = "security",
                        ["title"] = "Security",
                        ["detail"] = "advanced",
                        ["pointers"] = securityPointers,
                        ["groups"] = new JsonArray(
                            new JsonObject
                            {
                                ["id"] = "security-advanced",
                                ["title"] = "Security Advanced Group",
                                ["detail"] = "advanced",
                                ["collapsed"] = true,
                                ["pointers"] = groupPointers
                            })
                    }),
                ["journeys"] = new JsonArray(
                    new JsonObject
                    {
                        ["id"] = "essential",
                        ["title"] = "Essential",
                        ["sections"] = new JsonArray("general")
                    },
                    new JsonObject
                    {
                        ["id"] = "full",
                        ["title"] = "Full",
                        ["sections"] = new JsonArray("general", "security")
                    })
            },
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
            """),
            ["requiredCapabilities"] = new JsonArray("projection.literal", "schema.object", "schema.string")
        };

        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(root.ToJsonString()));
    }
}
