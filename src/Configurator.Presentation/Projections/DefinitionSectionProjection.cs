namespace Configurator.Presentation.Projections;

/// <summary>Derives section and workspace totals solely from the captured inputs of a single revision.</summary>
internal static class DefinitionSectionProjection
{
    internal static SectionConfigurationStatus ConfigurationStatus(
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

    internal static WorkspaceProgressSummary Summarize(
        DefinitionFormProgress progress, IReadOnlyDictionary<string, SectionStatusProjection> statuses,
        int optionalInvalid, int optionalMissing)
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
            ReadyRequired = progress.Ready,
            TotalRequired = progress.Required,
            MissingRequired = progress.Missing,
            InvalidCount = progress.Invalid,
            DeferredSecretCount = progress.Deferred,
            ActiveSections = activeSections,
            OpenedSections = openedSections,
            ReviewedSections = reviewedSections,
            OptionalInvalidCount = optionalInvalid,
            OptionalMissing = optionalMissing
        };
    }
}
