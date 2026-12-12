namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;

public sealed record DefinitionFormExperience
{
    internal DefinitionFormExperience(string id, string title, FieldDisclosure initialDisclosure,
        string navigation, IEnumerable<string> sections, string? description)
    {
        Id = id;
        Title = title;
        Description = description;
        InitialDisclosure = initialDisclosure;
        Navigation = navigation;
        Sections = Array.AsReadOnly(sections.ToArray());
    }

    public string Id { get; }
    public string Title { get; }
    public string? Description { get; }
    public FieldDisclosure InitialDisclosure { get; }
    public string Navigation { get; }
    public IReadOnlyList<string> Sections { get; }
}

public sealed record DefinitionFormProgress
{
    public static DefinitionFormProgress Empty { get; } = new()
    {
        Ready = 0, Required = 0, Missing = 0, Invalid = 0, Deferred = 0
    };

    public required int Ready { get; init; }
    public required int Required { get; init; }
    public required int Missing { get; init; }
    public required int Invalid { get; init; }
    public required int Deferred { get; init; }
    public int? Percent => Required == 0 ? null : 100 * Ready / Required;
}

public sealed record DefinitionFormSectionGroup
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string? Description { get; init; }
    public required FieldDisclosure Disclosure { get; init; }
    public required bool InitiallyCollapsed { get; init; }
    public required bool IsApplicable { get; init; }
    public required bool HasBlockingIssue { get; init; }
    public required bool IsExpanded { get; init; }
    public required IReadOnlyList<DefinitionPath> Paths { get; init; }
    public required IReadOnlyList<string> Fields { get; init; }
}

public sealed record DefinitionFormSection
{
    internal DefinitionFormSection(
        string id,
        string title,
        string? description,
        IEnumerable<DefinitionFieldId> fields,
        FieldDisclosure disclosure = FieldDisclosure.Guided,
        IEnumerable<DefinitionPath>? paths = null,
        IEnumerable<DefinitionFormSectionGroup>? groups = null,
        bool isApplicable = true)
    {
        Id = id;
        Title = title;
        Description = description;
        FieldIds = Array.AsReadOnly(fields.ToArray());
        Fields = Array.AsReadOnly(FieldIds.Select(id => id.ToString()).ToArray());
        Disclosure = disclosure;
        Paths = Array.AsReadOnly(paths?.ToArray() ?? []);
        Groups = Array.AsReadOnly(groups?.ToArray() ?? []);
        IsApplicable = isApplicable;
    }

    public string Id { get; }
    public string Title { get; }
    public string? Description { get; }
    internal IReadOnlyList<DefinitionFieldId> FieldIds { get; }
    public IReadOnlyList<string> Fields { get; }
    public FieldDisclosure Disclosure { get; }
    public IReadOnlyList<DefinitionPath> Paths { get; }
    public IReadOnlyList<DefinitionFormSectionGroup> Groups { get; }
    public bool IsApplicable { get; }
}

/// <summary>Value-free workspace projection shared by native and browser clients.</summary>
public sealed class DefinitionFormProjection
{
    private readonly HashSet<DefinitionFieldId> _visibleFields;
    private readonly Lazy<DefinitionDiscoverySnapshot> _discovery;
    private readonly Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> _entries;
    private readonly Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> _relevantEntries;

    private DefinitionFormProjection(
        DefinitionFormProgress progress,
        Lazy<DefinitionDiscoverySnapshot> discovery,
        Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> entries,
        Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> relevantEntries,
        IReadOnlyList<DefinitionFormSection> sections,
        IEnumerable<DefinitionFieldId> visibleFields,
        IReadOnlyDictionary<string, DefinitionFormProgress> sectionProgress,
        IReadOnlyDictionary<string, SectionStatusProjection> sectionStatuses,
        IReadOnlyDictionary<string, FieldState> fieldStatesById,
        WorkspaceProgressSummary progressSummary,
        WorkspaceNavigationProjection navigation,
        WorkspacePresentationOptions presentationOptions,
        DefinitionConfigurationContext? configurationContext,
        WorkspaceContextProjection? contextSummary,
        IReadOnlyList<ArtifactDefinition> eligibleArtifacts,
        DefinitionDiagnostic? nextActionableDiagnostic,
        WorkspaceActionableTarget? nextActionableTarget,
        WorkspaceChangeFacts changes)
    {
        Progress = progress;
        _discovery = discovery;
        _entries = entries;
        _relevantEntries = relevantEntries;
        Sections = sections;
        SectionProgress = sectionProgress;
        SectionStatuses = sectionStatuses;
        FieldStatesById = fieldStatesById;
        ProgressSummary = progressSummary;
        Navigation = navigation;
        PresentationOptions = presentationOptions;
        _visibleFields = visibleFields.ToHashSet();
        ConfigurationContext = configurationContext;
        ContextSummary = contextSummary;
        EligibleArtifacts = eligibleArtifacts;
        NextActionableDiagnostic = nextActionableDiagnostic;
        NextActionableTarget = nextActionableTarget;
        HasChanges = changes.HasChanges;
        ChangedSectionIds = changes.ChangedSectionIds;
    }

    private DefinitionFormProjection(
        DefinitionFormProjection current,
        Lazy<DefinitionDiscoverySnapshot>? discovery = null,
        IReadOnlyList<DefinitionFormSection>? sections = null,
        IReadOnlyDictionary<string, SectionStatusProjection>? sectionStatuses = null,
        WorkspaceProgressSummary? progressSummary = null,
        WorkspaceNavigationProjection? navigation = null,
        bool updateNextActionable = false,
        DefinitionDiagnostic? nextActionableDiagnostic = null,
        WorkspaceActionableTarget? nextActionableTarget = null)
    {
        Progress = current.Progress;
        _discovery = discovery ?? current._discovery;
        _entries = current._entries;
        Sections = sections ?? current.Sections;
        SectionProgress = current.SectionProgress;
        SectionStatuses = sectionStatuses ?? current.SectionStatuses;
        FieldStatesById = current.FieldStatesById;
        ProgressSummary = progressSummary ?? current.ProgressSummary;
        Navigation = navigation ?? current.Navigation;
        PresentationOptions = current.PresentationOptions;
        _relevantEntries = current._relevantEntries;
        _visibleFields = current._visibleFields;
        ConfigurationContext = current.ConfigurationContext;
        ContextSummary = current.ContextSummary;
        EligibleArtifacts = current.EligibleArtifacts;
        NextActionableDiagnostic = updateNextActionable ? nextActionableDiagnostic : current.NextActionableDiagnostic;
        NextActionableTarget = updateNextActionable ? nextActionableTarget : current.NextActionableTarget;
        HasChanges = current.HasChanges;
        ChangedSectionIds = current.ChangedSectionIds;
    }

    internal DefinitionFormProjection WithDiscovery(Lazy<DefinitionDiscoverySnapshot> discovery) =>
        new(this, discovery: discovery);

    internal DefinitionFormProjection WithNavigation(DefinitionFormModel form, string? openedSectionId)
    {
        IReadOnlyDictionary<string, SectionStatusProjection> updatedStatuses = SectionStatuses;
        WorkspaceProgressSummary updatedSummary = ProgressSummary;
        if (!string.IsNullOrEmpty(openedSectionId) && SectionStatuses.TryGetValue(openedSectionId, out SectionStatusProjection? existing))
        {
            SectionReviewCoverage coverage = form.GetSectionCoverage(openedSectionId, out bool hasNewlyRelevant);
            if (existing.Coverage != coverage || existing.HasNewlyRelevantSettings != hasNewlyRelevant)
            {
                var next = new Dictionary<string, SectionStatusProjection>(SectionStatuses.Count, StringComparer.Ordinal);
                foreach (var pair in SectionStatuses)
                    next[pair.Key] = pair.Value;
                next[openedSectionId] = existing with
                {
                    Coverage = coverage,
                    HasNewlyRelevantSettings = hasNewlyRelevant
                };
                updatedStatuses = new ReadOnlyDictionary<string, SectionStatusProjection>(next);
                int openedCount = 0;
                foreach (var status in updatedStatuses.Values)
                {
                    if (status.ConfigurationStatus != SectionConfigurationStatus.OutsideSelectedScope &&
                        status.Coverage != SectionReviewCoverage.NotVisited)
                        openedCount++;
                }
                updatedSummary = ProgressSummary with { OpenedSections = openedCount };
            }
        }

        DefinitionFormExperience activeExperience = form.Experiences.Single(item => item.Id == form.SelectedExperienceId);
        WorkspaceNavigationProjection nextNavigation = WorkspaceNavigationProjection.Create(
            activeExperience, Sections, updatedStatuses, form.CurrentSectionId);
        DefinitionDiagnostic? nextDiagnostic = form.Facts.GetNextActionableDiagnostic(form, form.CurrentSectionId);
        WorkspaceActionableTarget? nextTarget = nextDiagnostic is null ? null : form.Facts.ResolveActionableTarget(form, nextDiagnostic);
        return new(
            this,
            sectionStatuses: updatedStatuses,
            progressSummary: updatedSummary,
            navigation: nextNavigation,
            updateNextActionable: true,
            nextActionableDiagnostic: nextDiagnostic,
            nextActionableTarget: nextTarget);
    }

    internal DefinitionFormProjection WithGroupExpansion(string sectionId, string groupId, bool expanded)
    {
        for (int s = 0; s < Sections.Count; s++)
        {
            DefinitionFormSection section = Sections[s];
            if (!string.Equals(a: section.Id, b: sectionId, StringComparison.Ordinal)) continue;
            for (int g = 0; g < section.Groups.Count; g++)
            {
                DefinitionFormSectionGroup group = section.Groups[g];
                if (!string.Equals(a: group.Id, b: groupId, StringComparison.Ordinal)) continue;
                bool targetExpanded = group.HasBlockingIssue || expanded;
                if (group.IsExpanded == targetExpanded) return this;
                DefinitionFormSectionGroup[] nextGroups = section.Groups.ToArray();
                nextGroups[g] = group with { IsExpanded = targetExpanded };
                DefinitionFormSection[] nextSections = Sections.ToArray();
                nextSections[s] = new DefinitionFormSection(
                    id: section.Id,
                    title: section.Title,
                    description: section.Description,
                    section.FieldIds,
                    section.Disclosure,
                    section.Paths,
                    nextGroups,
                    section.IsApplicable);
                return new(this, sections: Array.AsReadOnly(nextSections));
            }
            return this;
        }
        return this;
    }

    public DefinitionFormProgress Progress { get; }
    public DefinitionConfigurationContext? ConfigurationContext { get; }
    public WorkspaceContextProjection? ContextSummary { get; }
    public IReadOnlyList<ArtifactDefinition> EligibleArtifacts { get; }
    public DefinitionDiagnostic? NextActionableDiagnostic { get; }
    public WorkspaceActionableTarget? NextActionableTarget { get; }
    public DefinitionDiscoverySnapshot Discovery => _discovery.Value;
    public IReadOnlyList<DefinitionDiscoveryMatch> Matches => Discovery.Matches;
    public IReadOnlyList<DefinitionDiscoveryEntry> Entries => _entries.Value;
    /// <summary>Active relevant effects and their literal-path ancestors, before client paging.</summary>
    public IReadOnlyList<DefinitionDiscoveryEntry> RelevantEntries => _relevantEntries.Value;
    public IReadOnlyList<DefinitionFormSection> Sections { get; }
    /// <summary>Whether answers, omissions, or drafts differ from the adopted workspace.</summary>
    public bool HasChanges { get; }
    /// <summary>Declared section IDs whose editing state differs from the adopted workspace.</summary>
    public IReadOnlySet<string> ChangedSectionIds { get; }
    public IReadOnlyDictionary<string, DefinitionFormProgress> SectionProgress { get; }
    public IReadOnlyDictionary<string, SectionStatusProjection> SectionStatuses { get; }
    public IReadOnlyDictionary<string, FieldState> FieldStatesById { get; }
    internal bool AreEntriesMaterialized => _entries.IsValueCreated;
    public WorkspaceProgressSummary ProgressSummary { get; }
    public WorkspaceNavigationProjection Navigation { get; }
    public WorkspacePresentationOptions PresentationOptions { get; }
    public bool IsFieldVisible(string fieldId) =>
        fieldId is not null && FieldStatesById.TryGetValue(fieldId, out FieldState? state) && _visibleFields.Contains(state.Id);

    internal static DefinitionFormProjection Create(DefinitionFormModel form)
    {
        DefinitionFormFacts facts = form.Facts;
        DefinitionFormSection[] enrichedSections = DefinitionSectionProjection.Create(form, facts);
        var statuses = DefinitionSectionProjection.Statuses(form, facts, enrichedSections);
        var readOnlyStatuses = new ReadOnlyDictionary<string, SectionStatusProjection>(statuses);
        WorkspaceProgressSummary progressSummary = DefinitionSectionProjection.Summarize(facts, statuses);

        DefinitionFormExperience activeExperience = form.Experiences.Single(item => item.Id == form.SelectedExperienceId);
        WorkspaceNavigationProjection navigation = WorkspaceNavigationProjection.Create(
            activeExperience, enrichedSections, readOnlyStatuses, form.CurrentSectionId);
        IReadOnlyList<ArtifactDefinition> eligibleArtifacts = form.EligibleArtifacts;
        WorkspaceContextProjection? contextSummary = WorkspaceContextProjection.Create(form, facts.Validation.ConfigurationContext, eligibleArtifacts);
        DefinitionDiagnostic? nextActionableDiagnostic = facts.GetNextActionableDiagnostic(form, form.CurrentSectionId);
        WorkspaceActionableTarget? nextActionableTarget = nextActionableDiagnostic is null
            ? null
            : facts.ResolveActionableTarget(form, nextActionableDiagnostic);

        var visibleFields = new List<DefinitionFieldId>(facts.Validation.Fields.Count);
        foreach (FieldState state in facts.Validation.Fields)
        {
            if (state.IsActive && form.HasField(state.Id) &&
                form.Visibility.IsRootVisible(state.Id, facts, activeExperience, statuses))
                visibleFields.Add(state.Id);
        }

        return new DefinitionFormProjection(
            facts.Progress,
            form.CurrentDiscovery,
            entries: form.OrderedEntries,
            relevantEntries: form.CurrentRelevantEntries,
            Array.AsReadOnly(enrichedSections),
            visibleFields,
            facts.SectionProgress,
            readOnlyStatuses,
            facts.FieldStatesById,
            progressSummary,
            navigation,
            form.PresentationOptions,
            facts.Validation.ConfigurationContext,
            contextSummary,
            eligibleArtifacts,
            nextActionableDiagnostic,
            nextActionableTarget,
            form.WorkspaceChanges);
    }
}
