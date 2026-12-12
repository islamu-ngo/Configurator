namespace Configurator.Terminal;

using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Coordinates compare, adopt and field imports and renders only the current result.</summary>
internal sealed class TerminalWorkbenchImport(TerminalWindow host, TerminalImportOperation imports,
    TerminalArtifactOperation operation, PresentationWorkspace workspace)
{
    private int _comparisonIndex = -1;

    internal void ImportSelected() => StartImport(TerminalImportMode.Compare);

    internal void FillFields()
    {
        if (imports.IsBusy || workspace.IsBusy || operation.IsPublishing ||
            host.Lifetime.IsClosing) return;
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
        if (imports.IsBusy || workspace.IsBusy || operation.IsPublishing ||
            host.Lifetime.IsClosing) return;
        if (mode != TerminalImportMode.Compare && host.Editing.Pending) { host.Status("DraftInvalid"); return; }
        string path = host.Controls.Review.ImportPath.Text;
        host.Editing.UpdateInputs(() =>
        {
            host.ImportPathInput.Text = string.Empty;
            host.ImportPathInput.ClearHistoryChanges();
        });
        _comparisonIndex = -1;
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
        if (operation.Form.ImportComparison is not { Findings.Count: > 0 } report) return;
        _comparisonIndex = (_comparisonIndex + 1) % report.Findings.Count;
        ShowComparison();
    }

    internal void ShowComparison()
    {
        var form = operation.Form;
        if (form.ImportComparison is not { } report) return;
        string compatibility = PresentationStrings.ImportCompatibility(report.Compatibility, form.Locale);
        string coverage = host.LocalizedText(report.CoverageComplete ? "CoverageComplete" : "CoverageIncomplete");
        string inventory = host.LocalizedText(report.InventoryComplete ? "InventoryComplete" : "InventoryIncomplete");
        host.Controls.Editor.Help.Text = TerminalDisplayText.SingleLine($"{compatibility} | {coverage} | {inventory} | {host.LocalizedNumber(report.RetainedFindingCount)}");
        if (_comparisonIndex >= 0 && report.Findings.Count > 0)
        {
            _comparisonIndex %= report.Findings.Count;
            DefinitionImportFinding finding = report.Findings[_comparisonIndex];
            DefinitionImportSchemaExplanation? explanation = form.ExplainImportFinding(finding);
            string severity = host.LocalizedText(finding.Kind is DefinitionImportFindingKind.Unassessed
                or DefinitionImportFindingKind.ContextDerivedValue ? "FindingInformation" : "FindingError");
            host.Controls.Editor.Help.Text += "\n" + TerminalDisplayText.SingleLine($"{host.LocalizedNumber(_comparisonIndex + 1)}/{host.LocalizedNumber(report.RetainedFindingCount)} [{severity}] " +
                PresentationStrings.ImportFinding(finding.Kind, form.Locale) +
                (explanation is null ? "" : " | " + explanation.Title));
        }
        string eligibility = host.LocalizedText(form.CanAdoptImportComparison ? "AutofillEligible" : "AutofillRefused");
        host.StatusCode = form.ImportAutofillCode;
        host.Controls.Footer.Status.Text = TerminalDisplayText.SingleLine(eligibility + " " + PresentationStrings.ImportAutofill(code: form.ImportAutofillCode, locale: form.Locale) +
            (form.CanAdoptImportComparison ? "" : " " + host.LocalizedText("ComparisonRecovery")));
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
