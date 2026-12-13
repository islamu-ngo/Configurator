namespace Configurator.Presentation.Queries;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;
using Configurator.Presentation.Projections;

/// <summary>Reads one revision while the form owns its gate. Only captured display facts leave this query.</summary>
internal static class DefinitionProjectionQueries
{
    internal static DefinitionFormProjection? Navigate(
        DefinitionFormModel form, DefinitionFormProjection? current, string openedSectionId)
    {
        if (current is null) return null;
        SectionReviewCoverage coverage = form.GetSectionCoverage(openedSectionId, out bool newlyRelevant);
        DefinitionFormExperience experience = form.Experiences.Single(item => item.Id == form.SelectedExperienceId);
        DefinitionDiagnostic? diagnostic = form.Facts.GetNextActionableDiagnostic(form, form.CurrentSectionId);
        return current.WithNavigation(openedSectionId, coverage, newlyRelevant, experience, form.CurrentSectionId,
            diagnostic, diagnostic is null ? null : form.Facts.ResolveActionableTarget(form, diagnostic));
    }

    internal static DefinitionFormProjection Create(DefinitionFormModel form)
    {
        DefinitionFormFacts facts = form.Facts;
        DefinitionFormSection[] enrichedSections = DefinitionSectionQueries.Create(form, facts);
        var statuses = DefinitionSectionQueries.Statuses(form, facts, enrichedSections);
        var readOnlyStatuses = new ReadOnlyDictionary<string, SectionStatusProjection>(statuses);
        WorkspaceProgressSummary progressSummary = DefinitionSectionProjection.Summarize(facts.Progress, statuses,
            optionalInvalid: facts.OptionalInvalidCount, optionalMissing: facts.OptionalMissingCount);

        DefinitionFormExperience activeExperience = form.Experiences.Single(item => item.Id == form.SelectedExperienceId);
        WorkspaceNavigationProjection navigation = WorkspaceNavigationProjection.Create(
            activeExperience, enrichedSections, readOnlyStatuses, form.CurrentSectionId);
        IReadOnlyList<ArtifactDefinition> eligibleArtifacts = form.EligibleArtifacts;
        WorkspaceContextProjection? contextSummary = WorkspaceContextProjection.Create(form.Definition, form.Locale,
            facts.Validation.ConfigurationContext, eligibleArtifacts);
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
