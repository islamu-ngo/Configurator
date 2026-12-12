namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;

internal static class DefinitionSectionProjection
{
    internal static DefinitionFormSection[] Create(DefinitionFormModel form, DefinitionFormFacts facts)
    {
        IReadOnlyList<DefinitionFormSection> baseSections = form.OrderedSections;
        if (facts.Validation.ConfigurationContext is not null && form.Definition.Deployment is not null)
        {
            baseSections = Array.AsReadOnly(baseSections.Select(section => new DefinitionFormSection(
                id: section.Id, title: section.Title, description: section.Description,
                section.FieldIds.Where(fieldId => !form.IsConfigurationSelectorRoot(fieldId, facts.Validation)),
                section.Disclosure, section.Paths, section.Groups, section.IsApplicable))
                .Where(section => section.FieldIds.Count > 0 || section.Paths.Count > 0).ToArray());
        }

        DefinitionPath[]? inputDiagnosticPaths = InputDiagnosticPaths(form, facts);
        return baseSections.Count == 1
            ? [EnrichSection(form, facts, baseSections[0], inputDiagnosticPaths)]
            : baseSections.Select(section => EnrichSection(form, facts, section, inputDiagnosticPaths)).ToArray();
    }

    private static DefinitionPath[]? InputDiagnosticPaths(DefinitionFormModel form, DefinitionFormFacts facts)
    {
        if (!facts.HasInputErrors) return null;
        var paths = new DefinitionPath[facts.InputDiagnostics.Count];
        for (int index = 0; index < facts.InputDiagnostics.Count; index++)
        {
            DefinitionDiagnostic diagnostic = facts.InputDiagnostics[index];
            paths[index] = diagnostic.FieldId.Length > 0
                ? form.DataPath(diagnostic.RelativePath.Count == 0
                    ? [diagnostic.FieldId]
                    : [diagnostic.FieldId, .. diagnostic.RelativePath])
                : DefinitionPath.FromSegments(diagnostic.RelativePath);
        }
        return paths;
    }

    private static DefinitionFormSection EnrichSection(
        DefinitionFormModel form,
        DefinitionFormFacts facts,
        DefinitionFormSection section,
        DefinitionPath[]? inputDiagnosticPaths)
    {
        DefinitionSection? authored = form.FindAuthoredSection(section.Id);
        bool isApplicable = authored?.IsApplicable(facts.Validation) ?? true;
        if (section.Groups.Count == 0 && authored is null)
            return section;

        var enrichedGroups = new List<DefinitionFormSectionGroup>(section.Groups.Count);
        foreach (DefinitionFormSectionGroup group in section.Groups)
        {
            bool groupApplicable = IsGroupApplicable(authored, group, facts);
            bool hasBlocking = HasBlockingIssue(facts, group, inputDiagnosticPaths);
            bool? userExpanded = form.TryGetGroupExpansion(sectionId: section.Id, groupId: group.Id);
            bool isExpanded = hasBlocking || (userExpanded ?? !group.InitiallyCollapsed);
            enrichedGroups.Add(group with
            {
                IsApplicable = groupApplicable,
                HasBlockingIssue = hasBlocking,
                IsExpanded = isExpanded
            });
        }

        return new DefinitionFormSection(
            id: section.Id,
            title: section.Title,
            description: section.Description,
            section.FieldIds,
            section.Disclosure,
            section.Paths,
            enrichedGroups,
            isApplicable);
    }

    private static bool IsGroupApplicable(
        DefinitionSection? authored, DefinitionFormSectionGroup group, DefinitionFormFacts facts)
    {
        DefinitionSectionGroup? authoredGroup = authored?.Groups.FirstOrDefault(g => g.Id == group.Id);
        return authoredGroup?.IsApplicable(facts.Validation) ?? group.IsApplicable;
    }

    private static bool HasBlockingIssue(
        DefinitionFormFacts facts, DefinitionFormSectionGroup group, DefinitionPath[]? inputDiagnosticPaths)
    {
        foreach (DefinitionPath prefix in group.Paths)
            if (facts.NeedsCorrection(prefix)) return true;

        if (inputDiagnosticPaths is null) return false;
        foreach (DefinitionPath path in inputDiagnosticPaths)
            foreach (DefinitionPath prefix in group.Paths)
                if (prefix.IsPrefixOf(path)) return true;

        return false;
    }

    internal static Dictionary<string, SectionStatusProjection> Statuses(
        DefinitionFormModel form, DefinitionFormFacts facts, DefinitionFormSection[] enrichedSections)
    {
        var statuses = new Dictionary<string, SectionStatusProjection>(enrichedSections.Length, StringComparer.Ordinal);
        foreach (DefinitionFormSection section in enrichedSections)
        {
            SectionStatusProjection status = BuildSectionStatus(form, facts, section);
            statuses[section.Id] = status;
        }
        return statuses;
    }

    private static SectionStatusProjection BuildSectionStatus(
        DefinitionFormModel form,
        DefinitionFormFacts facts,
        DefinitionFormSection section)
    {
        DefinitionFormProgress progress = facts.SectionProgress.GetValueOrDefault(section.Id) ?? DefinitionFormProgress.Empty;
        DefinitionSection? authored = form.FindAuthoredSection(section.Id);
        bool? applicability = authored?.EvaluateApplicability(facts.Validation);
        bool isApplicable = applicability ?? true;
        (int activeCount, int suppliedOptional) = facts.SectionActivity.GetValueOrDefault(section.Id);
        bool unresolved = applicability is null || facts.HasUndecidedControllers(section);
        bool outsideScope = !isApplicable || (activeCount == 0 && authored?.ApplicableWhen is not null);
        SectionConfigurationStatus status = ConfigurationStatus(progress, outsideScope: outsideScope,
            unresolved: unresolved, suppliedOptional);
        SectionReviewCoverage coverage = form.GetSectionCoverage(section.Id, out bool hasNewlyRelevant);
        ReadOnlyCollection<string> hiddenTitles = HiddenTitles(form, facts, section, isApplicable);

        return new SectionStatusProjection
        {
            SectionId = section.Id,
            Title = section.Title,
            Progress = progress,
            ConfigurationStatus = status,
            Coverage = coverage,
            HasNewlyRelevantSettings = hasNewlyRelevant,
            IsApplicable = isApplicable,
            AvailableOptionalCount = hiddenTitles.Count,
            HiddenOptionalTitles = hiddenTitles,
            ActiveFieldCount = activeCount,
            SuppliedOptionalCount = suppliedOptional,
            Constraints = form.LocalizeConstraints(facts.SectionConstraints(section.Id))
        };
    }

    private static SectionConfigurationStatus ConfigurationStatus(
        DefinitionFormProgress progress, bool outsideScope, bool unresolved, int suppliedOptional)
    {
        if (progress.Invalid > 0) return SectionConfigurationStatus.Invalid;
        if (outsideScope) return SectionConfigurationStatus.OutsideSelectedScope;
        if (progress.Missing > progress.Deferred) return SectionConfigurationStatus.MissingRequired;
        if (unresolved) return SectionConfigurationStatus.UnresolvedApplicability;
        if (progress.Deferred > 0) return SectionConfigurationStatus.SecretDeferred;
        if ((progress.Required > 0 && progress.Ready == progress.Required) || suppliedOptional > 0)
            return SectionConfigurationStatus.RequiredComplete;
        return SectionConfigurationStatus.OptionalUnset;
    }

    private static ReadOnlyCollection<string> HiddenTitles(
        DefinitionFormModel form, DefinitionFormFacts facts, DefinitionFormSection section, bool isApplicable)
    {
        if (!facts.SectionActivePaths.TryGetValue(section.Id, out HashSet<DefinitionPath>? activePaths))
            return Array.AsReadOnly(Array.Empty<string>());

        bool continuous = form.EditorVisibility == DefinitionEditorVisibilityPolicy.Continuous;
        bool expanded = form.TryGetSectionExpansion(section.Id) != false;
        if (continuous && isApplicable && expanded && form.Visibility.AreContinuousPathsAlwaysVisible(section))
            return Array.AsReadOnly(Array.Empty<string>());

        List<(string PathKey, string Label)>? candidates = null;
        foreach (DefinitionPath path in activePaths)
        {
            bool visible = continuous
                ? isApplicable && form.IsContinuousActivePathVisible(path, expanded)
                : form.IsEditorVisible(path);
            if (!visible) AddHiddenTitle(form, path, ref candidates);
        }
        return DistinctTitles(candidates);
    }

    private static void AddHiddenTitle(
        DefinitionFormModel form, DefinitionPath path, ref List<(string PathKey, string Label)>? candidates)
    {
        string? label = form.GetEditorPresentation(path)?.DisplayLabel ??
            (path.Segments.Count > 0 ? path.Segments[^1] : null);
        if (!string.IsNullOrEmpty(label))
            (candidates ??= []).Add((path.ToString(), label));
    }

    private static ReadOnlyCollection<string> DistinctTitles(List<(string PathKey, string Label)>? candidates)
    {
        if (candidates is null) return Array.AsReadOnly(Array.Empty<string>());
        candidates.Sort(static (a, b) => StringComparer.Ordinal.Compare(x: a.PathKey, y: b.PathKey));
        var distinctTitles = new List<string>(candidates.Count);
        foreach (var (_, label) in candidates)
            if (!distinctTitles.Contains(label, StringComparer.Ordinal))
                distinctTitles.Add(label);
        return Array.AsReadOnly(distinctTitles.ToArray());
    }

    internal static WorkspaceProgressSummary Summarize(
        DefinitionFormFacts facts, Dictionary<string, SectionStatusProjection> statuses)
    {
        int activeSections = 0;
        int openedSections = 0;
        int reviewedSections = 0;
        foreach (SectionStatusProjection status in statuses.Values)
        {
            if (status.ConfigurationStatus == SectionConfigurationStatus.OutsideSelectedScope) continue;
            activeSections++;
            if (status.Coverage != SectionReviewCoverage.NotVisited) openedSections++;
            if (status.Coverage == SectionReviewCoverage.Reviewed) reviewedSections++;
        }

        return new WorkspaceProgressSummary
        {
            ReadyRequired = facts.Progress.Ready,
            TotalRequired = facts.Progress.Required,
            MissingRequired = facts.Progress.Missing,
            InvalidCount = facts.Progress.Invalid,
            DeferredSecretCount = facts.Progress.Deferred,
            ActiveSections = activeSections,
            OpenedSections = openedSections,
            ReviewedSections = reviewedSections,
            OptionalInvalidCount = facts.OptionalInvalidCount,
            OptionalMissing = facts.OptionalMissingCount
        };
    }
}
