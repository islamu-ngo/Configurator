namespace Configurator.Terminal;

using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

internal enum TerminalFieldBoundary { First, Last }
internal enum TerminalCorrectionTarget { Error, Required }

/// <summary>Routes global shortcuts before editor input and restricts printable navigation
/// to the workbench. A declined command leaves the key available to Terminal.Gui.</summary>
internal sealed class TerminalWorkbenchCommands(params TextField[] editors)
{
    internal required Func<bool> Undo { get; init; }
    internal required Action Help { get; init; }
    internal required Action Sections { get; init; }
    internal required Action Find { get; init; }
    internal required Action NextError { get; init; }
    internal required Action NextRequired { get; init; }
    internal required Action NextUnvisited { get; init; }
    internal required Action Close { get; init; }
    internal required Action Document { get; init; }
    internal required Action Profiles { get; init; }
    internal required Func<bool> ToggleReviewed { get; init; }
    internal required Action<int> Move { get; init; }
    internal required Action<TerminalFieldBoundary> MoveToBoundary { get; init; }

    internal bool TryExecute(Key key, TerminalWorkbenchStage stage, View? focused)
    {
        if (key == Key.Z.WithCtrl) return Undo();
        if (TryGlobalShortcut(key)) return true;
        if (focused is TextField field && (!field.ReadOnly || editors.Contains(field))) return false;
        if (key == new Key('?')) { Help(); return true; }
        if (key == new Key('/')) { Find(); return true; }
        return stage == TerminalWorkbenchStage.Configure && TryConfigurationShortcut(key);
    }

    private bool TryGlobalShortcut(Key key)
    {
        if (key == Key.F1) { Help(); return true; }
        if (key == Key.F2) { Sections(); return true; }
        if (key == Key.F3) { Find(); return true; }
        if (key == Key.F7) { NextError(); return true; }
        if (key == Key.F8) { NextRequired(); return true; }
        if (key == Key.F9) { NextUnvisited(); return true; }
        if (key == Key.F10) { Close(); return true; }
        if (key == Key.E.WithCtrl) { Document(); return true; }
        if (key == Key.P.WithCtrl) { Profiles(); return true; }
        return false;
    }

    private bool TryConfigurationShortcut(Key key)
    {
        if (key == new Key('m')) return ToggleReviewed();
        if (key == new Key('j')) { Move(1); return true; }
        if (key == new Key('k')) { Move(-1); return true; }
        if (key == new Key('g')) { MoveToBoundary(TerminalFieldBoundary.First); return true; }
        if (key == new Key('G') || key == Key.G.WithShift) { MoveToBoundary(TerminalFieldBoundary.Last); return true; }
        return false;
    }
}
