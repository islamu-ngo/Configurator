namespace Configurator.Terminal.Presenters;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Resources;

/// <summary>Projects the retained comparison without reading a native editor or changing its draft.</summary>
internal sealed class TerminalComparisonPresenter(DefinitionFormModel form)
{
    private int _index = -1;

    internal bool CanFill(bool pending, bool hasPath) =>
        !pending && (form.ImportComparison is null ? hasPath : form.CanAdoptImportComparison);

    internal void Reset() => _index = -1;

    internal void Next()
    {
        if (form.ImportComparison is { Findings.Count: > 0 } report)
            _index = (_index + 1) % report.Findings.Count;
    }

    internal (string Help, string Status, string? Code)? Render()
    {
        if (form.ImportComparison is not { } report) return null;
        string Text(string key) => TerminalStrings.Get(key: key, locale: form.Locale);
        string Number(int value) => value.ToString(TerminalStrings.Culture(form.Locale));
        string compatibility = PresentationStrings.ImportCompatibility(report.Compatibility, form.Locale);
        string coverage = Text(report.CoverageComplete ? "CoverageComplete" : "CoverageIncomplete");
        string inventory = Text(report.InventoryComplete ? "InventoryComplete" : "InventoryIncomplete");
        string help = TerminalDisplayText.SingleLine($"{compatibility} | {coverage} | {inventory} | {Number(report.RetainedFindingCount)}");
        if (_index >= 0 && report.Findings.Count > 0)
        {
            _index %= report.Findings.Count;
            DefinitionImportFinding finding = report.Findings[_index];
            DefinitionImportSchemaExplanation? explanation = form.ExplainImportFinding(finding);
            string severity = Text(finding.Kind is DefinitionImportFindingKind.Unassessed
                or DefinitionImportFindingKind.ContextDerivedValue ? "FindingInformation" : "FindingError");
            help += "\n" + TerminalDisplayText.SingleLine($"{Number(_index + 1)}/{Number(report.RetainedFindingCount)} [{severity}] " +
                PresentationStrings.ImportFinding(finding.Kind, form.Locale) +
                (explanation is null ? "" : " | " + explanation.Title));
        }
        string eligibility = Text(form.CanAdoptImportComparison ? "AutofillEligible" : "AutofillRefused");
        string status = TerminalDisplayText.SingleLine(eligibility + " " +
            PresentationStrings.ImportAutofill(code: form.ImportAutofillCode, locale: form.Locale) +
            (form.CanAdoptImportComparison ? "" : " " + Text("ComparisonRecovery")));
        return (help, status, form.ImportAutofillCode);
    }
}
