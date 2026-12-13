namespace Configurator.Desktop.Tests;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Shell;

internal sealed partial class DesktopApplicationTests
{
    [Test]
    [NotInParallel]
    public async Task KeyboardTabAndValidationMoveActualFocusToNamedControls()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("OpenStage");
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var path = window.GetNamedControl<TextBox>("DefinitionPath");
            bool pathFocused = path.Focus();
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            window.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            bool tabMoved = window.GetNamedControl<Button>("SelectDefinition").IsFocused;
            string tabTarget = (window.FocusManager?.GetFocusedElement() as Control)?.Name ?? "unnamed";
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage");
            Input<TextBox>(window, "Service name").Text = " ";
            Dispatcher.UIThread.RunJobs();
            Click(window.GetNamedControl<Button>("Validate"));
            bool errorFocused = Input<TextBox>(window, "Service name").IsFocused;
            Input<TextBox>(window, "Service name").Text = "Keyboard service";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await shell.ReviewAndPrepareCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            bool prepared = ((DesktopShellViewModel)window.DataContext!).Publisher.CanSave;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            return (pathFocused, tabTarget, tabMoved, errorFocused, prepared,
                discarded: !((DesktopShellViewModel)window.DataContext!).Publisher.CanSave);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.pathFocused).IsTrue();
        await Assert.That(result.tabMoved).IsTrue().Because("Actual Tab target: " + result.tabTarget);
        await Assert.That(result.errorFocused).IsTrue();
        await Assert.That(result.prepared).IsTrue();
        await Assert.That(result.discarded).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task CollapsingAnOptionalGroupPreservesItsAnswerUntilExplicitClear()
    {
        const string answer = "synthetic-group-owner";
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            var owner = shell.Workspace.Fields.OfType<ObjectFieldViewModel>().Single(field => field.Id == "owner");
            var group = window.GetVisualDescendants().OfType<Expander>().Single(control =>
                control.IsEffectivelyVisible && ReferenceEquals(objA: control.DataContext, objB: owner));
            var form = shell.Workspace.Form!;
            Input<TextBox>(window, "Owner name").Text = answer;
            long revision = form.InputRevision;

            void SetExpanded(bool value)
            {
                group.IsExpanded = value;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            SetExpanded(value: false);
            bool collapsed = !owner.IsExpanded && !RenderedField(window, "Owner name") &&
                RenderedField(window, "Owner");
            bool unchanged = form.InputRevision == revision &&
                form.Snapshot().Values["owner"].GetProperty("name").GetString() == answer;
            SetExpanded(value: true);
            var editor = Input<TextBox>(window, "Owner name");
            bool restored = owner.IsExpanded && editor.Text == answer && editor.PasswordChar != '\0';
            owner.ClearCommand.Execute(null);
            return (collapsed, unchanged, restored, cleared: !form.Snapshot().Values.ContainsKey("owner"));
        }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.collapsed).IsTrue();
        await Assert.That(result.unchanged).IsTrue();
        await Assert.That(result.restored).IsTrue();
        await Assert.That(result.cleared).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task OptionalEditorControlRestoresDefaultsWithoutHidingActiveCorrections()
    {
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            bool authoredDefaults = !RenderedField(window, "Advanced note") &&
                RenderedField(window, "Owner") && RenderedField(window, "Mode");
            var optional = window.GetNamedControl<CheckBox>("OptionalEditors");
            optional.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            bool shown = RenderedField(window, "Advanced note");
            Input<TextBox>(window, "Advanced note").Text = new string('a', 9);
            Dispatcher.UIThread.RunJobs();
            optional.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            bool invalidShown = RenderedField(window, "Advanced note");
            bool ready = shell.Workspace.Validate();
            shell.Workspace.Fields.Single(field => field.Id == "note").ClearCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            bool correctedShown = RenderedField(window, "Advanced note");
            bool omitted = !shell.Workspace.Form!.Snapshot().Values.ContainsKey("note");
            bool correctedReady = shell.Workspace.Validate();
            optional.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            optional.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            return (authoredDefaults, shown, invalidShown, ready, correctedShown, omitted, correctedReady,
                restored: !RenderedField(window, "Advanced note"));
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.authoredDefaults).IsTrue();
        await Assert.That(result.shown).IsTrue();
        await Assert.That(result.invalidShown).IsTrue();
        await Assert.That(result.ready).IsFalse();
        await Assert.That(result.correctedShown).IsTrue();
        await Assert.That(result.omitted).IsTrue();
        await Assert.That(result.correctedReady).IsTrue();
        await Assert.That(result.restored).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task AuthoredExperienceControlPreservesEditorsAnswersAndPreparedOutput()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var experience = window.GetNamedControl<ComboBox>("Experience");
            var optional = window.GetNamedControl<CheckBox>("OptionalEditors");
            var note = shell.Workspace.Fields.Single(field => field.Id == "note");
            TextBox editor = Input<TextBox>(window, "Service name");
            EnterReview(window);
            Click(window.GetNamedControl<Button>("PrepareSelection"));
            await CompletePreparationAsync(shell).ConfigureAwait(continueOnCapturedContext: true);
            Dispatcher.UIThread.RunJobs();
            var preparation = shell.Publisher.Preparation;
            long revision = shell.Workspace.Form!.InputRevision;
            string status = shell.Status;
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage");
            bool initiallyHidden = !note.IsVisible;
            experience.SelectedItem = shell.Workspace.Experiences.Single(item => item.Id == "inspection");
            // Journeys select layout in v2; optional detail is a deliberate view action.
            optional.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            bool selected = shell.Workspace.Form.SelectedExperienceId == "inspection" && note.IsVisible;
            experience.SelectedItem = shell.Workspace.Experiences.Single(item => item.Id == "deployment");
            Dispatcher.UIThread.RunJobs();
            bool defaultsRestored = !note.IsVisible;
            optional.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            bool expanded = note.IsVisible;
            optional.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            return (initiallyHidden, selected, defaultsRestored, expanded,
                restored: !note.IsVisible,
                sameEditor: ReferenceEquals(objA: editor, objB: Input<TextBox>(window, "Service name")) &&
                    ReferenceEquals(objA: note, objB: shell.Workspace.Fields.Single(field => field.Id == "note")),
                revisionPreserved: revision == shell.Workspace.Form.InputRevision,
                preparationPreserved: preparation is not null && ReferenceEquals(objA: preparation, objB: shell.Publisher.Preparation),
                statusPreserved: status == shell.Status,
                titles: experience.GetVisualDescendants().OfType<TextBlock>()
                    .Any(text => text.Text == "Prepare deployment" && text.IsEffectivelyVisible && text.Bounds.Width > 0));
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.initiallyHidden).IsTrue();
        await Assert.That(result.selected).IsTrue();
        await Assert.That(result.defaultsRestored).IsTrue();
        await Assert.That(result.expanded).IsTrue();
        await Assert.That(result.restored).IsTrue();
        await Assert.That(result.sameEditor).IsTrue();
        await Assert.That(result.revisionPreserved).IsTrue();
        await Assert.That(result.preparationPreserved).IsTrue();
        await Assert.That(result.statusPreserved).IsTrue();
        await Assert.That(result.titles).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task InactiveInvalidControlStaysHiddenEvenWhenOptionalEditorsExpand()
    {
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            Input<ComboBox>(window, "Mode").SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            Input<TextBox>(window, "Port").Text = "invalid-number";
            Dispatcher.UIThread.RunJobs();
            bool activeInvalid = shell.Workspace.Form!.HasInputErrors;
            Input<ComboBox>(window, "Mode").SelectedIndex = 1;
            window.GetNamedControl<CheckBox>("OptionalEditors").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            var port = shell.Workspace.Fields.Single(field => field.Id == "port");
            return (activeInvalid, hidden: !RenderedField(window, "Port"),
                visible: port.IsVisible, error: port.HasError, ready: shell.Workspace.Validate());
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.activeInvalid).IsTrue();
        await Assert.That(result.hidden).IsTrue();
        await Assert.That(result.visible).IsFalse();
        await Assert.That(result.error).IsFalse();
        await Assert.That(result.ready).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task InvalidStructuredNumericInputCannotBeSilentlyOmitted()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            var editor = Input<TextBox>(window, "Owner age");
            editor.Focus();
            editor.Text = "not-an-integer";
            Dispatcher.UIThread.RunJobs();
            EnterReview(window);
            Click(window.GetNamedControl<Button>("PrepareSelection"));
            await CompletePreparationAsync(shell).ConfigureAwait(continueOnCapturedContext: true);
            Dispatcher.UIThread.RunJobs();
            var rejected = (shell.Publisher.CanSave, shell.Status, shell.Workspace.Form!.HasInputErrors);
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage");
            var returnedEditor = Input<TextBox>(window, "Owner age");
            return (rejected.CanSave, rejected.Status, rejected.HasInputErrors, draft: returnedEditor.Text);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.CanSave).IsFalse();
        await Assert.That(result.HasInputErrors).IsTrue();
        await Assert.That(result.Status).Contains("owner:input-invalid");
        await Assert.That(result.draft).IsEqualTo("not-an-integer");
    }
}
