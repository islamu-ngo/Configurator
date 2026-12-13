namespace Configurator.Desktop.Tests;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.Views.Windows;

internal sealed partial class DesktopUnifiedWorkspaceAndDocumentTests
{
    [Test]
    [NotInParallel]
    public async Task InspectorDisplaysPublicSchemaMetadataOnlyWithoutAnswersAndPreservesEditorFocus()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(RichCompactDefinitionBytes()).ConfigureAwait(continueOnCapturedContext: true))
                throw new InvalidOperationException("LoadDefinition failed: " + shell.Status);
            shell.Workspace.Fields.Single(f => f.Id == "host").Text = "public-answer-must-not-appear";
            shell.Workspace.Fields.Single(f => f.Id == "apiSecret").Text = "secret-answer-must-not-appear";

            var window = new MainWindow { DataContext = shell, Width = 1360, Height = 820 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var hostEditor = window.GetVisualDescendants().OfType<TextBox>()
                    .First(tb => tb.DataContext is Configurator.Desktop.ViewModels.Fields.FieldViewModel { Id: "host" });
                hostEditor.Focus();
                Dispatcher.UIThread.RunJobs();
                var focusedBefore = window.FocusManager?.GetFocusedElement();

                shell.Inspector.InspectPath(DefinitionPath.Parse("/host"));
                window.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.F2,
                    KeyModifiers = KeyModifiers.None,
                    Source = window
                });
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var focusedAfter = window.FocusManager?.GetFocusedElement();
                var inspectorPane = window.FindNamedControl<Control>("InspectorPane");
                string[] hostInspectorTexts = inspectorPane is null
                    ? []
                    : inspectorPane.GetVisualDescendants().OfType<TextBlock>()
                        .Where(tb => !string.IsNullOrWhiteSpace(tb.Text))
                        .Select(tb => tb.Text!)
                        .ToArray();

                shell.Inspector.InspectPath(DefinitionPath.Parse("/apiSecret"));
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                string[] secretInspectorTexts = inspectorPane is null
                    ? []
                    : inspectorPane.GetVisualDescendants().OfType<TextBlock>()
                        .Where(tb => !string.IsNullOrWhiteSpace(tb.Text))
                        .Select(tb => tb.Text!)
                        .ToArray();

                string combined = string.Join("\n", hostInspectorTexts.Concat(secretInspectorTexts));
                return (
                    isOpen: shell.Navigation.Layout.IsInspectorTabVisible,
                    paneVisible: inspectorPane?.IsEffectivelyVisible == true,
                    paneWidthBounded: inspectorPane is not null && inspectorPane.Bounds.Width is >= 280 and <= 620,
                    focusPreserved: ReferenceEquals(objA: focusedBefore, objB: hostEditor) && ReferenceEquals(objA: focusedAfter, objB: hostEditor),
                    hasHostInstructions: combined.Contains("Public host identifier", StringComparison.Ordinal),
                    hasUnitsOrBounds: combined.Contains("minLength", StringComparison.OrdinalIgnoreCase) ||
                                      combined.Contains('3', StringComparison.Ordinal),
                    hasOutputBinding: combined.Contains("HOST_NAME", StringComparison.Ordinal) ||
                                      combined.Contains("config", StringComparison.Ordinal),
                    leakedPublicAnswer: combined.Contains("public-answer-must-not-appear", StringComparison.Ordinal),
                    leakedSecretAnswer: combined.Contains("secret-answer-must-not-appear", StringComparison.Ordinal));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.isOpen).IsTrue();
        await Assert.That(result.paneVisible).IsTrue();
        await Assert.That(result.paneWidthBounded).IsTrue();
        await Assert.That(result.focusPreserved).IsTrue();
        await Assert.That(result.hasHostInstructions).IsTrue();
        await Assert.That(result.hasUnitsOrBounds).IsTrue();
        await Assert.That(result.hasOutputBinding).IsTrue();
        await Assert.That(result.leakedPublicAnswer).IsFalse();
        await Assert.That(result.leakedSecretAnswer).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task InspectorCopyWritesOnlyTheSelectedFieldsOutputBindingMetadata()
    {
        const string bindingKey = "HOST_NAME";
        const string syntheticAnswer = "synthetic-private-inspector-answer";
        var copied = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var clipboard = new InspectorClipboard();
            using var shell = DesktopTestContext.Root(clipboard: clipboard);
            if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(RichCompactDefinitionBytes()).ConfigureAwait(continueOnCapturedContext: true))
                throw new InvalidOperationException("LoadDefinition failed: " + shell.Status);
            shell.Workspace.Fields.Single(f => f.Id == "apiSecret").Text = syntheticAnswer;

            var window = new MainWindow { DataContext = shell, Width = 1360, Height = 820 };
            try
            {
                window.Show();
                shell.Inspector.InspectPath(DefinitionPath.Parse("/host"));
                shell.ToggleInspectorCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var copy = window.GetNamedControl<Control>("InspectorPane").GetVisualDescendants().OfType<Button>()
                    .Single(button => button.IsEffectivelyVisible && Equals(objA: button.CommandParameter, objB: bindingKey));
                var command = copy.Command ?? throw new InvalidOperationException("The binding row has no copy action.");
                if (!copy.Focus())
                    throw new InvalidOperationException("The binding row copy action could not receive keyboard focus.");
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                if (shell.Inspector.CopyOutputBindingCommand.ExecutionTask is { } copyTask)
                    await copyTask.ConfigureAwait(continueOnCapturedContext: true);

                shell.Inspector.InspectPath(DefinitionPath.Parse("/apiSecret"));
                command.Execute(bindingKey);
                if (shell.Inspector.CopyOutputBindingCommand.ExecutionTask is { } staleCopyTask)
                    await staleCopyTask.ConfigureAwait(continueOnCapturedContext: true);
                command.Execute(syntheticAnswer);
                if (shell.Inspector.CopyOutputBindingCommand.ExecutionTask is { } answerCopyTask)
                    await answerCopyTask.ConfigureAwait(continueOnCapturedContext: true);

                return clipboard.Values.ToArray();
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(copied).IsEquivalentTo([bindingKey]);
    }

    private sealed class InspectorClipboard : ISecretClipboardService
    {
        public List<string> Values { get; } = [];

        public Task<bool> CopyAsync(string value)
        {
            Values.Add(value);
            return Task.FromResult(result: true);
        }
    }

    [Test]
    [NotInParallel]
    public async Task SectionRailDeduplicatesReviewButtonsAndTabbedEndDockSwitchesBetweenInspectorAndDocument()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(RichCompactDefinitionBytes()).ConfigureAwait(continueOnCapturedContext: true);
            var window = new MainWindow { DataContext = shell, Width = 1360, Height = 820 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var rail = window.GetNamedControl<ListBox>("SectionRail");
                int railButtonCount = rail.GetVisualDescendants().OfType<Button>().Count();
                var headerReviewButton = window.FindNamedControl<Button>("SectionReviewButton");

                shell.ToggleInspectorCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var endDock = window.FindNamedControl<Control>("EndDockPane");
                var inspectorTab = window.FindNamedControl<Button>("InspectorDockTab");
                var documentTab = window.FindNamedControl<Button>("DocumentDockTab");
                var inspectorPane = window.FindNamedControl<Control>("InspectorPane");

                double defaultEndWidth = endDock?.Bounds.Width ?? 0d;

                documentTab?.Command?.Execute(documentTab.CommandParameter);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var documentDockPanel = window.FindNamedControl<Control>("DocumentDockPanel");
                bool documentDockedBesideForm = documentDockPanel?.IsEffectivelyVisible == true &&
                    window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "Fields" && c.IsEffectivelyVisible);
                var diffSelection = window.GetNamedControl<Border>("DiffDockSelection");
                var documentSelection = window.GetNamedControl<Border>("DocumentDockSelection");
                shell.SelectDiffTab();
                Dispatcher.UIThread.RunJobs();
                bool diffSelected = diffSelection.IsEffectivelyVisible && !documentSelection.IsEffectivelyVisible;
                shell.SelectDocumentTab();
                Dispatcher.UIThread.RunJobs();
                bool documentSelected = documentSelection.IsEffectivelyVisible && !diffSelection.IsEffectivelyVisible;

                inspectorTab?.Command?.Execute(inspectorTab.CommandParameter);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool inspectorRestored = inspectorPane?.IsEffectivelyVisible == true;

                return (
                    railButtonCount,
                    hasSingleHeaderReview: headerReviewButton is not null,
                    hasEndDock: endDock is not null,
                    hasTabs: inspectorTab is not null && documentTab is not null,
                    defaultEndWidth,
                    documentDockedBesideForm,
                    diffSelected,
                    documentSelected,
                    inspectorRestored);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.railButtonCount).IsEqualTo(0);
        await Assert.That(observed.hasSingleHeaderReview).IsTrue();
        await Assert.That(observed.hasEndDock).IsTrue();
        await Assert.That(observed.hasTabs).IsTrue();
        await Assert.That(observed.defaultEndWidth).IsBetween(minimum: 300d, maximum: 620d);
        await Assert.That(observed.documentDockedBesideForm).IsTrue();
        await Assert.That(observed.diffSelected).IsTrue();
        await Assert.That(observed.documentSelected).IsTrue();
        await Assert.That(observed.inspectorRestored).IsTrue();
    }
}
