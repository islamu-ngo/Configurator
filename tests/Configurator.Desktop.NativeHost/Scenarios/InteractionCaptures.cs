namespace Configurator.Desktop.NativeHost;

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Configurator.Core.Definitions;
using Configurator.Desktop.Composition;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task CaptureCompactContextPointerAsync(MainWindow window)
    {
        _currentStep = "framebuffer-context-pointer";
        var appearance = window.GetNamedControl<ComboBox>("Appearance");
        var selectors = new[]
        {
            appearance, window.GetNamedControl<ComboBox>("DefinitionLocale"),
            window.GetNamedControl<ComboBox>("AccentSelector")
        };
        var header = window.GetNamedControl<Border>("ContextHeader");
        if (window.TryGetPlatformHandle() is not { Handle: not 0 } platform)
            throw new QualificationException("framebuffer-context-window");
        string xid = platform.Handle.ToInt64().ToString(CultureInfo.InvariantCulture);
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        string directory = _framebufferDirectory ?? throw new InvalidOperationException();
        await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: "compact-dark-200-context-pointer.png")).ConfigureAwait(continueOnCapturedContext: true);
        foreach (var selector in selectors)
        {
            var origin = selector.TranslatePoint(default, header);
            Require(selector.IsEffectivelyVisible && origin is { } position &&
                new Rect(header.Bounds.Size).Inflate(1).Contains(new Rect(position, selector.Bounds.Size)),
                $"framebuffer-context-selector-outside-{selector.Name}");
            await ClickAsync(selector).ConfigureAwait(continueOnCapturedContext: true);
            Require(selector.IsDropDownOpen, $"framebuffer-context-selector-not-operable-{selector.Name}");
            await SendAsync("key", "Escape").ConfigureAwait(continueOnCapturedContext: true);
            Require(!selector.IsDropDownOpen, "framebuffer-context-selector-dismiss");
        }

        Task ClickAsync(Control control)
        {
            PixelPoint point = control.PointToScreen(new Point(x: control.Bounds.Width / 2, y: control.Bounds.Height / 2));
            return SendAsync("windowfocus", "--sync", xid, "mousemove",
                point.X.ToString(CultureInfo.InvariantCulture), point.Y.ToString(CultureInfo.InvariantCulture),
                "click", "1");
        }

        async Task SendAsync(params string[] arguments)
        {
            var input = new ProcessStartInfo("xdotool") { UseShellExecute = false };
            foreach (string argument in arguments)
                input.ArgumentList.Add(argument);
            using var process = Process.Start(input) ?? throw new QualificationException("framebuffer-context-input-unavailable");
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            Require(process.ExitCode == 0, "framebuffer-context-input-failed");
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private static async Task CaptureFooterKeyboardAsync(MainWindow window, DesktopShellViewModel shell)
    {
        _currentStep = "framebuffer-footer-keyboard";
        shell.Workspace.Validate();
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        var footer = window.GetNamedControl<WorkspaceActionBar>("PersistentWorkspaceActions");
        var details = footer.GetNamedControl<ScrollViewer>("StatusDetails");
        var correction = footer.GetNamedControl<Button>("NextCorrection");
        var lastAction = correction.IsEffectivelyEnabled ? correction : footer.GetNamedControl<Button>("ReviewWorkspace");
        Require(details.ScrollBarMaximum.Y > 0 && lastAction.Focus(NavigationMethod.Tab),
            "framebuffer-footer-keyboard-fixture");
        double before = details.Offset.Y;
        if (window.TryGetPlatformHandle() is not { Handle: not 0 } platform)
            throw new QualificationException("framebuffer-footer-window");
        string xid = platform.Handle.ToInt64().ToString(CultureInfo.InvariantCulture);
        var input = new ProcessStartInfo("xdotool") { UseShellExecute = false };
        foreach (string argument in new[] { "windowfocus", "--sync", xid, "key", "Tab", "Page_Down" })
            input.ArgumentList.Add(argument);
        using var process = Process.Start(input) ?? throw new QualificationException("framebuffer-footer-input-unavailable");
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        Require(process.ExitCode == 0, "framebuffer-footer-input-failed");
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        Require(details.IsFocused && details.Offset.Y > before, "framebuffer-footer-keyboard-scroll");
        string directory = _framebufferDirectory ?? throw new InvalidOperationException();
        await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: "compact-dark-200-footer-keyboard.png")).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: "compact-dark-200-footer-keyboard.json"),
            contents: JsonSerializer.Serialize(new { bounds = FramebufferBounds(window, details), before, after = details.Offset.Y })).ConfigureAwait(continueOnCapturedContext: true);
    }

    private static async Task CaptureFocusedEditorAsync(
        MainWindow window, TextBox editor, Size viewport, int appearanceIndex, double textScale, string name)
    {
        _currentStep = "framebuffer-" + name;
        var appearance = ((App)Application.Current!).Appearance;
        appearance.AppearanceIndex = appearanceIndex;
        window.Resources["WorkspaceTextSize"] = 14d * textScale;
        window.Resources["WorkspaceHeadingSize"] = 24d * textScale;
        window.Resources["WorkspaceTitleSize"] = 26d * textScale;
        await ResizeAsync(window, viewport).ConfigureAwait(continueOnCapturedContext: true);
        if (viewport.Width == 600)
            await WaitForCompactStageRailAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        if (viewport.Width == 1440)
            await WaitForInlineSectionRailAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        Require(editor.Focus(NavigationMethod.Tab), "framebuffer-editor-focus");
        editor.BringIntoView();
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);

        var scroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
        Point origin = editor.TranslatePoint(default, scroll)
            ?? throw new QualificationException("framebuffer-editor-detached");
        Require(editor.IsFocused && editor.FontSize == 14d * textScale &&
            new Rect(scroll.Bounds.Size).Contains(new Rect(origin, editor.Bounds.Size)),
            "framebuffer-editor-outside-viewport");

        string directory = _framebufferDirectory ?? throw new InvalidOperationException();
        await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: name + ".png")).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: name + ".json"), contents: JsonSerializer.Serialize(new
        {
            viewport = new { width = viewport.Width, height = viewport.Height },
            appearance = window.ActualThemeVariant.Key,
            appearancePreference = appearanceIndex,
            uiCulture = CultureInfo.CurrentUICulture.Name,
            renderScale = window.RenderScaling,
            textScale,
            editorBounds = new { x = origin.X, y = origin.Y, width = editor.Bounds.Width, height = editor.Bounds.Height },
            editorWindowBounds = editor.TranslatePoint(default, window) is { } editorOrigin
                ? new Rect(editorOrigin, editor.Bounds.Size) : (Rect?)null,
            editorFramebufferBounds = FramebufferBounds(window, editor),
            editorBorders = editor.GetVisualDescendants().OfType<Border>()
                .Where(border => border.IsEffectivelyVisible)
                .Select(border => new
                {
                    border.Name,
                    border.Bounds.Width,
                    border.Bounds.Height,
                    brush = (border.BorderBrush as ISolidColorBrush)?.Color.ToString(),
                    background = (border.Background as ISolidColorBrush)?.Color.ToString()
                }).ToArray(),
            payloadAssemblies = PayloadIdentities()
        })).ConfigureAwait(continueOnCapturedContext: true);
        if (viewport.Width is 600 or 900)
        {
            var tools = window.GetNamedControl<Button>("ConfigureTools");
            Control outline = editor.GetVisualAncestors().OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("field-textbox-outline")) ?? (Control)editor;
            Vector editorOffset = scroll.Offset;
            Require(tools.Focus(NavigationMethod.Tab), "framebuffer-resting-focus-transfer");
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            scroll.Offset = editorOffset;
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            var presenter = scroll.GetVisualDescendants().OfType<ScrollContentPresenter>()
                .Single(item => ReferenceEquals(objA: item.TemplatedParent, objB: scroll));
            Point edge = outline.TranslatePoint(new Point(x: 0, y: outline.Bounds.Height / 2), presenter)
                ?? throw new QualificationException("framebuffer-resting-editor-detached");
            Require(tools.IsFocused && !editor.IsFocused && outline.IsEffectivelyVisible &&
                edge.X >= 0 && edge.X <= presenter.Bounds.Width &&
                edge.Y >= 10 && edge.Y <= presenter.Bounds.Height - 10,
                "framebuffer-resting-sample-outside-viewport");
            await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: name + "-rest.png")).ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: name + "-rest.json"), contents: JsonSerializer.Serialize(new
            {
                editorFramebufferBounds = FramebufferBounds(window, outline),
                sampleEdge = editor.FlowDirection == FlowDirection.RightToLeft ? "right" : "left",
                appearance = window.ActualThemeVariant.Key,
                uiCulture = CultureInfo.CurrentUICulture.Name,
                renderScale = window.RenderScaling,
                textScale
            })).ConfigureAwait(continueOnCapturedContext: true);
        }
        var correction = window.GetNamedControl<Button>("NextCorrection");
        Control footerViewport = correction.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() is { } scroller
            ? scroller : window;
        Point top = correction.TranslatePoint(default, footerViewport)
            ?? throw new QualificationException("framebuffer-correction-detached");
        double available = footerViewport is ScrollViewer scrollFooter ? scrollFooter.Viewport.Height : window.Bounds.Height;
        Require(correction.IsEffectivelyVisible && correction.Bounds.Height > 0 &&
            top.Y >= -1 && top.Y + correction.Bounds.Height <= available + 1,
            "framebuffer-correction-clipped");

        if (viewport.Width is 900 or 1440)
        {
            var navigation = ((DesktopShellViewModel)window.DataContext!).Navigation;
            var split = window.GetNamedControl<SplitView>("WorkspaceSplitView");
            var rail = window.GetNamedControl<ListBox>("SectionRail");
            if (viewport.Width == 900)
            {
                Require(!navigation.Layout.IsWideRailOpen && split.DisplayMode == SplitViewDisplayMode.Overlay &&
                    window.GetNamedControl<Button>("RailToggleButton").IsEffectivelyVisible,
                    "framebuffer-medium-rail-overlay-unavailable");
                navigation.Layout.ToggleNarrowRailCommand.Execute(null);
                try
                {
                    await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                    Require(split.IsPaneOpen && rail.IsEffectivelyVisible &&
                        rail.Bounds.Width >= DesktopWorkspaceLayout.StartDockMinWidth - 1,
                        "framebuffer-medium-rail-overlay-clipped");
                }
                finally
                {
                    if (navigation.Layout.IsNarrowRailOpen) navigation.Layout.ToggleNarrowRailCommand.Execute(null);
                    await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                }
            }
            else
            {
                Require(InlineSectionRailFits(rail: rail, editor: scroll, split), "framebuffer-section-rail-clipped");
                var badges = rail.GetVisualDescendants().OfType<TextBlock>().Where(text =>
                    text.Name == "SectionHealthBadge" && text.IsEffectivelyVisible).ToArray();
                Require(badges.Length > 0 && badges.All(badge =>
                    badge.Bounds.Width > 0 && badge.Bounds.Height > 0 &&
                    !string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(badge)?.GetName())),
                    "framebuffer-section-health-badge");
            }
        }

        if (viewport.Width == 1440)
        {
            var owner = Editor(window, "Owner");
            var child = Editor(window, "Owner name");
            var headerText = owner.GetVisualDescendants().OfType<TextBlock>().Where(text =>
                ReferenceEquals(objA: text.DataContext, objB: owner.DataContext) && text.IsEffectivelyVisible &&
                !string.IsNullOrWhiteSpace(text.Text)).ToArray();
            Require(headerText.Length > 0 && child.IsEffectivelyVisible, "nested-protected-layout-missing");
            Point childStart = child.TranslatePoint(default, owner)
                ?? throw new QualificationException("nested-protected-editor-detached");
            foreach (var text in headerText)
            {
                Point bottom = text.TranslatePoint(new Point(x: 0, y: text.Bounds.Height), owner)
                    ?? throw new QualificationException("nested-protected-header-detached");
                Require(bottom.Y <= childStart.Y + 1, "nested-protected-header-overlaps-editor");
            }
        }
    }

    private static async Task CaptureOptionalCheckboxAsync(MainWindow window)
    {
        _currentStep = "framebuffer-optional-checkbox";
        string directory = _framebufferDirectory ?? throw new InvalidOperationException();
        var toggle = window.GetNamedControl<CheckBox>("OptionalEditors");
        var tools = window.GetNamedControl<Button>("ConfigureTools");
        bool? previous = toggle.IsChecked;
        try
        {
            toggle.IsChecked = false;
            Require(tools.Focus(NavigationMethod.Tab), "framebuffer-checkbox-rest-focus");
            toggle.BringIntoView();
            await CaptureStateAsync("medium-light-orange-checkbox-rest", focused: false).ConfigureAwait(continueOnCapturedContext: true);

            Require(toggle.Focus(NavigationMethod.Tab), "framebuffer-checkbox-keyboard-focus");
            toggle.BringIntoView();
            await CaptureStateAsync("medium-light-orange-checkbox-focus", focused: true).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            toggle.IsChecked = previous;
        }

        async Task CaptureStateAsync(string state, bool focused)
        {
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            var indicator = toggle.GetVisualDescendants().OfType<Border>().Single(item => item.Name == "CheckIndicator");
            PixelRect indicatorBounds = FramebufferBounds(window, indicator);
            PixelRect controlBounds = FramebufferBounds(window, toggle);
            var scroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
            var presenter = scroll.GetVisualDescendants().OfType<ScrollContentPresenter>()
                .Single(item => ReferenceEquals(objA: item.TemplatedParent, objB: scroll));
            PixelRect viewport = FramebufferBounds(window, presenter);
            Require(toggle.IsEffectivelyVisible && toggle.IsChecked == false && toggle.IsFocused == focused &&
                indicatorBounds.Width > 0 && indicatorBounds.Height > 0 &&
                indicatorBounds.X >= viewport.X && indicatorBounds.Right <= viewport.Right &&
                indicatorBounds.Y >= viewport.Y && indicatorBounds.Bottom <= viewport.Bottom,
                "framebuffer-checkbox-indicator-outside-viewport");
            await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: state + ".png")).ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: state + ".json"), contents: JsonSerializer.Serialize(new
            {
                indicatorBounds,
                controlBounds,
                viewport,
                focused,
                appearance = window.ActualThemeVariant.Key,
                accentIndex = ((App)Application.Current!).Appearance.AccentIndex,
                uiCulture = CultureInfo.CurrentUICulture.Name,
                renderScale = window.RenderScaling,
                textScale = toggle.FontSize / 14d,
                payloadAssemblies = PayloadIdentities()
            })).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private static async Task CaptureDocumentDrawerAsync(MainWindow window, DesktopShellViewModel shell)
    {
        _currentStep = "compact-document-drawer";
        string directory = _framebufferDirectory ?? throw new InvalidOperationException();
        ((App)Application.Current!).Appearance.AppearanceIndex = 2;
        window.Resources["WorkspaceTextSize"] = 28d;
        window.Resources["WorkspaceHeadingSize"] = 48d;
        window.Resources["WorkspaceTitleSize"] = 52d;
        await ResizeAsync(window, new Size(width: 600, height: 540)).ConfigureAwait(continueOnCapturedContext: true);
        await WaitForCompactStageRailAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        shell.SelectDocumentTab();
        try
        {
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            var document = window.GetVisualDescendants().OfType<DocumentEditorView>().Single();
            var source = document.GetNamedControl<TextBox>("DocumentSourceTextBox");
            var diff = document.GetNamedControl<Border>("DocumentDiffPane");
            var session = shell.DocumentEditor;
            var form = shell.Workspace.Form ?? throw new QualificationException("framebuffer-document-form-missing");
            long revision = form.InputRevision;
            var draft = JsonNode.Parse(session.DocumentText)!.AsObject();
            JsonObject values = draft["values"]?.AsObject() ?? (JsonObject)(draft["values"] = new JsonObject());
            values["name"] = "Synthetic drawer draft";
            session.DocumentText = draft.ToJsonString();
            string exactDraft = session.DocumentText;
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: "compact-document-dark-200.png")).ConfigureAwait(continueOnCapturedContext: true);
            PixelRect sourceBounds = FramebufferBounds(window, source);
            Require(source.IsEffectivelyVisible && !diff.IsEffectivelyVisible &&
                sourceBounds.Width >= document.Bounds.Width * window.RenderScaling * 0.95 &&
                source.Bounds.Height >= 72, "framebuffer-document-source-space");
            var representation = document.GetNamedControl<ComboBox>("DocumentRepresentationPicker");
            var applyMode = document.GetNamedControl<ComboBox>("DocumentApplyModePicker");
            static bool HasSelectedLabel(ComboBox picker) => picker.SelectedItem switch
            {
                ComboBoxItem { Content: string label } => !string.IsNullOrWhiteSpace(label),
                string label => !string.IsNullOrWhiteSpace(label),
                _ => false
            };
            Require(HasSelectedLabel(representation) && HasSelectedLabel(applyMode),
                "framebuffer-document-picker-selection-missing");
            Require(await session.PreviewChangesAsync().ConfigureAwait(continueOnCapturedContext: true) &&
                session.HasPreview && revision == form.InputRevision &&
                session.PendingChanges.Any(change => change.Path == DefinitionPath.Parse("/name")),
                "framebuffer-document-preview-committed");
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: "compact-diff-dark-200.png")).ConfigureAwait(continueOnCapturedContext: true);
            PixelRect diffBounds = FramebufferBounds(window, diff);
            Require(diff.IsEffectivelyVisible && !source.IsEffectivelyVisible &&
                diffBounds.Width >= document.Bounds.Width * window.RenderScaling * 0.95 &&
                diff.Bounds.Height >= 72, "framebuffer-document-diff-space");
            await ResizeAsync(window, new Size(width: 1440, height: 900)).ConfigureAwait(continueOnCapturedContext: true);
            await WaitForInlineSectionRailAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            Require(shell.Navigation.Layout.IsInlineEndDockVisible && diff.IsEffectivelyVisible && diff.Bounds.Height >= 72 &&
                session.HasPreview && session.DocumentText == exactDraft && revision == form.InputRevision,
                "framebuffer-inline-diff-state-lost");
            await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: "wide-inline-diff-dark-200.png")).ConfigureAwait(continueOnCapturedContext: true);
            PixelRect inlineDiffBounds = FramebufferBounds(window, diff);
            shell.SelectDocumentTab();
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            Require(source.IsEffectivelyVisible && !diff.IsEffectivelyVisible && source.Bounds.Height >= 72 &&
                source.Bounds.Width >= document.Bounds.Width * 0.95,
                "framebuffer-inline-document-source-space");
            var diffTab = window.GetNamedControl<Button>("DiffDockTab");
            var documentSelection = window.GetNamedControl<Border>("DocumentDockSelection");
            var diffSelection = window.GetNamedControl<Border>("DiffDockSelection");
            Require(documentSelection.IsEffectivelyVisible && documentSelection.Bounds is { Width: > 0, Height: > 0 } &&
                !diffSelection.IsEffectivelyVisible,
                "framebuffer-inline-document-selection");
            // Keep keyboard focus separate from the active-tab indicator in the specimen.
            Require(source.Focus(NavigationMethod.Tab), "framebuffer-inline-document-focus");
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            Require(source.IsFocused && !diffTab.IsFocused, "framebuffer-inline-document-focus-lost");
            await CaptureX11WindowAsync(window, Path.Combine(path1: directory, path2: "wide-inline-document-dark-200.png")).ConfigureAwait(continueOnCapturedContext: true);
            PixelRect inlineSourceBounds = FramebufferBounds(window, source);
            await ResizeAsync(window, new Size(width: 600, height: 540)).ConfigureAwait(continueOnCapturedContext: true);
            await WaitForCompactStageRailAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            Require(shell.Navigation.Layout.IsOverlayEndDockVisible && session.DocumentText == exactDraft,
                "framebuffer-overlay-document-state-lost");
            shell.CloseEndDock();
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            shell.SelectDocumentTab();
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            Require(session.DocumentText == exactDraft && revision == form.InputRevision,
                "framebuffer-document-draft-lost-or-applied");
            await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: "compact-diagnostics-dark-200.json"), contents: JsonSerializer.Serialize(new
            {
                sourceBounds,
                diffBounds,
                inlineSourceBounds,
                inlineDiffBounds,
                uiCulture = CultureInfo.CurrentUICulture.Name,
                renderScale = window.RenderScaling,
                textScale = 2,
                payloadAssemblies = PayloadIdentities()
            })).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            shell.DocumentEditor.ReloadFromWorkspace();
            shell.CloseEndDock();
        }
    }
}
