namespace Configurator.Presentation.Tests;

using System.Text;
using Configurator.Core.Definitions;

internal sealed partial class SectionStatusAndNavigationTests
{
    [Test]
    public async Task ContinuousVisibilityExposesAllSectionsAndLockedSecretsWhilePreservingSelectedExperienceOnRoundTrip()
    {
        Definition definition = ContinuousExperienceDefinition();
        using var form = new DefinitionFormModel(
            definition.Preparation,
            DefinitionSessionPrivacy.BrowserNoSecrets,
            editorVisibility: DefinitionEditorVisibilityPolicy.Authored);
        form.SetDisclosureOverride(FieldDisclosure.Essential);

        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");
        await Assert.That(form.EditorVisibility).IsEqualTo(DefinitionEditorVisibilityPolicy.Authored);
        await Assert.That(form.IsEditorVisible(["hostName"])).IsTrue();
        await Assert.That(form.IsEditorVisible(["securityToken"])).IsFalse();
        await Assert.That(form.IsEditorVisible(["advancedAudit"])).IsFalse();
        await Assert.That(form.IsEditorVisible(["clusterNode"])).IsFalse();

        // Transition atomically to AllSections + Continuous visibility.
        form.SetConfigureLayoutMode(ConfigureLayoutMode.AllSections, DefinitionEditorVisibilityPolicy.Continuous);

        await Assert.That(form.ConfigureLayoutMode).IsEqualTo(ConfigureLayoutMode.AllSections);
        await Assert.That(form.EditorVisibility).IsEqualTo(DefinitionEditorVisibilityPolicy.Continuous);
        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");
        await Assert.That(string.Join("|", form.Projection.Sections.Select(section => section.Id)))
            .IsEqualTo("general|security|cluster");

        // Active fields in sections outside "essential", including locked secret fields under BrowserNoSecrets, are visible.
        await Assert.That(form.IsEditorVisible(["hostName"])).IsTrue();
        await Assert.That(form.IsEditorVisible(["securityToken"])).IsTrue();
        await Assert.That(form.IsEditorVisible(["advancedAudit"])).IsTrue();
        // Inapplicable sections remain invisible.
        await Assert.That(form.IsEditorVisible(["clusterNode"])).IsFalse();

        // Focusing an editor in a section outside SelectedExperienceId expands its group without mutating SelectedExperienceId.
        await Assert.That(form.Projection.Sections.Single(s => s.Id == "security").Groups.Single(g => g.Id == "audit-group").IsExpanded).IsFalse();
        await Assert.That(form.FocusEditor(["advancedAudit"], preserveDiscovery: true)).IsTrue();
        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");
        await Assert.That(form.Projection.Sections.Single(s => s.Id == "security").Groups.Single(g => g.Id == "audit-group").IsExpanded).IsTrue();

        await Assert.That(form.EditValue(["advancedAudit"], "strict-audit")).IsTrue();

        // Returning to SectionBySection restores Authored visibility and original SelectedExperienceId while keeping edited answers.
        form.SetConfigureLayoutMode(ConfigureLayoutMode.SectionBySection);

        await Assert.That(form.ConfigureLayoutMode).IsEqualTo(ConfigureLayoutMode.SectionBySection);
        await Assert.That(form.EditorVisibility).IsEqualTo(DefinitionEditorVisibilityPolicy.Authored);
        await Assert.That(form.SelectedExperienceId).IsEqualTo("essential");
        await Assert.That(form.Snapshot().Values["advancedAudit"].GetString()).IsEqualTo("strict-audit");
    }

    [Test]
    public async Task ContinuousVisibilityAlignsIsEditorExpandedWithVisibleOptionalChildren()
    {
        using var form = new DefinitionFormModel(
            ContinuousNestedObjectDefinition().Preparation,
            DefinitionSessionPrivacy.BrowserNoSecrets,
            editorVisibility: DefinitionEditorVisibilityPolicy.Authored);
        form.SetDisclosureOverride(FieldDisclosure.Essential);
        form.SetConfigureLayoutMode(ConfigureLayoutMode.AllSections, DefinitionEditorVisibilityPolicy.Continuous);

        // Under Continuous, optional child is visible by default so parent expansion MUST report true (S08).
        await Assert.That(form.IsEditorVisible(["endpoint", "optionalPort"])).IsTrue();
        await Assert.That(form.IsEditorExpanded(["endpoint"])).IsTrue();

        // Collapsing once immediately hides the optional child without needing two clicks.
        await Assert.That(form.SetEditorExpanded(["endpoint"], expanded: false)).IsTrue();
        await Assert.That(form.IsEditorExpanded(["endpoint"])).IsFalse();
        await Assert.That(form.IsEditorVisible(["endpoint", "optionalPort"])).IsFalse();

        // Expanding again restores both flags without mutating answers.
        long revision = form.InputRevision;
        await Assert.That(form.SetEditorExpanded(["endpoint"], expanded: true)).IsTrue();
        await Assert.That(form.IsEditorExpanded(["endpoint"])).IsTrue();
        await Assert.That(form.IsEditorVisible(["endpoint", "optionalPort"])).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    private static Definition ContinuousNestedObjectDefinition() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes("""
    {
      "schemaVersion": "0.0.1",
      "profile": "bounded-v0.0.1",
      "familyId": "5a84708c-227a-42db-a9a2-f5870a1eb299",
      "revision": 1,
      "project": { "id": "continuous-nested", "publisher": "example", "name": "Continuous Nested" },
      "applicationVersions": ["1.0.0"],
      "entryPoints": ["setup"],
      "locales": ["en"],
      "configuration": {
        "type": "object",
        "additionalProperties": false,
        "x-configurator": { "sensitivity": "public" },
        "required": ["endpoint"],
        "properties": {
          "endpoint": {
            "type": "object",
            "title": "Endpoint",
            "additionalProperties": false,
            "required": ["host"],
            "x-configurator": { "sensitivity": "public", "detail": "basic", "initialValue": {} },
            "properties": {
              "host": { "type": "string", "title": "Host", "x-configurator": { "sensitivity": "public", "detail": "basic" } },
              "optionalPort": { "type": "integer", "title": "Optional Port", "x-configurator": { "sensitivity": "public", "detail": "advanced" } }
            }
          }
        }
      },
      "presentation": {
        "defaultJourney": "essential",
        "navigation": "sections",
        "sections": [
          { "id": "general", "title": "General", "detail": "basic", "pointers": ["/endpoint"] }
        ],
        "journeys": [
          { "id": "essential", "title": "Essential", "sections": ["general"] }
        ]
      },
      "artifacts": [
        { "id": "out", "format": "json", "fileName": "out.json", "targetUpdateMode": "create", "restartRequirement": "none", "projection": { "op": "literal", "value": {} } }
      ],
      "requiredCapabilities": [
        "projection.literal", "schema.integer", "schema.object", "schema.string", "values.initial"
      ]
    }
    """));

    private static Definition ContinuousExperienceDefinition() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes("""
    {
      "schemaVersion": "0.0.1",
      "profile": "bounded-v0.0.1",
      "familyId": "7f84708c-227a-42db-a9a2-f5870a1eb202",
      "revision": 1,
      "project": { "id": "continuous-test", "publisher": "example", "name": "Continuous Experience Test" },
      "applicationVersions": ["1.0.0"],
      "entryPoints": ["setup"],
      "locales": ["en"],
      "configuration": {
        "type": "object",
        "additionalProperties": false,
        "x-configurator": { "sensitivity": "public" },
        "required": ["hostName"],
        "properties": {
          "hostName": {
            "type": "string",
            "title": "Host Name",
            "x-configurator": { "sensitivity": "public", "detail": "basic" }
          },
          "enableCluster": {
            "type": "boolean",
            "title": "Enable Cluster",
            "x-configurator": { "sensitivity": "public", "detail": "basic", "initialValue": false }
          },
          "securityToken": {
            "type": "string",
            "title": "Security Token",
            "x-configurator": {
              "sensitivity": "secret",
              "detail": "advanced",
              "secret": { "kind": "password", "acquisition": "local" }
            }
          },
          "advancedAudit": {
            "type": "string",
            "title": "Advanced Audit Mode",
            "x-configurator": { "sensitivity": "public", "detail": "advanced" }
          },
          "clusterNode": {
            "type": "string",
            "title": "Cluster Node",
            "x-configurator": {
              "sensitivity": "public",
              "detail": "standard",
              "applicableWhen": { "op": "equals", "reference": { "scope": "root", "path": "/enableCluster" }, "value": true }
            }
          }
        }
      },
      "presentation": {
        "defaultJourney": "essential",
        "navigation": "sections",
        "sections": [
          { "id": "general", "title": "General", "detail": "basic", "pointers": ["/hostName", "/enableCluster"] },
          {
            "id": "security",
            "title": "Security",
            "detail": "advanced",
            "pointers": ["/securityToken", "/advancedAudit"],
            "groups": [
              {
                "id": "audit-group",
                "title": "Audit Settings",
                "detail": "advanced",
                "collapsed": true,
                "pointers": ["/advancedAudit"]
              }
            ]
          },
          {
            "id": "cluster",
            "title": "Cluster",
            "detail": "standard",
            "applicableWhen": { "op": "equals", "reference": { "scope": "root", "path": "/enableCluster" }, "value": true },
            "pointers": ["/clusterNode"]
          }
        ],
        "journeys": [
          { "id": "essential", "title": "Essential", "sections": ["general"] },
          { "id": "full", "title": "Full", "sections": ["security", "general", "cluster"] }
        ]
      },
      "artifacts": [
        { "id": "out", "format": "json", "fileName": "out.json", "targetUpdateMode": "create", "restartRequirement": "none", "projection": { "op": "literal", "value": {} } }
      ],
      "requiredCapabilities": [
        "predicate.root", "projection.literal", "schema.boolean", "schema.object", "schema.secret", "schema.string", "values.initial"
      ]
    }
    """));
}
