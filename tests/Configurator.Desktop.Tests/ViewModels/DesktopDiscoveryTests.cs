namespace Configurator.Desktop.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Desktop.Views.Windows;

internal sealed class DesktopDiscoveryTests
{
    public static AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    public async Task ControllerImpactShowsOneAffordanceAndOnlyDeclaredDependentPaths()
    {
        const string privateAnswer = "synthetic-controller-private-answer";
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The controller impact fixture did not load.");
                var form = shell.Workspace.Form!;
                form.EditValue(["owner", "name"], privateAnswer);
                long revision = form.InputRevision;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var controller = shell.Workspace.Fields.Single(field => field.Id == "mode");
                var impact = window.GetVisualDescendants().OfType<Button>().Single(button =>
                    ReferenceEquals(objA: button.DataContext, objB: controller) && button.IsEffectivelyVisible &&
                    Equals(objA: button.Content, objB: controller.ControllerImpactSummary));
                var flyout = (Flyout)impact.Flyout!;
                flyout.ShowAt(impact);
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    var dependents = ((ScrollViewer)flyout.Content!).GetVisualDescendants()
                        .OfType<TextBlock>().Where(text => text.IsEffectivelyVisible)
                        .Select(text => text.Text).OfType<string>().ToArray();
                    return (dependents, unchanged: form.InputRevision == revision,
                        repeated: window.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                            ReferenceEquals(objA: text.DataContext, objB: controller) && text.IsEffectivelyVisible &&
                            text.Text?.Contains(controller.ControllerImpactSummary, StringComparison.Ordinal) == true));
                }
                finally { flyout.Hide(); }
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(25)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.dependents).IsEquivalentTo(["/port"]);
        await Assert.That(observed.unchanged).IsTrue();
        await Assert.That(observed.repeated).IsFalse();
    }

    [Test]
    public async Task DiscoveryExcludesAnswersAndPrivateKeysAndPreservesPreparation()
    {
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
        var form = shell.Workspace.Form!;
        shell.Workspace.Fields.Single(field => field.Id == "text").Text = "synthetic-answer-custody-9d02";
        form.SetValue(DefinitionPath.Parse("/named"), JsonSerializer.SerializeToElement(
            new Dictionary<string, int> { ["synthetic-private-key-9d02"] = 4 }));
        await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
        var preparation = shell.Publisher.Preparation;
        long revision = form.InputRevision;
        foreach (string query in new[] { "synthetic-answer-custody-9d02", "synthetic-private-key-9d02" })
        {
            shell.Navigation.SearchText = query;
            await Assert.That(shell.Navigation.DiscoveryTotal).IsEqualTo(0);
            await Assert.That(shell.Navigation.DiscoveryResults.Count).IsEqualTo(0);
        }
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(preparation).IsNotNull();
        await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(preparation);
        await Assert.That(form.Snapshot().Values["named"].GetProperty("synthetic-private-key-9d02").GetInt32()).IsEqualTo(4);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task QueryLimitsGiveSafeFeedbackWithoutChangingAcceptedDiscovery(bool terms)
    {
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
        shell.Navigation.SearchText = "text";
        long revision = shell.Workspace.Form!.InputRevision;
        shell.Navigation.SearchText = terms ? string.Join(" ", Enumerable.Repeat("term", 17)) : new string('x', 257);
        await Assert.That(shell.Navigation.DiscoveryGuidance).IsNotEmpty();
        await Assert.That(shell.Navigation.DiscoveryResults.Count).IsEqualTo(0);
        await Assert.That(shell.Workspace.Form.DiscoveryQuery).IsEqualTo("text");
        await Assert.That(shell.Workspace.Form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task InactiveResultsExplainApplicabilityWithoutChangingControllers()
    {
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Navigation.IncludeInactive = true;
        shell.Navigation.SearchText = "Port";
        var result = shell.Navigation.DiscoveryResults.Single(match => match.Entry.FieldId == "port");
        long revision = shell.Workspace.Form!.InputRevision;
        shell.Navigation.SelectedDiscoveryResult = result;
        await Assert.That(result.Entry.IsActive).IsFalse();
        await Assert.That(shell.Navigation.DiscoveryGuidance).IsNotEmpty();
        await Assert.That(shell.Workspace.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(shell.Workspace.Form.GetFieldEditor("mode").Input.Text).IsEqualTo("local");
        await Assert.That(shell.Workspace.Form.Snapshot().Values.ContainsKey("mode")).IsFalse();
    }

    [Test]
    public async Task DiscoveryFocusesEscapedRootAndEditsItsLiteralKey()
    {
        Definition definition = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"80bc1006-bdd2-4c60-982a-60144240bcd7","revision":1},
             "project":{"id":"escaped-root","name":"Escaped root"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
               "properties":{"a~/b":{"type":"string","title":"Endpoint","x-configurator":{"sensitivity":"public","detail":"basic"}}}},
             "presentation":{"defaultJourney":"configure",
               "sections":[{"id":"network","title":"Network","pointers":["/a~0~1b"]}],
               "journeys":[{"id":"configure","title":"Configure","sections":["network"]}]},
             "outputs":{"config.json":{"format":"json"}}}
            """u8.ToArray());
        using var shell = DesktopTestContext.Root();
        shell.Loader.Explorer.Show(definition, shell.Workspace.Strings);
        var preview = shell.Loader.Explorer.Sections.Single().Fields.Single();
        await Assert.That(preview.WireKey).IsEqualTo("a~/b");
        await Assert.That(preview.Id).IsEqualTo(DefinitionFieldId.Parse(
            "f-d4f546b199897b7ad61bfe305857ca98b2c75d4c2d1cd132de2ed67a6287f9df"));
        shell.Loader.Explorer.Close();

        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(definition.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var editor = shell.Workspace.Fields.Single();
        int focus = editor.FocusRequestVersion;
        shell.Navigation.SearchText = "Endpoint";
        shell.Navigation.SelectedDiscoveryResult = shell.Navigation.DiscoveryResults.Single();
        await Assert.That(editor.FocusRequestVersion).IsGreaterThan(focus);
        editor.Text = "sample";
        var values = shell.Workspace.Form!.Snapshot().Values;
        await Assert.That(values["a~/b"].GetString()).IsEqualTo("sample");
        await Assert.That(values.ContainsKey(editor.Id)).IsFalse();
    }

    [Test]
    public async Task DiscoveryPagesPublicMetadataAndDoesNotSupplyAbsentContainers()
    {
        JsonObject source = JsonNode.Parse("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"06d0cbe3-673e-4a34-8520-e9452d293ee2","revision":1},
             "project":{"id":"discovery-pages","name":"Discovery pages"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,
               "x-configurator":{"sensitivity":"public"}},
             "outputs":{"config.json":{"format":"json"}}}
            """)!.AsObject();
        var properties = new JsonObject();
        for (int index = 0; index < 31; index++)
            properties["setting" + index] = new JsonObject
            {
                ["type"] = "string",
                ["title"] = "Searchable setting " + index,
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public", ["detail"] = "basic" }
            };
        source["configuration"]!["properties"] = properties;
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true);
        shell.Navigation.SearchText = "Searchable";
        await Assert.That(shell.Navigation.DiscoveryTotal).IsEqualTo(31);
        await Assert.That(shell.Navigation.DiscoveryResults.Count).IsEqualTo(25);
        shell.Navigation.NextDiscoveryPageCommand.Execute(null);
        await Assert.That(shell.Navigation.DiscoveryResults.Count).IsEqualTo(6);
        var retired = shell.Navigation.DiscoveryResults[0];
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
        shell.Navigation.SelectedDiscoveryResult = retired;
        await Assert.That(shell.Navigation.SelectedDiscoveryResult).IsNull();
        shell.Navigation.SearchText = "named";
        shell.Navigation.SelectedDiscoveryResult = shell.Navigation.DiscoveryResults
            .Single(match => match.Entry.FieldId == "named" && match.Entry.RelativePath.Count == 0);
        await Assert.That(shell.Workspace.Form!.InputRevision).IsEqualTo(0);
        await Assert.That(shell.Workspace.Form.Snapshot().Values.ContainsKey("named")).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task ConfigurationExposesMetadataSearchWithoutChangingAnswers()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
                long revision = shell.Workspace.Form!.InputRevision;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var search = window.FindNamedControl<TextBox>("ConfigurationSearch");
                return (present: search is not null, revision: shell.Workspace.Form.InputRevision == revision);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.present).IsTrue();
        await Assert.That(result.revision).IsTrue();
    }
}
