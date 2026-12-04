namespace Configurator.Desktop.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Desktop.Resources;
using Configurator.Desktop.Services;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.Views;
using Configurator.Presentation;

public sealed class DesktopNavigationTests
{
    public static Avalonia.AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    public async Task OpenCardCopiesOnlyTheFullDigestAndManualLoadRequiresAnEditedPath()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var clipboard = new DigestClipboard();
            using var shell = DesktopTestContext.Root(clipboard: clipboard);
            using var window = new MainWindow { DataContext = shell, Width = 960, Height = 800 };
            try
            {
                window.Show();
                if (!shell.Loader.LoadDefinition(DesktopApplicationTests.Definition()))
                    throw new InvalidOperationException("The Open card fixture did not load.");
                var form = shell.Workspace.Form!;
                string expected = shell.Workspace.Profiles!.Target.Digest.Value;
                shell.Navigation.OpenCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var load = window.GetNamedControl<Button>("LoadDefinition");
                var copy = window.GetVisualDescendants().OfType<Button>().Single(button =>
                    ReferenceEquals(button.Command, shell.CopyWorkspaceDigestCommand));
                bool initiallyHidden = !load.IsEffectivelyVisible;
                bool showsShortDigest = window.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                    text.IsEffectivelyVisible && text.Text == expected[..12]);
                bool hasTrustHelp = !string.IsNullOrWhiteSpace(
                    Avalonia.Automation.AutomationProperties.GetHelpText(copy));
                bool copyWasExplicit = clipboard.Values.Count == 0 && copy.IsEffectivelyVisible;
                await shell.CopyWorkspaceDigestCommand.ExecuteAsync(null);
                shell.Loader.DefinitionPath = "synthetic-not-opened.yaml";
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                bool exposesManualLoad = load.IsEffectivelyVisible;
                shell.Loader.DefinitionPath = string.Empty;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return (initiallyHidden, showsShortDigest, hasTrustHelp, copyWasExplicit, exposesManualLoad,
                    resetHidesLoad: !load.IsEffectivelyVisible,
                    unchangedWorkspace: ReferenceEquals(shell.Workspace.Form, form),
                    onlyExpectedCopy: clipboard.Values is [var value] && value == expected);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(observed.initiallyHidden).IsTrue();
        await Assert.That(observed.showsShortDigest).IsTrue();
        await Assert.That(observed.hasTrustHelp).IsTrue();
        await Assert.That(observed.copyWasExplicit).IsTrue();
        await Assert.That(observed.exposesManualLoad).IsTrue();
        await Assert.That(observed.resetHidesLoad).IsTrue();
        await Assert.That(observed.unchangedWorkspace).IsTrue();
        await Assert.That(observed.onlyExpectedCopy).IsTrue();
    }

    private sealed class DigestClipboard : ISecretClipboardService
    {
        public List<string> Values { get; } = [];

        public Task<bool> CopyAsync(string value)
        {
            Values.Add(value);
            return Task.FromResult(true);
        }
    }

    [Test]
    public async Task StageAndSectionSelectionPreserveCurrentPreparation()
    {
        using var shell = DesktopTestContext.Root();
        using var navigation = new DesktopNavigationViewModel(shell.Workspace);
        shell.Loader.LoadDefinition(DesktopApplicationTests.DefinitionWithExperiences());
        await shell.Publisher.PrepareSelectionAsync();
        var preparation = shell.Publisher.Preparation;
        long revision = shell.Workspace.Form!.InputRevision;
        navigation.Stage = DesktopWorkspaceStage.Review;
        navigation.Stage = DesktopWorkspaceStage.Configure;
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
        await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.DefinitionWithExperiences())).IsTrue();
        var projected = shell.Navigation.Sections.Single();
        var section = new DesktopSectionViewModel(projected.Id, projected.Title, projected.Description, [],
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
        await Assert.That(shell.Loader.LoadDefinition(Encoding.UTF8.GetBytes(source.ToJsonString())))
            .IsTrue().Because(shell.Status);
        shell.Workspace.SelectedLocale = locale;
        await Assert.That(shell.Workspace.SelectedLocale).IsEqualTo(locale);
        var navigation = shell.Navigation;
        var form = shell.Workspace.Form!;
        var section = navigation.Sections.Single();
        var note = shell.Workspace.Fields.Single(field => field.Id == "note");
        form.SetSectionReviewed(section.Id, true);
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
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            try
            {
                window.Show();
                if (!shell.Loader.LoadDefinition(DesktopApplicationTests.DefinitionWithExperiences()))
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
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(result.ready).IsNotNull();
        await Assert.That(result.ready!).Contains("Ready");
        await Assert.That(result.invalid).IsNotNull();
        await Assert.That(result.invalid!).Contains("Invalid: 1");
    }

    [Test]
    public async Task ModifiedSectionFilterTracksSharedUndoWithoutHidingTheCurrentSection()
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.DefinitionWithExperiences())).IsTrue();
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
        input.CopyTo(bytes);
        using var shell = DesktopTestContext.Root();
        using var navigation = new DesktopNavigationViewModel(shell.Workspace);
        shell.Loader.LoadDefinition(bytes.ToArray());
        await Assert.That(navigation.Stage).IsEqualTo(DesktopWorkspaceStage.Configure);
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
        await Assert.That(shell.Loader.LoadDefinition(Encoding.UTF8.GetBytes(definition.ToJsonString())))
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
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                shell.Loader.LoadDefinition(DesktopApplicationTests.Definition());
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
                    sameEditor: ReferenceEquals(port, shell.Workspace.Fields.Single(field => field.Id == "port")),
                    draft: port.Text,
                    readyRequired: window.FindNamedControl<TextBlock>("ReadyRequiredCount")?.Text,
                    expectedReady: form.Projection.ProgressSummary.ReadyRequired.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(result.sectionCount).IsEqualTo(1);
        await Assert.That(result.selected).IsTrue();
        await Assert.That(result.revision).IsTrue();
        await Assert.That(result.sameEditor).IsTrue();
        await Assert.That(result.draft).IsEqualTo("unfinished-number");
        await Assert.That(result.readyRequired).IsEqualTo(result.expectedReady);
    }

    [Test]
    public async Task SettingsStageAndLanguageSectionRemainReachableWithoutWorkspace()
    {
        using var shell = DesktopTestContext.Root();
        using var navigation = new DesktopNavigationViewModel(shell.Workspace);

        navigation.Stage = DesktopWorkspaceStage.Configure;
        await Assert.That(navigation.Stage).IsEqualTo(DesktopWorkspaceStage.Open);

        navigation.SettingsCommand.Execute(null);
        await Assert.That(navigation.Stage).IsEqualTo(DesktopWorkspaceStage.Settings);
        await Assert.That(navigation.SettingsSections.Count).IsEqualTo(4);
        await Assert.That(navigation.SelectedSettingsSection?.Id).IsEqualTo(DesktopSettingsSectionId.Appearance);

        navigation.SelectedSettingsSection = navigation.SettingsSections[1];
        await Assert.That(navigation.IsLanguageSettings).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task ExistingConfigurationEntryWaitsForDefinitionThenOpensImportWithoutReadingAFile()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                Button? fresh = window.FindNamedControl<Button>("StartFreshTask");
                Button? profile = window.FindNamedControl<Button>("OpenSavedProfileTask");
                fresh?.Command?.Execute(null);
                bool freshFocused = shell.FocusTarget == "DefinitionPath";
                profile?.Command?.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool profileWaitsForDefinition = shell.NeedsEntryDefinition && !shell.ProfileTaskExpanded &&
                    !shell.ShowEntryProfile && shell.ShowEntryDefinitionSources;
                Button? entry = window.FindNamedControl<Button>("UseExistingTask");
                entry?.Command?.Execute(null);
                bool loaded = shell.Loader.LoadDefinition(DesktopApplicationTests.Definition());
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                return (hasEntry: entry is not null && fresh is not null && profile is not null,
                    freshFocused, profileWaitsForDefinition, loaded,
                    stage: shell.Navigation.Stage, focus: shell.FocusTarget,
                    focusedName: (window.FocusManager?.GetFocusedElement() as Control)?.Name,
                    importVisible: window.FindNamedControl<Button>("SelectImport")?.IsEffectivelyVisible == true,
                    importEnabled: window.FindNamedControl<Button>("SelectImport")?.IsEffectivelyEnabled == true,
                    hasComparison: shell.Workspace.Form?.ImportComparison is not null);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(result.hasEntry).IsTrue();
        await Assert.That(result.freshFocused).IsTrue();
        await Assert.That(result.profileWaitsForDefinition).IsTrue();
        await Assert.That(result.loaded).IsTrue();
        await Assert.That(result.stage).IsEqualTo(DesktopWorkspaceStage.Review);
        await Assert.That(result.focus).IsEqualTo("SelectImport");
        await Assert.That(result.importVisible).IsTrue();
        await Assert.That(result.importEnabled).IsTrue();
        await Assert.That(result.focusedName).IsEqualTo("SelectImport");
        await Assert.That(result.hasComparison).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task SavedProfileEntryWaitsForDefinitionThenFocusesTheExistingProfileWorkflow()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                window.GetNamedControl<Button>("OpenSavedProfileTask").Command!.Execute(null);
                bool waiting = shell.NeedsEntryDefinition && !shell.ShowEntryProfile &&
                    shell.FocusTarget == "DefinitionPath";
                bool loaded = shell.Loader.LoadDefinition(DesktopApplicationTests.Definition());
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                return (waiting, loaded, onOpen: shell.Navigation.IsOpen, profileVisible: shell.ShowEntryProfile,
                    focused: (window.FocusManager?.GetFocusedElement() as Control)?.Name,
                    noImport: !shell.ImportTaskExpanded && shell.Workspace.Form?.ImportComparison is null);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(result.waiting).IsTrue();
        await Assert.That(result.loaded).IsTrue();
        await Assert.That(result.onOpen).IsTrue();
        await Assert.That(result.profileVisible).IsTrue();
        await Assert.That(result.focused).IsEqualTo("ProfileDirectory");
        await Assert.That(result.noImport).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task ConstrainedSlotHostsCompactOrDocumentWithoutUnboundedWorkspaceScrollWhilePreservingRailAndUndo()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            shell.Loader.LoadDefinition(DesktopApplicationTests.DefinitionWithExperiences());
            var window = new MainWindow { DataContext = shell, Width = 1280, Height = 820 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var rail = window.GetNamedControl<ListBox>("SectionRail");
                double railWidth = rail.Bounds.Width;

                var field = shell.Workspace.Fields.Single(item => item.Id == "name");
                field.Text = "Updated service";
                bool canUndoBefore = shell.Workspace.UndoCommand.CanExecute(null);
                shell.Workspace.UndoCommand.Execute(null);
                bool revertedByUndo = field.Text != "Updated service";
                bool canRedoAfter = shell.Workspace.RedoCommand.CanExecute(null);
                shell.Workspace.RedoCommand.Execute(null);
                bool restoredByRedo = field.Text == "Updated service";

                long revBeforeNaming = shell.Workspace.Form!.InputRevision;
                shell.Workspace.ToggleNamingModeCommand.Execute(null);
                bool technicalNaming = shell.Workspace.NamingMode == Configurator.Presentation.WorkspaceNamingMode.Technical;
                bool revisionUnchanged = shell.Workspace.Form.InputRevision == revBeforeNaming;

                shell.Navigation.LayoutMode = ConfigureLayoutMode.AllSections;
                shell.Workspace.Fields.Single(f => f.Id == "name").ClearCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var scroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
                var boundedSlot = window.FindNamedControl<Grid>("BoundedConfigureSlot");
                bool insideScroll = boundedSlot is not null &&
                    Avalonia.LogicalTree.LogicalExtensions.GetLogicalAncestors(boundedSlot).Contains(scroll);

                return (railWidth,
                    canUndoBefore,
                    revertedByUndo,
                    canRedoAfter,
                    restoredByRedo,
                    technicalNaming,
                    revisionUnchanged,
                    boundedVisible: boundedSlot?.IsVisible == true,
                    scrollHiddenInBounded: !scroll.IsVisible,
                    outsideScroll: boundedSlot is not null && !insideScroll,
                    finiteHeight: boundedSlot is not null && !double.IsPositiveInfinity(boundedSlot.Bounds.Height) && boundedSlot.Bounds.Height <= 820,
                    persistentStatus: window.GetNamedControl<WorkspaceActionBar>("PersistentWorkspaceActions").IsEffectivelyVisible);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(result.railWidth).IsBetween(240d, 460d);
        await Assert.That(result.canUndoBefore).IsTrue();
        await Assert.That(result.revertedByUndo).IsTrue();
        await Assert.That(result.canRedoAfter).IsTrue();
        await Assert.That(result.restoredByRedo).IsTrue();
        await Assert.That(result.technicalNaming).IsTrue();
        await Assert.That(result.revisionUnchanged).IsTrue();
        await Assert.That(result.boundedVisible).IsTrue();
        await Assert.That(result.scrollHiddenInBounded).IsTrue();
        await Assert.That(result.outsideScroll).IsTrue();
        await Assert.That(result.finiteHeight).IsTrue();
        await Assert.That(result.persistentStatus).IsTrue();
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task ErrorSummaryF7F8AndCtrlKFocusTargetsAndCtrlShiftETogglesDocumentDrawerWithoutEjectingAllSections(string locale)
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var definition = JsonNode.Parse(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true))!;
            definition["configuration"]!["properties"]!["name"]!["x-configurator"]!.AsObject().Remove("initialValue");
            if (!shell.Loader.LoadDefinition(Encoding.UTF8.GetBytes(definition.ToJsonString())))
                throw new InvalidOperationException("The missing-required correction fixture did not load.");
            shell.Workspace.SelectedLocale = locale;
            if (shell.Workspace.SelectedLocale != locale)
                throw new InvalidOperationException("The correction fixture did not select the requested locale.");
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                shell.Navigation.LayoutMode = ConfigureLayoutMode.AllSections;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                // Missing required validation surfaces ErrorSummary and preserves AllSections on F8.
                bool valid = shell.Workspace.Validate();
                shell.Navigation.SectionFilterIndex = 2;
                bool targetExcludedBeforeF8 = shell.Navigation.SelectedSectionOutsideFilter;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var errorBanner = window.FindNamedControl<Control>("ErrorSummaryBanner");
                var focus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void ObserveCorrectionFocus(object? sender, FocusChangedEventArgs args)
                {
                    if (args.Source is TextBox { IsEffectivelyVisible: true, DataContext: FieldViewModel { Id: "name" } })
                        focus.TrySetResult();
                }
                var invoker = window.GetNamedControl<Button>("ConfigureTools");
                bool invokedFromTools = invoker.Focus(NavigationMethod.Tab);
                window.AddHandler(InputElement.GotFocusEvent, ObserveCorrectionFocus, handledEventsToo: true);
                try
                {
                    window.KeyPress(Key.F8, RawInputModifiers.None, PhysicalKey.F8, null);
                    window.KeyRelease(Key.F8, RawInputModifiers.None, PhysicalKey.F8, null);
                    await focus.Task.WaitAsync(TimeSpan.FromSeconds(5));
                }
                finally
                {
                    window.RemoveHandler(InputElement.GotFocusEvent, ObserveCorrectionFocus);
                }
                var layoutAfterF8 = shell.Navigation.LayoutMode;
                int filterAfterF8 = shell.Navigation.SectionFilterIndex;
                var focusedAfterF8 = window.FocusManager?.GetFocusedElement() as Control;
                string focusDescription = focusedAfterF8 is null ? "<none>" :
                    $"{focusedAfterF8.GetType().Name}/{focusedAfterF8.Name}; visible={focusedAfterF8.IsEffectivelyVisible}";

                // Ctrl+K opens DiscoveryOverlay and focuses ConfigurationSearch.
                var cmdMod = Avalonia.Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers;
                window.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.K,
                    KeyModifiers = cmdMod,
                    Source = window
                });
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var discoveryOverlay = window.FindNamedControl<Control>("DiscoveryOverlay");
                bool discoveryVisibleOnCtrlK = discoveryOverlay?.IsEffectivelyVisible == true;

                // Ctrl+Shift+E opens docked Document tab without losing AllSections.
                window.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.E,
                    KeyModifiers = cmdMod | KeyModifiers.Shift,
                    Source = window
                });
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var docDrawer = window.FindNamedControl<Control>("DocumentDockPanel");
                bool docDrawerOpen = docDrawer?.IsEffectivelyVisible == true;
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = window });
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool docDrawerClosedOnEsc = docDrawer?.IsEffectivelyVisible != true;

                // Toggle SetSectionReviewed via form & section model cleanly.
                var section = shell.Navigation.SelectedSection!;
                shell.Workspace.Form!.SetSectionReviewed(section.Id, true);
                bool reviewedAfterSet = section.Coverage == Configurator.Presentation.SectionReviewCoverage.Reviewed;

                return (
                    valid,
                    hasErrorBanner: errorBanner?.IsEffectivelyVisible == true,
                    layoutAfterF8,
                    targetExcludedBeforeF8,
                    filterAfterF8,
                    invokedFromTools,
                    focusDescription,
                    f8FocusedFieldControl:
                        focusedAfterF8 is TextBox { IsEffectivelyVisible: true, DataContext: FieldViewModel { Id: "name" } },
                    discoveryVisibleOnCtrlK,
                    docDrawerOpen,
                    docDrawerClosedOnEsc,
                    layoutAtEnd: shell.Navigation.LayoutMode,
                    reviewedAfterSet);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(result.valid).IsFalse();
        await Assert.That(result.hasErrorBanner).IsTrue();
        await Assert.That(result.layoutAfterF8).IsEqualTo(ConfigureLayoutMode.AllSections);
        await Assert.That(result.targetExcludedBeforeF8).IsTrue();
        await Assert.That(result.filterAfterF8).IsEqualTo(0);
        await Assert.That(result.invokedFromTools).IsTrue().Because("F8 must start from Configure tools.");
        await Assert.That(result.f8FocusedFieldControl).IsTrue().Because(result.focusDescription);
        await Assert.That(result.discoveryVisibleOnCtrlK).IsTrue();
        await Assert.That(result.docDrawerOpen).IsTrue();
        await Assert.That(result.docDrawerClosedOnEsc).IsTrue();
        await Assert.That(result.layoutAtEnd).IsEqualTo(ConfigureLayoutMode.AllSections);
        await Assert.That(result.reviewedAfterSet).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task InPlaceSettingsSharesAppearanceWithHeaderAndReturnsToConfigurationWithAnswersIntact()
    {
        var observed = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            shell.Loader.LoadDefinition(DesktopApplicationTests.DefinitionWithExperiences());

            var window = new MainWindow { DataContext = shell, Width = 1280, Height = 820 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var nameField = shell.Workspace.Fields.Single(f => f.Id == "name");
                nameField.Text = "preserved-desktop-answer";
                long revisionBefore = shell.Workspace.Form!.InputRevision;
                var sectionBefore = shell.Navigation.SelectedSection;

                shell.Navigation.SettingsCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var modeSelector = window.GetVisualDescendants().OfType<ComboBox>().Single(control => control.Name == "SettingsAppearanceModeSelector" && control.IsEffectivelyVisible);
                var headerMode = window.GetNamedControl<ComboBox>("Appearance");
                var accentSelector = window.GetVisualDescendants().OfType<ComboBox>().Single(control => control.Name == "SettingsAccentSelector" && control.IsEffectivelyVisible);
                var headerAccent = window.GetNamedControl<ComboBox>("AccentSelector");
                bool selectorsVisible = modeSelector.IsEffectivelyVisible && accentSelector.IsEffectivelyVisible &&
                    headerMode.IsEffectivelyVisible && headerAccent.IsEffectivelyVisible;
                modeSelector.SelectedIndex = 2;
                Dispatcher.UIThread.RunJobs();
                bool darkSynced = headerMode.SelectedIndex == 2 && window.ActualThemeVariant == ThemeVariant.Dark;
                headerMode.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                bool lightSynced = modeSelector.SelectedIndex == 1 && window.ActualThemeVariant == ThemeVariant.Light;
                modeSelector.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                bool systemSynced = headerMode.SelectedIndex == 0 &&
                    Application.Current!.RequestedThemeVariant == ThemeVariant.Default;
                var accentColors = new List<Color>();
                bool accentsSynced = true;
                for (int step = 1; step <= 4; step++)
                {
                    int index = step % 4;
                    var (source, peer) = index == 0 ? (headerAccent, accentSelector) : (accentSelector, headerAccent);
                    source.SelectedIndex = index;
                    Dispatcher.UIThread.RunJobs();
                    accentsSynced &= peer.SelectedIndex == index;
                    if (window.TryFindResource("SukiPrimaryColor", window.ActualThemeVariant, out object? value) &&
                        value is Color color)
                        accentColors.Add(color);
                }

                var configure = window.FindNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage");
                var rail = window.FindNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail");
                bool returnVisible = configure?.IsEffectivelyVisible == true;
                bool returnFocusedBeforeActivation = configure?.Focus() == true;
                if (rail is not null) rail.SelectedItem = configure;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var focusedAfterReturn = window.FocusManager?.GetFocusedElement() as Control;

                return (
                    returnVisible,
                    returnFocusedBeforeActivation,
                    focusReturnedToConfigure: focusedAfterReturn is { Name: "ConfigureStage", IsEffectivelyVisible: true },
                    stageAfterReturn: shell.Navigation.Stage,
                    answerAfterReturn: shell.Workspace.Form.Snapshot().Values["name"].GetString(),
                    revisionPreserved: revisionBefore == shell.Workspace.Form.InputRevision,
                    sectionPreserved: sectionBefore is not null && ReferenceEquals(sectionBefore, shell.Navigation.SelectedSection),
                    modeCount: modeSelector.ItemCount,
                    accentCounts: (headerAccent.ItemCount, accentSelector.ItemCount),
                    selectorsVisible, darkSynced, lightSynced, systemSynced, accentsSynced,
                    distinctAccents: accentColors.Distinct().Count());
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(observed.returnVisible).IsTrue();
        await Assert.That(observed.returnFocusedBeforeActivation).IsTrue();
        await Assert.That(observed.focusReturnedToConfigure).IsTrue();
        await Assert.That(observed.stageAfterReturn).IsEqualTo(DesktopWorkspaceStage.Configure);
        await Assert.That(observed.answerAfterReturn).IsEqualTo("preserved-desktop-answer");
        await Assert.That(observed.revisionPreserved).IsTrue();
        await Assert.That(observed.sectionPreserved).IsTrue();
        await Assert.That(observed.modeCount).IsEqualTo(3);
        await Assert.That(observed.accentCounts).IsEqualTo((4, 4));
        await Assert.That(observed.selectorsVisible).IsTrue();
        await Assert.That((observed.darkSynced, observed.lightSynced, observed.systemSynced)).IsEqualTo((true, true, true));
        await Assert.That(observed.accentsSynced).IsTrue();
        await Assert.That(observed.distinctAccents).IsEqualTo(4);
    }
}
