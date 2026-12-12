namespace Configurator.Presentation.Tests;

using System.Globalization;
using System.Text;
using Configurator.Core.Definitions;

internal sealed class PresentationDualUxAndWidgetProjectionTests
{
    [Test]
    public async Task DualUxNamingAndWorkstream1MetadataProjectWithoutMaterializingDefaultText()
    {
        using var form = new DefinitionFormModel(RichMetadataDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);

        DefinitionEditorPresentation? script = form.GetEditorPresentation(["customScript"]);
        await Assert.That(script).IsNotNull();
        await Assert.That(script!.DisplayLabel).IsEqualTo("Custom Script");
        await Assert.That(script.WireToken).IsEqualTo("customScript");
        await Assert.That(script.Title).IsEqualTo("Custom Script");
        await Assert.That(script.Widget).IsEqualTo(DefinitionFieldWidget.Code);
        await Assert.That(script.Rows).IsEqualTo(8);
        await Assert.That(script.Syntax).IsEqualTo("yaml");
        await Assert.That(script.Placeholder).IsEqualTo("key: value");
        await Assert.That(script.DefaultText).IsEqualTo("Uses engine preset");
        await Assert.That(script.IfOmittedDisplay).IsEqualTo("If omitted: Uses engine preset");

        // Switching to Technical flips primary Title to WireToken without mutating answers/revision.
        long rev = form.InputRevision;
        form.SetWorkspaceNamingMode(WorkspaceNamingMode.Technical);
        await Assert.That(form.InputRevision).IsEqualTo(rev);
        DefinitionEditorPresentation technical = form.GetEditorPresentation(["customScript"])!;
        await Assert.That(technical.Title).IsEqualTo("customScript");
        await Assert.That(technical.SecondaryLabel).IsEqualTo("Custom Script");

        // defaultText never materializes into snapshot/answers.
        await Assert.That(form.Snapshot().Values.ContainsKey("customScript")).IsFalse();

        // Deprecation guidance on fields & choices + BooleanLabels + ItemTitlePath + UniqueBy + OrderedPropertyNames.
        DefinitionEditorPresentation mode = form.GetEditorPresentation(["legacyMode"])!;
        await Assert.That(mode.IsDeprecated).IsTrue();
        await Assert.That(mode.DeprecationGuidance).IsEqualTo("Use providerMode instead.");
        await Assert.That(mode.Choices[0].IsDeprecated).IsTrue();
        await Assert.That(mode.Choices[0].DeprecationGuidance).IsEqualTo("Legacy option will be removed.");
        await Assert.That(mode.Choices[0].WireToken).IsEqualTo("LEGACY_ONE");

        DefinitionEditorPresentation toggle = form.GetEditorPresentation(["tlsEnabled"])!;
        await Assert.That(toggle.Widget).IsEqualTo(DefinitionFieldWidget.Switch);
        await Assert.That(toggle.BooleanLabels.TrueLabel).IsEqualTo("Enforce TLS");
        await Assert.That(toggle.BooleanLabels.FalseLabel).IsEqualTo("Plaintext allowed");

        DefinitionEditorPresentation rows = form.GetEditorPresentation(["tenants"])!;
        await Assert.That(rows.ItemTitlePath).IsEqualTo(DefinitionPath.FromSegments(["slug"]));
        await Assert.That(rows.UniqueBy.Count).IsEqualTo(2);

        DefinitionEditorPresentation obj = form.GetEditorPresentation(["endpoint"])!;
        await Assert.That(string.Join(",", obj.OrderedPropertyNames)).IsEqualTo("host,port");

        // Controller impact summary.
        DefinitionEditorPresentation controller = form.GetEditorPresentation(["mode"])!;
        await Assert.That(controller.IsController).IsTrue();
        await Assert.That(controller.ControlledFieldCount).IsEqualTo(2);
        await Assert.That(controller.ControlledSectionCount).IsEqualTo(2);
        await Assert.That(controller.ControllerImpactSummary).IsEqualTo("Affects 2 settings across 2 sections");
    }

    [Test]
    public async Task ControllerImpactSummaryRendersExactEnglishAndSixFormArabicCldrPluralGrammar()
    {
        static Definition BuildControllerDefinition(int controlledFieldCount, int controlledSectionCount)
        {
            var props = new StringBuilder();
            props.Append("""
                "controller":{"type":"string","enum":["a","b"],"x-configurator":{"sensitivity":"public","detail":"basic"}}
                """);
            for (int i = 0; i < controlledFieldCount; i++)
            {
                props.Append(",\"dep" + i + "\":{\"type\":\"string\",\"x-configurator\":{\"sensitivity\":\"public\",\"detail\":\"basic\",\"applicableWhen\":{\"op\":\"equals\",\"reference\":{\"scope\":\"root\",\"path\":\"/controller\"},\"value\":\"b\"}}}");
            }

            var sections = new StringBuilder();
            sections.Append("""{"id":"sec0","title":"S0","pointers":["/controller" """);
            var perSection = new List<string>[Math.Max(val1: 1, val2: controlledSectionCount)];
            for (int s = 0; s < perSection.Length; s++) perSection[s] = [];
            for (int i = 0; i < controlledFieldCount; i++) perSection[i % perSection.Length].Add($"/dep{i}");

            if (controlledSectionCount <= 1)
            {
                foreach (string ptr in perSection[0]) sections.Append(CultureInfo.InvariantCulture, $",\"{ptr}\"");
                sections.Append("]}");
            }
            else
            {
                foreach (string ptr in perSection[0]) sections.Append(CultureInfo.InvariantCulture, $",\"{ptr}\"");
                sections.Append("]}");
                for (int s = 1; s < perSection.Length; s++)
                {
                    sections.Append(CultureInfo.InvariantCulture, $",{{\"id\":\"sec{s}\",\"title\":\"S{s}\",\"pointers\":[");
                    sections.Append(string.Join(",", perSection[s].Select(p => $"\"{p}\"")));
                    sections.Append("]}");
                }
            }

            var sectionIds = string.Join(",", Enumerable.Range(start: 0, count: perSection.Length).Select(s => $"\"sec{s}\""));
            string json = $$$"""
                {
                  "schemaVersion":"0.0.1","profile":"bounded-v0.0.1",
                  "familyId":"2c0dc1a0-5b8d-4bb4-b7aa-5e400a2cd303","revision":1,
                  "project":{"id":"cldr-impact","publisher":"example","name":"CLDR Impact"},
                  "applicationVersions":["1.0.0"],"entryPoints":["setup"],"locales":["ar","en"],
                  "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{ } } } },
                  "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{ {{{props}}} } },
                  "presentation":{"defaultJourney":"main","navigation":"sections","sections":[{{{sections}}}],"journeys":[{"id":"main","title":"Main","sections":[{{{sectionIds}}}]}]},
                  "artifacts":[{"id":"config","fileName":"config.json","format":"json","targetUpdateMode":"create","restartRequirement":"none","projection":{"op":"literal","value":{ } } }],
                  "requiredCapabilities":["predicate.root","projection.literal","schema.enum","schema.object","schema.string"]
                }
                """;
            return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(json));
        }

        (int Fields, int Sections, string ExpectedEn, string ExpectedAr)[] directMatrix =
        [
            (1, 1, "Affects 1 setting", "يؤثر في إعداد واحد"),
            (2, 1, "Affects 2 settings", "يؤثر في إعدادين"),
            (2, 2, "Affects 2 settings across 2 sections", "يؤثر في إعدادين عبر قسمين"),
            (3, 1, "Affects 3 settings", "يؤثر في 3 إعدادات"),
            (3, 3, "Affects 3 settings across 3 sections", "يؤثر في 3 إعدادات عبر 3 أقسام"),
            (11, 1, "Affects 11 settings", "يؤثر في 11 إعدادًا"),
            (11, 11, "Affects 11 settings across 11 sections", "يؤثر في 11 إعدادًا عبر 11 قسمًا"),
            (100, 1, "Affects 100 settings", "يؤثر في 100 إعداد"),
            (100, 100, "Affects 100 settings across 100 sections", "يؤثر في 100 إعداد عبر 100 قسم")
        ];

        foreach ((int fields, int sections, string expectedEn, string expectedAr) in directMatrix)
        {
            await Assert.That(PresentationStrings.FormatControllerImpact("en", controlledFields: fields, controlledSections: sections)).IsEqualTo(expectedEn);
            await Assert.That(PresentationStrings.FormatControllerImpact("ar", controlledFields: fields, controlledSections: sections)).IsEqualTo(expectedAr);
        }

        // End-to-end DefinitionFormModel projection check for EN & AR.
        foreach ((int fields, int sections, string expectedEn, string expectedAr) in directMatrix.Where(c => c.Fields <= 11 && c.Sections <= 3))
        {
            using var form = new DefinitionFormModel(BuildControllerDefinition(controlledFieldCount: fields, controlledSectionCount: sections).Preparation, DefinitionSessionPrivacy.NativeComplete);
            form.SelectLocale("en");
            await Assert.That(form.GetEditorPresentation(["controller"])!.ControllerImpactSummary).IsEqualTo(expectedEn);

            form.SelectLocale("ar");
            await Assert.That(form.GetEditorPresentation(["controller"])!.ControllerImpactSummary).IsEqualTo(expectedAr);
        }
    }

    [Test]
    public async Task ErrorInCollapsedGroupAutoExpandsGroupWithoutHidingErrors()
    {
        using var form = new DefinitionFormModel(RichMetadataDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);

        DefinitionFormSection security = form.Projection.Sections.Single(section => section.Id == "security");
        DefinitionFormSectionGroup collapsedHealthy = security.Groups.Single(group => group.Id == "healthy-collapsed");
        DefinitionFormSectionGroup collapsedRequired = security.Groups.Single(group => group.Id == "error-group");

        await Assert.That(collapsedHealthy.InitiallyCollapsed).IsTrue();
        await Assert.That(collapsedHealthy.IsExpanded).IsFalse();
        if (collapsedHealthy.Fields is IList<string> fields)
            await Assert.That(() => { fields[0] = "secretToken"; }).Throws<NotSupportedException>();
        await Assert.That(collapsedHealthy.Fields.Single()).IsEqualTo("optionalBroken");
        await Assert.That(collapsedHealthy.Paths.Single().Segments).IsEquivalentTo(["optionalBroken"]);
        if (collapsedHealthy.Paths is IList<DefinitionPath> paths)
            await Assert.That(() => { paths[0] = DefinitionPath.FromSegments(["secretToken"]); }).Throws<NotSupportedException>();

        // Missing required leaf inside collapsed group auto-expands the group immediately.
        await Assert.That(collapsedRequired.InitiallyCollapsed).IsTrue();
        await Assert.That(collapsedRequired.HasBlockingIssue).IsTrue();
        await Assert.That(collapsedRequired.IsExpanded).IsTrue();

        form.EditValue(["tlsEnabled"], "true"); // reveals optionalBroken in healthy-collapsed
        form.EditValue(["optionalBroken"], "-5"); // violates minimum 1
        security = form.Projection.Sections.Single(section => section.Id == "security");
        collapsedHealthy = security.Groups.Single(group => group.Id == "healthy-collapsed");
        await Assert.That(collapsedHealthy.HasBlockingIssue).IsTrue();
        await Assert.That(collapsedHealthy.IsExpanded).IsTrue();
    }

    [Test]
    public async Task DiscoveryAndEditorEnforceBrowserNoSecretsAndExcludePrivateValuesFromSearch()
    {
        using var form = new DefinitionFormModel(RichMetadataDefinition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);

        await Assert.That(form.CanEdit(["secretToken"])).IsFalse();
        await Assert.That(form.EditValue(["secretToken"], "blocked-without-consent")).IsFalse();
        await Assert.That(form.ReadDraftText(["secretToken"])).IsNull();

        // Enable consent, set secret, and verify discovery search excludes secret values & private map keys.
        form.SetSecretEntryEnabled(enabled: true);
        await Assert.That(form.CanEdit(["secretToken"])).IsTrue();
        await Assert.That(form.EditValue(["secretToken"], "top-secret-password-value-9999")).IsTrue();

        form.SetDiscoverySelection(new DefinitionDiscoverySelection("top-secret-password"));
        await Assert.That(form.Projection.Matches).IsEmpty();

        form.SetDiscoverySelection(new DefinitionDiscoverySelection("secretToken"));
        await Assert.That(form.Projection.Matches.Any(match => match.Entry.FieldId == "secretToken")).IsTrue();

        // Private map key is redacted from discovery search and entry metadata.
        form.AddMapEntry(["privateMap"], "hidden-customer-key");
        form.SetDiscoverySelection(new DefinitionDiscoverySelection("hidden-customer-key"));
        await Assert.That(form.Projection.Matches).IsEmpty();
        await Assert.That(form.Projection.Entries.Any(entry =>
            entry.Title.Contains("hidden-customer-key", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task DiscoveryFilterAndWorkspaceCommandsOperateStrictlyOverMetadata()
    {
        using var form = new DefinitionFormModel(RichMetadataDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(["tlsEnabled"], "true");
        form.EditValue(["optionalBroken"], "-10");

        form.SetDiscoverySelection(new DefinitionDiscoverySelection(filter: DefinitionDiscoveryFilter.DeferredSecret));
        await Assert.That(form.Projection.Matches.Any(m => m.Entry.FieldId == "secretToken")).IsTrue();

        form.EditValue(["mode"], "advanced");

        form.SetDiscoverySelection(new DefinitionDiscoverySelection(filter: DefinitionDiscoveryFilter.Invalid));
        await Assert.That(form.Projection.Matches.Any(m => m.Entry.FieldId == "optionalBroken")).IsTrue();
        await Assert.That(form.Projection.Matches.Any(m => m.Entry.FieldId == "mode")).IsFalse();

        form.SetDiscoverySelection(new DefinitionDiscoverySelection(filter: DefinitionDiscoveryFilter.Modified));
        await Assert.That(form.Projection.Matches.Any(m => m.Entry.FieldId == "mode")).IsTrue();

        IReadOnlyList<WorkspaceCommandDescriptor> allCommands = form.GetAvailableCommands("all");
        await Assert.That(allCommands.Any(command => command.Id == WorkspaceCommandId.SwitchToAllSections)).IsTrue();

        IReadOnlyList<WorkspaceCommandDescriptor> sectionCommands = form.GetAvailableCommands("section");
        await Assert.That(sectionCommands.Any(command => command.Id == WorkspaceCommandId.SwitchToSectionBySection)).IsTrue();
    }

    [Test]
    public async Task FocusEditorExpandsObstructingGroupAndRejectsStaleCorrectionRevisions()
    {
        using var form = new DefinitionFormModel(RichMetadataDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);
        form.EditValue(["tlsEnabled"], "true");

        DefinitionFormSection security = form.Projection.Sections.Single(section => section.Id == "security");
        DefinitionFormSectionGroup collapsedHealthy = security.Groups.Single(group => group.Id == "healthy-collapsed");
        await Assert.That(collapsedHealthy.IsExpanded).IsFalse();

        bool focused = form.FocusEditor(["optionalBroken"]);
        await Assert.That(focused).IsTrue();

        security = form.Projection.Sections.Single(section => section.Id == "security");
        collapsedHealthy = security.Groups.Single(group => group.Id == "healthy-collapsed");
        await Assert.That(collapsedHealthy.IsExpanded).IsTrue();

        long staleRevision = form.InputRevision;
        var staleLocation = new DefinitionCorrectionLocation(staleRevision, []);
        form.EditValue(["optionalBroken"], "42");
        await Assert.That(form.FocusCorrection("optionalBroken", staleLocation)).IsFalse();
    }

    private static Definition RichMetadataDefinition() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes("""
    {
      "schemaVersion": "0.0.1",
      "profile": "bounded-v0.0.1",
      "familyId": "1c0dc1a0-5b8d-4bb4-b7aa-5e400a2cd303",
      "revision": 1,
      "project": { "id": "rich-ui", "publisher": "example", "name": "Rich UI Test" },
      "applicationVersions": ["1.0.0"],
      "entryPoints": ["setup"],
      "locales": ["en"],
      "configuration": {
        "type": "object",
        "additionalProperties": false,
        "x-configurator": { "sensitivity": "public" },
        "properties": {
          "mode": {
            "type": "string",
            "enum": ["standard", "advanced"],
            "x-configurator": { "sensitivity": "public", "detail": "basic", "initialValue": "standard" }
          },
          "customScript": {
            "type": "string",
            "x-configurator": {
              "sensitivity": "public",
              "detail": "basic",
              "widget": "code",
              "rows": 8,
              "syntax": "yaml",
              "placeholder": "key: value",
              "defaultText": "Uses engine preset"
            }
          },
          "legacyMode": {
            "type": "string",
            "deprecated": true,
            "enum": ["LEGACY_ONE", "MODERN"],
            "x-configurator": {
              "sensitivity": "public",
              "detail": "basic",
              "deprecationMessage": "Use providerMode instead.",
              "choices": [
                { "value": "LEGACY_ONE", "deprecated": true, "deprecationMessage": "Legacy option will be removed." },
                { "value": "MODERN" }
              ]
            }
          },
          "tlsEnabled": {
            "type": "boolean",
            "x-configurator": {
              "sensitivity": "public",
              "detail": "basic",
              "widget": "switch",
              "booleanLabels": { "true": "Enforce TLS", "false": "Plaintext allowed" }
            }
          },
          "tenants": {
            "type": "array",
            "x-configurator": {
              "sensitivity": "public",
              "detail": "standard",
              "itemTitlePointer": "/slug",
              "uniqueBy": ["/region", "/slug"]
            },
            "items": {
              "type": "object",
              "additionalProperties": false,
              "x-configurator": { "sensitivity": "public" },
              "required": ["region", "slug"],
              "properties": {
                "region": { "type": "string", "x-configurator": { "sensitivity": "public" } },
                "slug": { "type": "string", "x-configurator": { "sensitivity": "public" } }
              }
            }
          },
          "endpoint": {
            "type": "object",
            "additionalProperties": false,
            "x-configurator": { "sensitivity": "public", "detail": "standard" },
            "properties": {
              "host": { "type": "string" },
              "port": { "type": "integer" }
            }
          },
          "secretToken": {
            "type": "string",
            "minLength": 16,
            "x-configurator": {
              "sensitivity": "secret",
              "detail": "basic",
              "secret": { "kind": "opaque-token", "acquisition": "local", "encoding": "base64url" },
              "applicableWhen": { "op": "equals", "reference": { "scope": "root", "path": "/mode" }, "value": "standard" }
            }
          },
          "optionalBroken": {
            "type": "integer",
            "minimum": 1,
            "x-configurator": {
              "sensitivity": "public",
              "detail": "basic",
              "applicableWhen": { "op": "equals", "reference": { "scope": "root", "path": "/tlsEnabled" }, "value": true }
            }
          },
          "enterpriseAudit": {
            "type": "string",
            "x-configurator": {
              "sensitivity": "public",
              "detail": "basic",
              "applicableWhen": { "op": "equals", "reference": { "scope": "root", "path": "/mode" }, "value": "advanced" }
            }
          },
          "privateMap": {
            "type": "object",
            "x-configurator": { "sensitivity": "sensitive", "detail": "standard" },
            "additionalProperties": { "type": "string" }
          }
        },
        "required": ["secretToken"]
      },
      "presentation": {
        "defaultJourney": "main",
        "navigation": "sections",
        "sections": [
          { "id": "general", "title": "General", "detail": "basic", "pointers": ["/mode", "/customScript", "/legacyMode", "/tlsEnabled", "/tenants", "/endpoint", "/privateMap"] },
          {
            "id": "security",
            "title": "Security",
            "detail": "basic",
            "pointers": ["/secretToken", "/optionalBroken"],
            "groups": [
              { "id": "error-group", "title": "Required Keys", "collapsed": true, "pointers": ["/secretToken"] },
              { "id": "healthy-collapsed", "title": "Tuning", "collapsed": true, "pointers": ["/optionalBroken"] }
            ]
          },
          { "id": "compliance", "title": "Compliance", "detail": "basic", "pointers": ["/enterpriseAudit"] }
        ],
        "journeys": [
          { "id": "main", "title": "Main", "sections": ["general", "security", "compliance"] }
        ]
      },
      "artifacts": [
        { "id": "out", "format": "json", "fileName": "out.json", "targetUpdateMode": "create", "restartRequirement": "none", "projection": { "op": "literal", "value": {} } }
      ],
      "requiredCapabilities": [
        "predicate.root", "projection.literal", "schema.array", "schema.boolean", "schema.bounds",
        "schema.enum", "schema.integer", "schema.map", "schema.object", "schema.secret", "schema.string", "schema.uniqueBy", "values.initial"
      ]
    }
    """));
}
