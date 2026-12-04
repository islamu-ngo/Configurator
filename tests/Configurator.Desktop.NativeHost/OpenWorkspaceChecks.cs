namespace Configurator.Desktop.NativeHost;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.Views;

internal static partial class Program
{
    private static async Task CheckOpenWorkspaceCardAsync(MainWindow window, DesktopShellViewModel shell)
    {
        _currentStep = "open-active-workspace-card";
        var admitted = shell.Workspace.Form ?? throw new QualificationException("open-card-workspace-missing");
        shell.Navigation.OpenCommand.Execute(null);
        await FrameAsync(window);

        var open = window.GetVisualDescendants().OfType<DefinitionLoaderView>().Single(view => view.IsEffectivelyVisible);
        var scroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
        scroll.Offset = default;
        await FrameAsync(window);
        var viewport = scroll.GetVisualDescendants().OfType<ScrollContentPresenter>()
            .Single(presenter => ReferenceEquals(presenter.TemplatedParent, scroll));
        var card = open.GetVisualDescendants().OfType<Border>()
            .Single(border => border.IsEffectivelyVisible && border.Classes.Contains("workspace-card"));
        var copy = card.GetVisualDescendants().OfType<Button>()
            .Single(button => ReferenceEquals(button.Command, shell.CopyWorkspaceDigestCommand));
        var resume = card.GetVisualDescendants().OfType<Button>()
            .Single(button => ReferenceEquals(button.Command, shell.Navigation.ConfigureCommand));
        var digest = card.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == shell.Workspace.Profiles!.Target.Digest.Value[..12]);
        Require(Fits(card) && Fits(copy) && Fits(resume) && Fits(digest), "open-card-content-clipped");
        Require(copy.IsEffectivelyEnabled && !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(copy)),
            "open-card-digest-action-unavailable");
        if (_framebufferDirectory is { } evidenceDirectory)
            await CaptureX11WindowAsync(window, Path.Combine(evidenceDirectory, "open-active-workspace.png"));
        Require(resume.Focus(NavigationMethod.Tab) && resume.IsFocused, "open-card-continue-focus");
        Click(resume);
        await FlushAsync();
        Require(shell.Navigation.IsConfigure && ReferenceEquals(shell.Workspace.Form, admitted),
            "open-card-continue-replaced-workspace");

        bool Fits(Control control) =>
            control.IsEffectivelyVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0
            && control.TranslatePoint(default, viewport) is { } origin
            && new Rect(viewport.Bounds.Size).Inflate(1).Contains(new Rect(origin, control.Bounds.Size));
    }
}
