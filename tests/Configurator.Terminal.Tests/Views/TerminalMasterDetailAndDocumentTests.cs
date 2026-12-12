namespace Configurator.Terminal.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal;
using global::Terminal.Gui.App;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

internal sealed class TerminalMasterDetailAndDocumentTests
{
    private static Definition RichDefinition(bool conditionalDelivery = false)
    {
        JsonObject source = JsonNode.Parse("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"5c11a8f3-8d95-4b23-b1dc-8e2f6308339d","revision":1},
             "project":{"id":"terminal.rich","name":"Terminal Rich","publisher":"example"},
             "applicationVersions":["1.0"],"entryPoints":["setup"],
             "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}},
             "configuration":{"type":"object","additionalProperties":false,
               "required":["serviceName","apiKey"],
               "x-configurator":{"sensitivity":"public"},
               "properties":{
                 "serviceName":{"title":"Service name","type":"string","default":"catalog",
                   "x-configurator":{"sensitivity":"public","detail":"basic","defaultText":"catalog"}},
                 "delivery":{"title":"Delivery mode","type":"string","enum":["sync","async"],
                   "x-configurator":{"sensitivity":"public","detail":"basic","choices":[
                     {"value":"sync","label":"Synchronous HTTP","explanation":"Blocks caller until processed"},
                     {"value":"async","label":"Background Queue","explanation":"Queues work asynchronously","deprecated":true,"deprecationMessage":"Use webhook v2"}
                   ]}},
                 "tlsEnabled":{"title":"Enable TLS","type":"boolean",
                   "x-configurator":{"sensitivity":"public","detail":"basic","booleanLabels":{"true":"TLS On","false":"TLS Off"}}},
                 "secretMode":{"title":"Protected mode","type":"string","enum":["strict","relaxed"],
                   "x-configurator":{"sensitivity":"secret","detail":"basic"}},
                 "apiKey":{"title":"API key","type":"string",
                   "x-configurator":{"sensitivity":"secret","detail":"basic"}},
                 "privateHeaders":{"title":"Private headers","type":"object",
                   "additionalProperties":{"type":"string","x-configurator":{"sensitivity":"secret"}},
                   "x-configurator":{"sensitivity":"secret","detail":"basic"}}
               }},
             "presentation":{"defaultJourney":"guided","navigation":"sections",
               "sections":[{"id":"general","title":"General","pointers":["/serviceName","/delivery","/tlsEnabled","/secretMode","/apiKey","/privateHeaders"]}],
               "journeys":[{"id":"guided","title":"Guided","sections":["general"]}]},
             "outputs":{"config.json":{"id":"config","format":"json","targetUpdateMode":"create","restartRequirement":"process",
               "projection":{"op":"object","members":{
                 "service":{"op":"copy","reference":{"scope":"root","path":"/serviceName"}},
                 "delivery":{"op":"copy","reference":{"scope":"root","path":"/delivery"}},
                 "tls":{"op":"copy","reference":{"scope":"root","path":"/tlsEnabled"}},
                 "key":{"op":"copy","reference":{"scope":"root","path":"/apiKey"}}}}}}}
            """)!.AsObject();
        if (conditionalDelivery)
            source["outputs"]!["config.json"]!["projection"]!["members"]!["delivery"]!["when"] =
                JsonNode.Parse("""{"op":"equals","reference":{"scope":"root","path":"/tlsEnabled"},"value":true}""");
        return DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }

    private static readonly string[] ExpectedBooleanLabels = ["TLS Off", "TLS On"];
    private static readonly string[] ExpectedBooleanTokens = ["false", "true"];

    [Test]
    public async Task FieldEditorAndChoiceDialogUseLocalizedChoicePresentationWithoutLeakingSecretChoices()
    {
        using var form = new DefinitionFormModel(RichDefinition().Preparation);
        var root = new TerminalRootEditor(form).Slots;

        var deliverySlot = root.Single(slot => slot.Location.Segments is ["delivery"]);
        IReadOnlyList<DefinitionChoicePresentation> deliveryChoices = TerminalFieldEditor.ChoicePresentations(deliverySlot);
        await Assert.That(deliveryChoices.Count).IsEqualTo(2);
        await Assert.That(deliveryChoices[0].DisplayLabel).IsEqualTo("Synchronous HTTP");
        await Assert.That(deliveryChoices[0].WireToken).IsEqualTo("sync");
        await Assert.That(deliveryChoices[0].Explanation).IsEqualTo("Blocks caller until processed");
        await Assert.That(deliveryChoices[1].IsDeprecated).IsTrue();
        await Assert.That(deliveryChoices[1].DeprecationGuidance).IsEqualTo("Use webhook v2");

        var boolSlot = root.Single(slot => slot.Location.Segments is ["tlsEnabled"]);
        IReadOnlyList<DefinitionChoicePresentation> boolChoices = TerminalFieldEditor.ChoicePresentations(boolSlot);
        await Assert.That(boolChoices.Select(choice => choice.DisplayLabel).ToArray())
            .IsEquivalentTo(ExpectedBooleanLabels);
        await Assert.That(boolChoices.Select(choice => choice.WireToken).ToArray())
            .IsEquivalentTo(ExpectedBooleanTokens);

        var secretEnumSlot = root.Single(slot => slot.Location.Segments is ["secretMode"]);
        await Assert.That(TerminalFieldEditor.ChoicePresentations(secretEnumSlot)).IsEmpty();
        await Assert.That(TerminalFieldEditor.Choices(secretEnumSlot)).IsEmpty();

        using var application = Application.Create();
        application.Init("dotnet");
        using var dialog = new TerminalChoiceDialog(deliveryChoices, form.Locale, currentWireToken: "sync");
        await Assert.That(dialog.X).IsEqualTo(Pos.Center());
        await Assert.That(dialog.Y).IsEqualTo(Pos.Center());
        dialog.SelectIndex(1);
        dialog.ConfirmSelection();
        await Assert.That(dialog.SelectedChoice?.WireToken).IsEqualTo("async");
        await Assert.That(dialog.SelectedChoice?.DisplayLabel).IsEqualTo("Background Queue");
    }

    [Test]
    public async Task SectionNavigatorTracksOpenedAndReviewedCoverageWithoutExposingPrivateMapValues()
    {
        using var form = new DefinitionFormModel(RichDefinition().Preparation);
        form.SetValue(["serviceName"], JsonSerializer.SerializeToElement("orders-api"));
        form.SetValue(["apiKey"], JsonSerializer.SerializeToElement("super-secret-api-key"));
        form.SetValue(["privateHeaders"], JsonSerializer.SerializeToElement(
            new Dictionary<string, string> { ["internal-header-name"] = "super-secret-header" }));

        using var navigator = new TerminalSectionNavigator(form, _ => { });
        await Assert.That(navigator.Sections.Single().SectionId).IsEqualTo("general");
        await Assert.That(navigator.Sections.Single().Coverage).IsEqualTo(SectionReviewCoverage.NotVisited);

        await Assert.That(navigator.ActivateIndex(0)).IsTrue();
        await Assert.That(navigator.Sections.Single().Coverage).IsEqualTo(SectionReviewCoverage.Opened);

        await Assert.That(navigator.ToggleSelectedReviewed()).IsTrue();
        await Assert.That(navigator.Sections.Single().Coverage).IsEqualTo(SectionReviewCoverage.Reviewed);
    }

    [Test]
    public async Task DocumentDialogEnforcesByteLimitDiffPreviewStaleRevisionAndBufferZeroing()
    {
        using var form = new DefinitionFormModel(RichDefinition().Preparation);
        form.SetValue(["serviceName"], JsonSerializer.SerializeToElement("initial-svc"));
        form.SetValue(["apiKey"], JsonSerializer.SerializeToElement("untouched-secret-value"));

        using var dialog = new TerminalDocumentDialog(form, DefinitionDocumentRepresentation.Canonical);
        await Assert.That(dialog.X).IsEqualTo(Pos.Center());
        await Assert.That(dialog.Y).IsEqualTo(Pos.Center());

        byte[] oversized = new byte[(256 * 1024) + 1];
        Array.Fill(oversized, (byte)'a');
        DefinitionDocumentParseResult tooLarge = dialog.TryPreparePreview(oversized);
        await Assert.That(tooLarge.Succeeded).IsFalse();
        await Assert.That(tooLarge.Diagnostics.Any(d => d.Code == "document-limit")).IsTrue();

        byte[] updatedDoc = Encoding.UTF8.GetBytes("""{"answerContractVersion":"0.0.1","values":{"serviceName":"edited-svc","tlsEnabled":true},"omitted":[]}""");
        DefinitionDocumentParseResult preview = dialog.TryPreparePreview(updatedDoc);
        await Assert.That(preview.Succeeded).IsTrue();
        await Assert.That(dialog.PreviewChanges.Any(change => change.Path == DefinitionPath.FromSegments(["serviceName"]))).IsTrue();

        form.SetValue(["delivery"], JsonSerializer.SerializeToElement("async"));
        DefinitionDocumentApplyResult stale = dialog.ApplyPrepared();
        await Assert.That(stale.Succeeded).IsFalse();
        await Assert.That(stale.Code).IsEqualTo("document-stale");

        using var fresh = new TerminalDocumentDialog(form, DefinitionDocumentRepresentation.Canonical);
        DefinitionDocumentParseResult freshPreview = fresh.TryPreparePreview(updatedDoc);
        await Assert.That(freshPreview.Succeeded).IsTrue();
        DefinitionDocumentApplyResult applied = fresh.ApplyPrepared();
        await Assert.That(applied.Succeeded).IsTrue();
        await Assert.That(form.Snapshot().Values["serviceName"].GetString()).IsEqualTo("edited-svc");
        await Assert.That(form.Snapshot().Values["apiKey"].GetString()).IsEqualTo("untouched-secret-value");
        await Assert.That(fresh.BufferByteLength).IsEqualTo(0);
        await Assert.That(fresh.ExportAllVisibleText()).DoesNotContain("\x1b]52;");
        await Assert.That(fresh.ExportAllVisibleText()).DoesNotContain("untouched-secret-value");
    }

    [Test]
    public async Task DiscoveryReachFollowsKeyboardSelectionAndClearsWhenNoMatchesRemain()
    {
        using var form = new DefinitionFormModel(RichDefinition(conditionalDelivery: true).Preparation);
        form.SelectLocale("ar");
        using var dialog = new TerminalDiscoveryDialog(form);
        var results = dialog.SubViews.OfType<ListView>().Single();
        string? SelectedReach() => dialog.SubViews.OfType<Label>()
            .Select(label => label.Text).FirstOrDefault(text => text.Contains("المخرجات", StringComparison.Ordinal));

        dialog.SetSearch("service name");
        await Assert.That(dialog.Matches.Single().Entry.FieldId).IsEqualTo("serviceName");
        await Assert.That(SelectedReach()).IsEqualTo("يصل إلى المخرجات دائمًا");
        var reachLabel = dialog.SubViews.OfType<Label>().Single(label => label.Text == SelectedReach());
        await Assert.That(reachLabel.TextAlignment).IsEqualTo(Alignment.End);
        await Assert.That(reachLabel.CanFocus).IsFalse();

        dialog.SetSearch("delivery mode");
        await Assert.That(SelectedReach()).IsEqualTo("يصل إلى المخرجات بشروط");
        dialog.SetSearch("protected mode");
        await Assert.That(SelectedReach()).IsEqualTo("لا يصل إلى المخرجات");
        dialog.SetSearch("no-matching-setting");
        await Assert.That(SelectedReach()).IsNull();

        dialog.SetSearch("");
        int deliveryIndex = dialog.Matches.ToList().FindIndex(match => match.Entry.FieldId == "delivery");
        await Assert.That(deliveryIndex).IsGreaterThan(0);
        for (int i = 0; i < deliveryIndex; i++)
            results.NewKeyDownEvent(Key.CursorDown);
        await Assert.That(SelectedReach()).IsEqualTo("يصل إلى المخرجات بشروط");
        results.NewKeyDownEvent(Key.Enter);
        await Assert.That(dialog.SelectedPath).IsEqualTo(DefinitionPath.FromSegments(["delivery"]));
    }

    [Test]
    public async Task DiscoveryDialogFiltersFieldsAndJumpsToMatchingField()
    {
        using var form = new DefinitionFormModel(RichDefinition().Preparation);
        form.SetValue(["serviceName"], JsonSerializer.SerializeToElement("catalog-api"));

        using var dialog = new TerminalDiscoveryDialog(form);
        await Assert.That(dialog.X).IsEqualTo(Pos.Center());
        await Assert.That(dialog.Y).IsEqualTo(Pos.Center());

        dialog.SetSearch("tls", DefinitionDiscoveryFilter.MissingRequired);
        await Assert.That(dialog.Matches.Count).IsEqualTo(0);

        dialog.SetSearch("tls", DefinitionDiscoveryFilter.All);
        await Assert.That(dialog.Matches.Any(match => match.Entry.FieldId == "tlsEnabled")).IsTrue();

        await Assert.That(dialog.ActivateMatch(0)).IsTrue();
        await Assert.That(dialog.SelectedPath).IsEqualTo(DefinitionPath.FromSegments(["tlsEnabled"]));
        await Assert.That(form.IsEditorVisible(["tlsEnabled"])).IsTrue();
    }
}
