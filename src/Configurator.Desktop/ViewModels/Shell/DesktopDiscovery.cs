namespace Configurator.Desktop.ViewModels.Shell;

using CommunityToolkit.Mvvm.Input;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Presentation;

/// <summary>Applies workspace discovery, enforces page bounds and resolves matches to live editors.</summary>
internal sealed class DesktopDiscovery(DesktopNavigationViewModel navigation, FormWorkspaceViewModel workspace)
{
    private DefinitionFormModel? Form => navigation.ActiveForm;
    private string _searchText = string.Empty;
    private bool _includeInactive;
    private DefinitionDiscoveryFilter _discoveryFilter = DefinitionDiscoveryFilter.All;
    private int _discoveryPageIndex;
    private DefinitionDiscoveryMatch[] _discoveryResults = [];
    private WorkspaceCommandDescriptor[] _discoveryCommands = [];
    private DefinitionDiscoveryMatch? _selectedDiscoveryResult;
    private DiscoveryFeedback _discoveryFeedback;
    private enum DiscoveryFeedback { None, Limit, Inactive, Unavailable }

    internal void Reset()
    {
        _searchText = Form?.DiscoveryQuery ?? string.Empty;
        _includeInactive = Form?.DiscoverySelection.IncludeInactive ?? false;
        _discoveryFilter = Form?.DiscoverySelection.Filter ?? DefinitionDiscoveryFilter.All;
        _discoveryPageIndex = 0;
        _discoveryFeedback = DiscoveryFeedback.None;
        navigation.Changed(nameof(SearchText));
        navigation.Changed(nameof(IncludeInactive));
        navigation.Changed(nameof(DiscoveryFilter));
        navigation.Changed(nameof(IsDiscoveryFilterAll));
        navigation.Changed(nameof(IsDiscoveryFilterInvalid));
        navigation.Changed(nameof(IsDiscoveryFilterMissing));
        navigation.Changed(nameof(IsDiscoveryFilterModified));
        navigation.Changed(nameof(IsDiscoveryFilterDeferred));
    }

    internal void SynchronizeQuery()
    {
        if (Form is not null && _discoveryFeedback != DiscoveryFeedback.Limit &&
            _searchText != Form.DiscoveryQuery)
        {
            _searchText = Form.DiscoveryQuery;
            navigation.Changed(nameof(SearchText));
        }
    }

    internal string SearchText
    {
        get => _searchText;
        set
        {
            if (navigation.IsDisposed || !navigation.Change(ref _searchText, value ?? string.Empty)) return;
            if (!string.IsNullOrEmpty(_searchText)) navigation.Layout.IsDiscoveryOpen = true;
            ApplyDiscovery();
        }
    }
    internal bool IncludeInactive
    {
        get => _includeInactive;
        set
        {
            if (navigation.IsDisposed || !navigation.Change(ref _includeInactive, value)) return;
            if (value) navigation.Layout.IsDiscoveryOpen = true;
            ApplyDiscovery();
        }
    }
    internal DefinitionDiscoveryFilter DiscoveryFilter
    {
        get => _discoveryFilter;
        set
        {
            if (navigation.IsDisposed || !Enum.IsDefined(value) || !navigation.Change(ref _discoveryFilter, value)) return;
            if (value != DefinitionDiscoveryFilter.All) navigation.Layout.IsDiscoveryOpen = true;
            navigation.Changed(nameof(IsDiscoveryFilterAll));
            navigation.Changed(nameof(IsDiscoveryFilterInvalid));
            navigation.Changed(nameof(IsDiscoveryFilterMissing));
            navigation.Changed(nameof(IsDiscoveryFilterModified));
            navigation.Changed(nameof(IsDiscoveryFilterDeferred));
            ApplyDiscovery();
        }
    }
    internal bool IsDiscoveryFilterAll => DiscoveryFilter == DefinitionDiscoveryFilter.All;
    internal bool IsDiscoveryFilterInvalid => DiscoveryFilter == DefinitionDiscoveryFilter.Invalid;
    internal bool IsDiscoveryFilterMissing => DiscoveryFilter == DefinitionDiscoveryFilter.MissingRequired;
    internal bool IsDiscoveryFilterModified => DiscoveryFilter == DefinitionDiscoveryFilter.Modified;
    internal bool IsDiscoveryFilterDeferred => DiscoveryFilter == DefinitionDiscoveryFilter.DeferredSecret;
    internal IReadOnlyList<WorkspaceCommandDescriptor> DiscoveryCommands => _discoveryCommands;
    internal bool HasDiscoveryCommands => !navigation.IsDisposed && navigation.Layout.IsCommandPaletteOpen && _discoveryCommands.Length > 0;
    internal IReadOnlyList<DefinitionDiscoveryMatch> DiscoveryResults => _discoveryResults;
    internal int DiscoveryTotal => _discoveryFeedback == DiscoveryFeedback.Limit ? 0 : Form?.Projection.Discovery.TotalCount ?? 0;
    internal int DiscoveryPageNumber => _discoveryPageIndex + 1;
    internal int DiscoveryPageCount => Math.Max(val1: 1, val2: (DiscoveryTotal + 24) / 25);
    internal bool HasDiscoveryQuery => SearchText.Length > 0 || IncludeInactive || DiscoveryFilter != DefinitionDiscoveryFilter.All;
    internal bool HasDiscoveryPages => DiscoveryPageCount > 1;
    internal bool CanPreviousDiscoveryPage => !navigation.IsDisposed && _discoveryPageIndex > 0;
    internal bool CanNextDiscoveryPage => !navigation.IsDisposed && DiscoveryPageNumber < DiscoveryPageCount;
    internal string DiscoveryGuidance => _discoveryFeedback == DiscoveryFeedback.None
        ? string.Empty : workspace.Strings["Discovery" + _discoveryFeedback];
    internal DefinitionDiscoveryMatch? SelectedDiscoveryResult
    {
        get => _selectedDiscoveryResult;
        set
        {
            if (navigation.IsDisposed || value is not null && !_discoveryResults.Contains(value) ||
                !navigation.Change(ref _selectedDiscoveryResult, value) || value is null) return;
            NavigateDiscovery(value);
        }
    }

    internal void PreviousDiscoveryPage() { _discoveryPageIndex--; RefreshDiscovery(); }
    internal void NextDiscoveryPage() { _discoveryPageIndex++; RefreshDiscovery(); }

    private void ApplyDiscovery()
    {
        _discoveryPageIndex = 0;
        _discoveryFeedback = DiscoveryFeedback.None;
        if (Form is not null)
        {
            try { Form.SetDiscoverySelection(new(SearchText, IncludeInactive, filter: DiscoveryFilter)); }
            catch (ArgumentException) { _discoveryFeedback = DiscoveryFeedback.Limit; }
        }
        RefreshDiscovery();
    }

    internal void RefreshDiscovery()
    {
        _discoveryPageIndex = Math.Clamp(value: _discoveryPageIndex, min: 0, max: DiscoveryPageCount - 1);
        _discoveryResults = _discoveryFeedback == DiscoveryFeedback.Limit ? [] :
            Form?.Projection.Matches.Skip(_discoveryPageIndex * 25).Take(25).ToArray() ?? [];
        _discoveryCommands = Form is null || _discoveryFeedback == DiscoveryFeedback.Limit ? [] :
            Form.GetAvailableCommands(string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim()).ToArray();
        _selectedDiscoveryResult = null;
        foreach (string property in new[] { nameof(DiscoveryResults), nameof(SelectedDiscoveryResult),
            nameof(DiscoveryCommands), nameof(HasDiscoveryCommands),
            nameof(DiscoveryTotal), nameof(DiscoveryPageNumber), nameof(DiscoveryPageCount), nameof(HasDiscoveryQuery),
            nameof(HasDiscoveryPages), nameof(CanPreviousDiscoveryPage), nameof(CanNextDiscoveryPage),
            nameof(DiscoveryGuidance) }) navigation.Changed(property);
        navigation.PreviousDiscoveryPageCommand.NotifyCanExecuteChanged();
        navigation.NextDiscoveryPageCommand.NotifyCanExecuteChanged();
    }

    private void NavigateDiscovery(DefinitionDiscoveryMatch match)
    {
        if (Form is not { } form) return;
        _discoveryFeedback = DiscoveryFeedback.None;
        if (!match.Entry.IsActive) _discoveryFeedback = DiscoveryFeedback.Inactive;
        else
        {
            var input = DefinitionFieldId.TryParse(match.Entry.FieldId, out var fieldId)
                ? form.Fields.FirstOrDefault(field => field.Definition.Id == fieldId)
                : null;
            DefinitionPath path = DefinitionPath.FromSegments(input is null
                ? match.Entry.RelativePath : new[] { input.Definition.Name }.Concat(match.Entry.RelativePath));
            if (!form.FocusEditor(path, preserveDiscovery: true) ||
                DesktopWizard.FindEditor(workspace.Fields, path) is not { } target)
                _discoveryFeedback = DiscoveryFeedback.Unavailable;
            else
            {
                navigation.Layout.IsDiscoveryOpen = false;
                navigation.Layout.IsCommandPaletteOpen = false;
                navigation.Reveal(target);
                target.RequestFocus();
            }
        }
        navigation.Changed(nameof(DiscoveryGuidance));
    }

    internal void Clear()
    {
        _discoveryResults = [];
        _selectedDiscoveryResult = null;
    }
}
