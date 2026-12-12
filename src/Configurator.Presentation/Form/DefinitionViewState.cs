namespace Configurator.Presentation;

using Configurator.Core.Definitions;

internal enum ViewSelection { Rejected, Unchanged, Changed }

/// <summary>Transient disclosure and discovery selection; the form alone settles and notifies transitions.</summary>
internal sealed class DefinitionViewState(string selectedExperienceId, DefinitionEditorVisibilityPolicy initialVisibility)
{
    internal string SelectedExperienceId { get; private set; } = selectedExperienceId;
    internal string Locale { get; set; } = "";
    private DefinitionEditorVisibilityPolicy InitialVisibility { get; } = initialVisibility;
    internal DefinitionEditorVisibilityPolicy EditorVisibility { get; private set; } = initialVisibility;
    internal bool OptionalEditorsExpanded { get; private set; }
    internal FieldDisclosure? DisclosureOverride { get; private set; }
    internal DefinitionDiscoverySelection DiscoverySelection { get; set; } = new();
    internal WorkspacePresentationOptions PresentationOptions { get; set; } = new();
    internal string? CurrentSectionId { get; private set; }
    private readonly HashSet<string> _openedSections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<DefinitionPath>> _reviewedSignatures = new(StringComparer.Ordinal);
    private readonly HashSet<string> _downgradedSections = new(StringComparer.Ordinal);
    internal Dictionary<(string SectionId, string GroupId), bool> GroupExpansion { get; } = new();
    internal HashSet<string> PromotedPaths { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, bool> SectionExpansion { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, bool> EditorExpansion { get; } = new(StringComparer.Ordinal);

    internal bool ChangeDisclosure(FieldDisclosure? disclosure)
    {
        if (DisclosureOverride == disclosure) return false;
        DisclosureOverride = disclosure;
        OptionalEditorsExpanded = false;
        ResetExpansion(clearPromotions: false);
        return true;
    }

    internal ViewSelection SelectExperience(string id, IReadOnlyList<DefinitionFormExperience> experiences)
    {
        if (!experiences.Any(experience => experience.Id == id)) return ViewSelection.Rejected;
        if (SelectedExperienceId == id) return ViewSelection.Unchanged;
        SelectedExperienceId = id;
        SetAllSectionsExpanded(expanded: false);
        return ViewSelection.Changed;
    }

    internal void SetAllSectionsExpanded(bool expanded)
    {
        OptionalEditorsExpanded = expanded;
        ResetExpansion(clearPromotions: true);
    }

    internal bool SetSectionExpanded(DefinitionFormModel form, string sectionId, bool expanded)
    {
        if (EditorVisibility == DefinitionEditorVisibilityPolicy.Continuous
            ? !form.Sections.Any(section => section.Id == sectionId)
            : !form.Experiences.Single(experience => experience.Id == SelectedExperienceId).Sections.Contains(sectionId))
            return false;
        SectionExpansion[sectionId] = expanded;
        foreach (string rootId in form.Sections.Single(section => section.Id == sectionId).Fields)
        {
            string identity = form.GetEditorIdentity([rootId]);
            ClearEditorExpansion(identity, includeSelf: true);
            ClearPromotions(identity);
        }
        return true;
    }

    internal (bool LayoutChanged, bool VisibilityChanged) SetLayout(ConfigureLayoutMode mode,
        DefinitionEditorVisibilityPolicy? visibility)
    {
        DefinitionEditorVisibilityPolicy target = visibility ??
            (mode == ConfigureLayoutMode.SectionBySection && EditorVisibility == DefinitionEditorVisibilityPolicy.Continuous
                ? InitialVisibility : EditorVisibility);
        bool layoutChanged = PresentationOptions.LayoutMode != mode;
        bool visibilityChanged = EditorVisibility != target;
        if (layoutChanged) PresentationOptions = PresentationOptions with { LayoutMode = mode };
        if (visibilityChanged) EditorVisibility = target;
        return (layoutChanged, visibilityChanged);
    }

    internal bool RecordSectionOpened(string sectionId, bool acknowledgeNewlyRelevant)
    {
        bool changed = CurrentSectionId != sectionId;
        changed |= _openedSections.Add(sectionId);
        if (acknowledgeNewlyRelevant) changed |= _downgradedSections.Remove(sectionId);
        CurrentSectionId = sectionId;
        return changed;
    }

    internal void SetSectionReviewed(string sectionId, DefinitionFormFacts? reviewedFacts)
    {
        RecordSectionOpened(sectionId, acknowledgeNewlyRelevant: true);
        if (reviewedFacts is null)
            _reviewedSignatures.Remove(sectionId);
        else
            _reviewedSignatures[sectionId] = reviewedFacts.SectionActivePaths.TryGetValue(sectionId, out var paths)
                ? [.. paths] : [];
    }

    internal SectionReviewCoverage GetSectionCoverage(string sectionId, out bool hasNewlyRelevantSettings)
    {
        hasNewlyRelevantSettings = _downgradedSections.Contains(sectionId);
        if (_reviewedSignatures.ContainsKey(sectionId)) return SectionReviewCoverage.Reviewed;
        return _openedSections.Contains(sectionId) ? SectionReviewCoverage.Opened : SectionReviewCoverage.NotVisited;
    }

    internal bool ReconcileReviews(DefinitionFormFacts facts)
    {
        if (_reviewedSignatures.Count == 0) return false;
        bool changed = false;
        foreach ((string sectionId, HashSet<DefinitionPath> reviewed) in _reviewedSignatures.ToArray())
        {
            if (!facts.SectionActivePaths.TryGetValue(sectionId, out var active) || active.IsSubsetOf(reviewed))
                continue;
            _reviewedSignatures.Remove(sectionId);
            _downgradedSections.Add(sectionId);
            changed = true;
        }
        return changed;
    }

    internal bool IsSectionExpanded(DefinitionFormSection? section) =>
        section is not null && SectionExpansion.TryGetValue(section.Id, out bool expanded)
            ? expanded
            : EditorVisibility == DefinitionEditorVisibilityPolicy.Continuous || OptionalEditorsExpanded;

    internal bool ShowsAuthoredDetail(
        DefinitionFormSection? section, FieldDisclosure disclosure, DefinitionFormExperience experience)
    {
        if (IsSectionExpanded(section) || disclosure == FieldDisclosure.Essential)
            return true;
        FieldDisclosure effective = DisclosureOverride ?? experience.InitialDisclosure;
        return disclosure <= effective && (section is null || section.Disclosure <= effective);
    }

    private void ResetExpansion(bool clearPromotions)
    {
        SectionExpansion.Clear();
        EditorExpansion.Clear();
        if (clearPromotions) PromotedPaths.Clear();
    }

    internal void ClearEditorExpansion(string identity, bool includeSelf)
    {
        foreach (string key in EditorExpansion.Keys.Where(key => includeSelf && key == identity ||
            key.StartsWith(identity + "-", StringComparison.Ordinal)).ToArray())
            EditorExpansion.Remove(key);
    }

    internal void ClearPromotions(string identity) =>
        PromotedPaths.RemoveWhere(key => key == identity || key.StartsWith(identity + "-", StringComparison.Ordinal));

    internal void Clear()
    {
        ResetExpansion(clearPromotions: true);
        GroupExpansion.Clear();
        _openedSections.Clear();
        _reviewedSignatures.Clear();
        _downgradedSections.Clear();
        CurrentSectionId = null;
        DiscoverySelection = new();
    }
}
