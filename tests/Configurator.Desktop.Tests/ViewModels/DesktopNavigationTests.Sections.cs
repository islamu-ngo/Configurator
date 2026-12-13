namespace Configurator.Desktop.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;
using Configurator.Presentation;

internal sealed partial class DesktopNavigationTests
{
    [Test]
    public async Task StageAndSectionSelectionPreserveCurrentPreparation()
    {
        using var shell = DesktopTestContext.Root();
        using var navigation = new DesktopNavigationViewModel(shell.Workspace);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
        var preparation = shell.Publisher.Preparation;
        long revision = shell.Workspace.Form!.InputRevision;
        navigation.Layout.Stage = DesktopWorkspaceStage.Review;
        navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        shell.Workspace.SelectedExperience = shell.Workspace.Experiences[1];
        navigation.SelectedSection = navigation.Sections.Single();
        await Assert.That(preparation).IsNotNull();
        await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(preparation);
        await Assert.That(shell.Workspace.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(navigation.SelectedSection!.Id).IsEqualTo("service");
    }

    [Test]
    [Arguments("en", SectionConfigurationStatus.PendingEvaluation, "Evaluation pending · Reviewed")]
    [Arguments("en", SectionConfigurationStatus.UnresolvedApplicability, "Needs prerequisite · Reviewed")]
    [Arguments("ar", SectionConfigurationStatus.PendingEvaluation, "بانتظار التقييم · تمت المراجعة")]
    [Arguments("ar", SectionConfigurationStatus.UnresolvedApplicability, "يتطلب إعدادًا مسبقًا · تمت المراجعة")]
    public async Task PendingSectionHealthRemainsDistinctFromReviewCoverage(
        string locale, SectionConfigurationStatus health, string statusSummary)
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var projected = shell.Navigation.Sections.Single();
        var section = new DesktopSectionViewModel(id: projected.Id, title: projected.Title, description: projected.Description, [],
            projected.Progress, health, SectionReviewCoverage.Reviewed, strings: new DesktopStrings(locale));

        await Assert.That(section.ConfigurationStatus).IsEqualTo(health);
        await Assert.That(section.IsReviewed).IsTrue();
        await Assert.That(section.StatusSummary).IsEqualTo(statusSummary);
    }

    [Test]
    [Arguments("en", "Invalid: 1")]
    [Arguments("ar", "غير الصالح: 1")]
    public async Task OptionalInvalidAnswerBlocksASectionWithoutRequiredFieldsAndReceivesCorrection(
        string locale, string invalidCount)
    {
        var source = JsonNode.Parse(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true))!;
        source["configuration"]!.AsObject().Remove("required");
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true))
            .IsTrue().Because(shell.Status);
        shell.Workspace.SelectedLocale = locale;
        await Assert.That(shell.Workspace.SelectedLocale).IsEqualTo(locale);
        var navigation = shell.Navigation;
        var form = shell.Workspace.Form!;
        var section = navigation.Sections.Single();
        var note = shell.Workspace.Fields.Single(field => field.Id == "note");
        form.SetSectionReviewed(section.Id, reviewed: true);
        int beforeFocus = note.FocusRequestVersion;

        note.Text = "longer-than-eight";

        await Assert.That(navigation.Progress!.Required).IsEqualTo(0);
        await Assert.That(section.ConfigurationStatus).IsEqualTo(SectionConfigurationStatus.Invalid);
        await Assert.That(section.StatusSummary).Contains(invalidCount);
        await Assert.That(section.IsReviewed).IsTrue();
        await Assert.That(shell.Publisher.CanPrepare).IsFalse();
        await Assert.That(navigation.JumpNextRequiredCommand.CanExecute(null)).IsTrue();
        navigation.JumpNextRequiredCommand.Execute(null);
        await Assert.That(note.FocusRequestVersion).IsGreaterThan(beforeFocus);
    }

    [Test]
    [NotInParallel]
    public async Task SectionRailShowsAnAccessibleHealthBadgeThatUpdatesAfterAnEdit()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The section rail fixture did not load.");
                var rail = window.GetNamedControl<ListBox>("SectionRail");
                string? ReadBadge()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    return rail.GetVisualDescendants().OfType<TextBlock>()
                        .Where(element => element is { Name: "SectionHealthBadge", IsEffectivelyVisible: true })
                        .Select(element => Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(element)?.GetName())
                        .SingleOrDefault();
                }
                string? ready = ReadBadge();
                shell.Workspace.Fields.Single(field => field.Id == "note").Text = "longer-than-eight";
                return (ready, invalid: ReadBadge());
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.ready).IsNotNull();
        await Assert.That(result.ready!).Contains("Ready");
        await Assert.That(result.invalid).IsNotNull();
        await Assert.That(result.invalid!).Contains("Invalid: 1");
    }

    [Test]
    public async Task ModifiedSectionFilterTracksSharedUndoWithoutHidingTheCurrentSection()
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var navigation = shell.Navigation;
        var form = shell.Workspace.Form!;
        var section = navigation.Sections.Single();
        navigation.SelectedSection = section;
        navigation.SectionFilterIndex = 2;

        await Assert.That(navigation.FilteredSections.Single()).IsSameReferenceAs(section);
        await Assert.That(navigation.SelectedSectionOutsideFilter).IsTrue();

        form.EditValue(["name"], "edited-service");
        await Assert.That(section.IsChanged).IsTrue();
        await Assert.That(navigation.SelectedSectionOutsideFilter).IsFalse();

        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(section.IsChanged).IsFalse();
        await Assert.That(navigation.SelectedSectionOutsideFilter).IsTrue();
        await Assert.That(navigation.FilteredSections.Single()).IsSameReferenceAs(section);
    }

    [Test]
    [Arguments("Conformance.RootMap")]
    [Arguments("Conformance.RootVariant")]
    public async Task RecursiveRootsRemainReachableWithoutOrdinaryFields(string resource)
    {
        using Stream input = typeof(DesktopNavigationTests).Assembly.GetManifestResourceStream(resource)!;
        using var bytes = new MemoryStream();
        await input.CopyToAsync(bytes).ConfigureAwait(continueOnCapturedContext: true);
        using var shell = DesktopTestContext.Root();
        using var navigation = new DesktopNavigationViewModel(shell.Workspace);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(bytes.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(navigation.Layout.Stage).IsEqualTo(DesktopWorkspaceStage.Configure);
        await Assert.That(navigation.Sections.Count).IsEqualTo(1);
        await Assert.That(navigation.VisibleFields.Single()).IsSameReferenceAs(shell.Workspace.Fields.Single());
        await Assert.That(shell.Workspace.Form!.InputRevision).IsEqualTo(0);
    }

    [Test]
    public async Task RootPagesRetainEditorsAndGlobalMissingCounts()
    {
        JsonObject definition = JsonNode.Parse("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"7cb18fb4-3795-4b09-ab10-e9286b7c0f01","revision":1},
             "project":{"id":"paged-editor","name":"Paged editor"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,
               "x-configurator":{"sensitivity":"public"}},
             "outputs":{"config.json":{"id":"config","format":"json"}}}
            """)!.AsObject();
        JsonObject configuration = definition["configuration"]!.AsObject();
        var properties = new JsonObject();
        var required = new JsonArray();
        for (int index = 0; index < 101; index++)
        {
            string name = "setting" + index;
            properties[name] = JsonNode.Parse("""{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}""");
            required.Add(name);
        }
        configuration["properties"] = properties;
        configuration["required"] = required;
        using var shell = DesktopTestContext.Root();
        using var navigation = new DesktopNavigationViewModel(shell.Workspace);
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(definition.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true))
            .IsTrue().Because(shell.Status);
        await Assert.That(navigation.VisibleFields.Count).IsEqualTo(50);
        var first = navigation.VisibleFields[0];
        first.Text = "draft kept";
        long revision = shell.Workspace.Form!.InputRevision;
        navigation.NextPageCommand.Execute(null);
        await Assert.That(navigation.VisibleFields.Count).IsEqualTo(50);
        navigation.NextPageCommand.Execute(null);
        await Assert.That(navigation.VisibleFields.Count).IsEqualTo(1);
        await Assert.That(navigation.Progress!.Missing).IsEqualTo(100);
        navigation.PreviousPageCommand.Execute(null);
        navigation.PreviousPageCommand.Execute(null);
        await Assert.That(navigation.VisibleFields[0]).IsSameReferenceAs(first);
        await Assert.That(first.Text).IsEqualTo("draft kept");
        await Assert.That(shell.Workspace.Form.InputRevision).IsEqualTo(revision);
        // Authored property order keeps setting100 last, on the third page.
        var correction = shell.Workspace.Form.Validate().Diagnostics.Single(item => item.FieldId == "setting100");
        await Assert.That(navigation.FocusCorrection(correction.FieldId, correction.Location!)).IsTrue();
        await Assert.That(navigation.PageNumber).IsEqualTo(3);
        await Assert.That(navigation.VisibleFields.Single().Id).IsEqualTo("setting100");
        first.Text = "revised";
        await Assert.That(navigation.FocusCorrection(correction.FieldId, correction.Location!)).IsFalse();
        await Assert.That(navigation.PageNumber).IsEqualTo(3);
    }

    [Test]
    [NotInParallel]
    public async Task LoadedDefinitionExposesNamedSectionsWithoutChangingDrafts()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
                var form = shell.Workspace.Form!;
                shell.Workspace.Fields.Single(field => field.Id == "mode").Text = "remote";
                var port = shell.Workspace.Fields.Single(field => field.Id == "port");
                port.Text = "unfinished-number";
                long revision = form.InputRevision;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var sections = window.FindNamedControl<ComboBox>("SectionSelector");
                return (sectionCount: sections?.ItemCount ?? 0,
                    selected: sections?.SelectedItem is DesktopSectionViewModel selected &&
                        !string.IsNullOrWhiteSpace(selected.Title) && sections.SelectionBoxItem is not null,
                    revision: form.InputRevision == revision,
                    sameEditor: ReferenceEquals(objA: port, objB: shell.Workspace.Fields.Single(field => field.Id == "port")),
                    draft: port.Text,
                    readyRequired: window.FindNamedControl<TextBlock>("ReadyRequiredCount")?.Text,
                    expectedReady: form.Projection.ProgressSummary.ReadyRequired.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.sectionCount).IsEqualTo(1);
        await Assert.That(result.selected).IsTrue();
        await Assert.That(result.revision).IsTrue();
        await Assert.That(result.sameEditor).IsTrue();
        await Assert.That(result.draft).IsEqualTo("unfinished-number");
        await Assert.That(result.readyRequired).IsEqualTo(result.expectedReady);
    }
}
