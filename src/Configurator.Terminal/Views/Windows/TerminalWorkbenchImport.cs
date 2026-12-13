namespace Configurator.Terminal.Views.Windows;

using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;

/// <summary>Coordinates compare, adopt and field imports and renders only the current result.</summary>
internal sealed class TerminalWorkbenchImport(TerminalWindow host, TerminalImportOperation imports,
    TerminalArtifactOperation operation)
{
    internal TerminalComparisonPresenter Comparison { get; } = new(operation.Form);

    internal void ImportSelected() => StartImport(TerminalImportMode.Compare);

    internal void FillFields()
    {
        if (!host.Publication.Available) return;
        if (host.Editing.Pending) { host.Status("DraftInvalid"); return; }
        if (operation.Form.ImportComparison is null)
        {
            StartImport(TerminalImportMode.Import);
            return;
        }
        host.Status("ImportAdopting");
        if (!imports.StartAdoption(operation.ArtifactId)) return;
        host.RefreshCommands();
    }

    internal static async ValueTask YieldToApplicationAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Suspend the current slice without waiting for the terminal's timer cadence.
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.NativeImportComparisonProbe.Checkpoint?.Invoke();
#endif
        await Task.Yield();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.NativeImportComparisonProbe.Checkpoint?.Invoke();
#endif
        cancellationToken.ThrowIfCancellationRequested();
    }

    private void StartImport(TerminalImportMode mode)
    {
        if (!host.Publication.Available) return;
        if (mode != TerminalImportMode.Compare && host.Editing.Pending) { host.Status("DraftInvalid"); return; }
        string path = host.Controls.Review.ImportPath.Text;
        host.Editing.UpdateInputs(() =>
        {
            host.ImportPathInput.Text = string.Empty;
            host.ImportPathInput.ClearHistoryChanges();
        });
        Comparison.Reset();
        if (!imports.Start(path: path, artifactId: operation.ArtifactId, mode)) return;
        // A fast read can settle inline on the owner before Start returns.
        if (imports.IsBusy) host.Status("ImportReading");
        host.RefreshCommands();
    }

    internal void ImportComparisonChanged(object? sender, EventArgs args) =>
        host.Lifetime.DispatchToOwner(static window =>
        {
            if (window.Operation.Form.ImportComparison is not null) window.Import.ShowComparison();
            window.RefreshCommands();
        });

    internal void NextComparisonFinding()
    {
        Comparison.Next();
        ShowComparison();
    }

    internal void ShowComparison()
    {
        if (Comparison.Render() is not { } display) return;
        host.Controls.Editor.Help.Text = display.Help;
        host.StatusCode = display.Code;
        host.Controls.Footer.Status.Text = display.Status;
        host.Controls.Footer.Status.ClearHistoryChanges();
        host.Controls.Review.Comparison.Text = host.Controls.Editor.Help.Text;
        host.Controls.Editor.Help.SetNeedsDraw();
        host.Controls.Review.Comparison.SetNeedsDraw();
        host.Controls.Footer.Status.SetNeedsDraw();
    }

    internal void CancelImport()
    {
        bool pending = imports.IsBusy;
        imports.RequestCancellationAsync();
        if (pending) host.Status("ImportCancelled");
    }

    internal void ImportSettled(object? sender, TerminalImportResult result)
    {
        if (host.Lifetime.IsDisposed || host.Lifetime.IsClosing) return;
        if (result.IsCurrent)
        {
            if (result.Succeeded)
            {
                if (result.IsComparison) ShowComparison();
                else
                {
                    host.ShowField();
                    host.FocusInput();
                    host.Status("ImportReady");
                }
            }
            else
            {
                host.Status("ImportFailed");
                host.StatusCode = result.Code;
            }
        }
        host.Controls.Footer.Status.ClearHistoryChanges();
        host.RefreshCommands();
    }

    internal void CycleArtifact()
    {
        if (!host.CommitField()) return;
        CancelImport();
        var artifacts = operation.EligibleArtifacts;
        if (artifacts.Count == 0) return;
        int index = artifacts.ToList().FindIndex(item => item.Id == operation.ArtifactId);
        operation.ArtifactId = artifacts[(index + 1) % artifacts.Count].Id;
        host.Presentation.ShowArtifact();
        host.RefreshCommands();
    }

    internal void ToggleOutput()
    {
        if (!host.CommitField()) return;
        CancelImport();
        operation.ToggleCurrentArtifact();
        host.Presentation.ShowArtifact();
        host.Status("InputChanged");
        host.RefreshCommands();
    }
}
