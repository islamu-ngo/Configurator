namespace Configurator.Terminal.Views.Layout;

using System.Drawing;
using Configurator.Presentation;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Windows;
using global::Terminal.Gui.Drawing;
using global::Terminal.Gui.ViewBase;
using static Configurator.Terminal.Views.Windows.TerminalWindow;

/// <summary>Applies viewport thresholds, preserves keyboard focus and arranges the active stage.</summary>
internal sealed class TerminalWorkbenchViewport(TerminalWindow window, TerminalWorkbenchControls controls,
    TerminalArtifactOperation operation, TerminalEditorNavigation navigation)
{
    internal bool TooSmall { get; private set; }
    internal bool SidebarVisible { get; private set; }
    internal Size LastViewportSize { get; private set; } = new(width: 100, height: 30);
    private bool _layingOut;

    internal void UpdateSize(Size size)
    {
        LastViewportSize = size;
        TooSmall = size.Width < MinimumTerminalWidth || size.Height < MinimumTerminalHeight;
        SidebarVisible = !TooSmall && size.Width >= SidebarBreakpointWidth;
        controls.Footer.SmallNotice.Visible = TooSmall;
    }

    internal void SetEditorVisibility()
    {
        bool guided = !TooSmall && window.ActiveStage == TerminalWorkbenchStage.Configure;
        bool review = !TooSmall && window.ActiveStage == TerminalWorkbenchStage.ReviewAndImport;
        bool files = !TooSmall && window.ActiveStage == TerminalWorkbenchStage.FilesAndSave;

        controls.Header.Navigator.Visible = !TooSmall && SidebarVisible;
        controls.Header.Sections.Visible = !TooSmall && !SidebarVisible;

        controls.Editor.SetVisible(guided, navigation, operation.Form);
        controls.Review.SetVisible(review);
        controls.Files.SetVisible(files, operation.Form.OutputWorkflow.ProposedNextActions.Count);
        LayoutCurrentStage();
    }

    internal void LayoutCurrentStage()
    {
        if (_layingOut) return;
        _layingOut = true;
        try
        {
            LayoutCurrentStageCore();
        }
        finally
        {
            _layingOut = false;
        }
    }

    private void LayoutCurrentStageCore()
    {
        if (TooSmall)
        {
            foreach (View view in window.SubViews)
                view.Visible = ReferenceEquals(objA: view, objB: controls.Footer.SmallNotice);
            return;
        }

        var layout = new TerminalWorkbenchLayout(viewport: window.Viewport.Size, fallback: LastViewportSize);
        controls.Header.Arrange(layout, operation);
        layout.Footer(controls.Footer.Status, controls.Footer.Bar);
        if (SidebarVisible) layout.Dock(controls.Header.Navigator);

        if (window.ActiveStage == TerminalWorkbenchStage.Configure)
        {
            ArrangeConfigurationChoices(layout);
            controls.Editor.Arrange(layout);
        }
        else if (window.ActiveStage == TerminalWorkbenchStage.ReviewAndImport)
        {
            WorkspaceProgressSummary summary = operation.Form.Projection.ProgressSummary;
            controls.Review.Summary.Text = TerminalDisplayText.SingleLine(string.Format(TerminalStrings.Culture(operation.Form.Locale),
                window.LocalizedText("ReviewProgressFormat"), summary.ReadyRequired, summary.TotalRequired,
                summary.MissingRequired, summary.InvalidCount, summary.DeferredSecretCount));
            controls.Review.Arrange(layout);
        }
        else
        {
            controls.Files.Arrange(layout);
        }

        if (window.GetContentSize().Height != layout.ContentHeight) window.SetContentHeight(layout.ContentHeight);
    }

    private void ArrangeConfigurationChoices(TerminalWorkbenchLayout layout)
    {
        if (controls.ConfigurationChoices.Length == 0 || operation.Form.ConfigurationContext is null) return;
        foreach (View choice in controls.ConfigurationChoices)
            if (choice.Visible) layout.Row(choice);
    }

    internal void ViewportUpdated(object? sender, DrawEventArgs args)
    {
        if (_layingOut) return;
        if (args.NewViewport.Size == Size.Empty && LastViewportSize.Width >= MinimumTerminalWidth && window.Frame.Width >= MinimumTerminalWidth)
            return;
        window.ApplyViewportPolicy(args.NewViewport.Size);
    }

    internal void RevealFocusedControl()
    {
        if (TooSmall || window.Focused is not { } focused || focused.Frame.Height == 0) return;
        int top = window.Viewport.Y;
        if (focused.Frame.Top < top) top = focused.Frame.Top;
        else if (focused.Frame.Bottom > window.Viewport.Bottom) top = focused.Frame.Bottom - window.Viewport.Height;
        if (top != window.Viewport.Y) window.ScrollVertical(top - window.Viewport.Y);
    }
}
