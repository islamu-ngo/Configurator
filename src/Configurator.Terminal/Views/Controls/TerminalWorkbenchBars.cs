namespace Configurator.Terminal.Views.Controls;

using System.Text;
using Configurator.Presentation;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Views.Layout;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Groups the shared navigation controls. The window owns every attached view.</summary>
internal sealed class TerminalWorkbenchHeader
{
    internal required Button Configure { get; init; }
    internal required Button Review { get; init; }
    internal required Button Files { get; init; }
    internal required Button Profiles { get; init; }
    internal required Button Close { get; init; }
    internal required Button Sections { get; init; }
    internal required Button Naming { get; init; }
    internal required Button Find { get; init; }
    internal required Button Document { get; init; }
    internal required Button Undo { get; init; }
    internal required Button OutputTasks { get; init; }
    internal required TerminalSectionNavigator Navigator { get; init; }
    internal Label LocalDisclosure { get; } = new() { Width = Dim.Fill(), HotKeySpecifier = (Rune)0xffff };

    internal void Attach(View owner) =>
        owner.Add(Configure, Review, Files, Profiles, Close, Sections, Naming, Find, Document, Undo, OutputTasks, Navigator);

    internal void Arrange(TerminalWorkbenchLayout layout, TerminalArtifactOperation operation)
    {
        Configure.Visible = Review.Visible = Files.Visible = Close.Visible = true;
        Profiles.Visible = operation.LocalWorkspace is null;
        layout.Buttons(Configure, Review, Files, Profiles, Close);
        LocalDisclosure.Visible = operation.LocalWorkspace is not null;
        layout.Disclosure(LocalDisclosure);
        Naming.Visible = Find.Visible = Undo.Visible = true;
        Document.Visible = operation.Form.SessionPrivacy != DefinitionSessionPrivacy.BrowserNoSecrets;
        OutputTasks.Visible = operation.Form.Definition.Presentation?.OutputSelector is { Options.Count: > 1 };
        layout.Buttons(Sections, Naming, Find, Document, Undo, OutputTasks);
    }
}

internal sealed class TerminalWorkbenchFooter
{
    private readonly (Shortcut Shortcut, string Key)[] _shortcuts;
    internal TextField Status { get; }
    internal StatusBar Bar { get; }
    internal Label SmallNotice { get; }

    internal TerminalWorkbenchFooter(Func<string, string> text, params (Key Key, string Title, Action Action)[] shortcuts)
    {
        _shortcuts = shortcuts.Select(item => (new Shortcut
        {
            Key = item.Key,
            Title = text(item.Title),
            Action = item.Action,
            BindKeyToApplication = true
        }, item.Title)).ToArray();
        Status = new TextField
        {
            X = 0,
            Y = 20,
            Width = Dim.Fill(),
            Height = 1,
            ReadOnly = true,
            Text = text("Ready")
        };
        Bar = new StatusBar(_shortcuts.Select(item => item.Shortcut).ToArray())
        {
            X = 0,
            Y = 21,
            Width = Dim.Fill(),
            Height = 1
        };
        SmallNotice = new Label
        {
            X = 1,
            Y = 1,
            Width = Dim.Fill(2),
            Height = 3,
            Text = text("TerminalTooSmall"),
            Visible = false
        };
    }

    internal void RefreshLocale(Func<string, string> text)
    {
        foreach ((Shortcut shortcut, string key) in _shortcuts) shortcut.Title = text(key);
        SmallNotice.Text = text("TerminalTooSmall");
    }
}
