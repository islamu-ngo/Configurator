namespace Configurator.Desktop.ViewModels.Shell;

using CommunityToolkit.Mvvm.Input;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Presentation;

/// <summary>Resolves wizard actions and diagnostic corrections against the active editors.</summary>
internal sealed class DesktopWizard(DesktopNavigationViewModel navigation, FormWorkspaceViewModel workspace)
{
    private DefinitionFormModel? Form => navigation.ActiveForm;
    private WorkspaceNavigationProjection? WizardNavigation => navigation.WizardNavigation;
    private DesktopSectionViewModel? SelectedSection => navigation.SelectedSection;
    private DesktopErrorSummaryItem[] _errorSummaryItems = [];
    private bool _showErrorSummary;
    internal bool HasErrorSummary => !navigation.IsDisposed && navigation.Layout.IsConfigure && _showErrorSummary && _errorSummaryItems.Length > 0;
    internal IReadOnlyList<DesktopErrorSummaryItem> ErrorSummaryItems => _errorSummaryItems;
    internal string ErrorSummaryHeading => _errorSummaryItems.Length == 0
        ? string.Empty
        : $"{workspace.Strings.Read("ErrorSummaryTitle")} ({_errorSummaryItems.Length})";
    internal bool FocusInSectionBySection(DefinitionPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (navigation.IsDisposed || Form is not { } form) return false;
        navigation.Layout.IsDocumentOpen = false;
        navigation.Layout.LayoutMode = ConfigureLayoutMode.SectionBySection;
        navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        if (!form.FocusEditor(path, preserveDiscovery: true)) return false;
        if (FindEditor(workspace.Fields, path) is { } target)
        {
            navigation.Reveal(target);
            target.RequestFocus();
        }
        return true;
    }
    internal void JumpNextUnvisited()
    {
        string? sectionId = WizardNavigation?.NextUnvisitedSectionId;
        SelectSectionById(sectionId);
        if (!string.IsNullOrEmpty(sectionId) &&
            navigation.Sections.FirstOrDefault(s => s.Id == sectionId) is { Fields.Count: > 0 } section)
        {
            navigation.Reveal(section.Fields[0]);
            section.Fields[0].RequestFocus();
        }
    }

    internal bool FocusActionableTarget(bool errorsOnly)
    {
        if (navigation.IsDisposed || Form is not { } form) return false;
        navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        WorkspaceActionableTarget? target = errorsOnly
            ? form.ResolveNextErrorTarget(SelectedSection?.Id)
            : form.ResolveNextRequiredTarget(SelectedSection?.Id);
        if (target is null)
        {
            return FocusFallback(errorsOnly);
        }
        if (FocusPath(target.DefinitionPath))
        {
            _showErrorSummary = true;
            RefreshErrorSummary();
            return true;
        }
        SelectSectionById(target.SectionId);
        return true;
    }

    private bool FocusFallback(bool errorsOnly)
    {
        string? fallbackSection = errorsOnly ? WizardNavigation?.NextErrorSectionId : WizardNavigation?.NextRequiredSectionId;
        SelectSectionById(fallbackSection);
        return fallbackSection is not null;
    }

    private bool FocusPath(DefinitionPath path)
    {
        if (navigation.IsDisposed || Form is not { } form || !form.FocusEditor(path, preserveDiscovery: true))
            return false;
        FieldViewModel? target = FindEditor(workspace.Fields, path);
        if (target is null) return false;
        navigation.Reveal(target);
        target.RequestFocus();
        return true;
    }

    internal void SelectSectionById(string? sectionId)
    {
        if (navigation.IsDisposed || string.IsNullOrEmpty(sectionId)) return;
        DesktopSectionViewModel? match = navigation.Sections.FirstOrDefault(section => string.Equals(a: section.Id, b: sectionId, StringComparison.Ordinal));
        if (match is not null) navigation.SelectedSection = match;
    }

    internal void OnWorkspaceValidationCompleted(bool ready)
    {
        _showErrorSummary = !ready;
        RefreshErrorSummary();
    }

    internal void RefreshErrorSummary()
    {
        if (navigation.IsDisposed || Form is null || !_showErrorSummary)
        {
            _errorSummaryItems = [];
            navigation.Changed(nameof(ErrorSummaryItems));
            navigation.Changed(nameof(ErrorSummaryHeading));
            navigation.Changed(nameof(HasErrorSummary));
            return;
        }
        DefinitionValidationResult validation = Form.Validate();
        List<DesktopErrorSummaryItem> items = [];
        foreach (DefinitionDiagnostic diagnostic in validation.Diagnostics)
        {
            items.Add(CreateItem(diagnostic));
            if (items.Count >= 12) break;
        }
        _errorSummaryItems = items.ToArray();
        if (_errorSummaryItems.Length == 0) _showErrorSummary = false;
        navigation.Changed(nameof(ErrorSummaryItems));
        navigation.Changed(nameof(ErrorSummaryHeading));
        navigation.Changed(nameof(HasErrorSummary));
    }

    private DesktopErrorSummaryItem CreateItem(DefinitionDiagnostic diagnostic)
    {
        FieldViewModel? field = FindFieldForDiagnostic(diagnostic);
        return new DesktopErrorSummaryItem(Title: field?.Title ?? diagnostic.FieldId,
            Description: field?.ErrorText ?? diagnostic.Code, diagnostic,
            new RelayCommand(() =>
            {
                if (diagnostic.Location is { } location)
                    FocusCorrection(diagnostic.FieldId, location);
                else if (Form?.ResolveActionableTarget(diagnostic) is { } actionable)
                    FocusPath(actionable.DefinitionPath);
            }));
    }

    internal void Reset() => _showErrorSummary = false;
    internal void Clear() => _errorSummaryItems = [];

    private FieldViewModel? FindFieldForDiagnostic(DefinitionDiagnostic diagnostic)
    {
        if (Form is null) return null;
        if (diagnostic.Location is { } location &&
            Form.TryResolveCorrectionPath(diagnostic.FieldId, location, out DefinitionPath path))
        {
            return FindEditor(workspace.Fields, path)
                ?? workspace.Fields.FirstOrDefault(f => string.Equals(a: f.Id, b: diagnostic.FieldId, StringComparison.Ordinal));
        }
        if (Form.ResolveActionableTarget(diagnostic) is { } actionable)
        {
            return FindEditor(workspace.Fields, actionable.DefinitionPath)
                ?? workspace.Fields.FirstOrDefault(f => string.Equals(a: f.Id, b: diagnostic.FieldId, StringComparison.Ordinal));
        }
        return workspace.Fields.FirstOrDefault(f => string.Equals(a: f.Id, b: diagnostic.FieldId, StringComparison.Ordinal));
    }

    internal bool FocusCorrection(string fieldId, DefinitionCorrectionLocation location)
    {
        if (navigation.IsDisposed || Form is not { } form ||
            !form.TryResolveCorrectionPath(fieldId, location, out DefinitionPath path) ||
            !form.FocusEditor(path)) return false;
        FieldViewModel? target = FindEditor(workspace.Fields, path);
        if (target is null) return false;
        navigation.Reveal(target);
        target.RequestFocus();
        return true;
    }

    internal static FieldViewModel? FindEditor(IEnumerable<FieldViewModel> fields, DefinitionPath path)
    {
        foreach (FieldViewModel field in fields)
        {
            // The root wrapper and its actual editor share the literal empty path.
            if (field is not RootFieldViewModel && field.EditorPath.Segments.SequenceEqual(path.Segments))
                return field;
            if (FindEditor(field.Descendants, path) is { } child) return child;
        }
        return null;
    }
}
