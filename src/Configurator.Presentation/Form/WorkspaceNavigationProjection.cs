namespace Configurator.Presentation;

using Configurator.Core.Definitions;

/// <summary>Resolved control-level target coordinates for an actionable validation or required-work item.</summary>
public sealed record WorkspaceActionableTarget
{
    public required string SectionId { get; init; }
    public required DefinitionPath DefinitionPath { get; init; }
    public required string FieldId { get; init; }
    public required DefinitionDiagnostic Diagnostic { get; init; }
    public required bool IsBlockingError { get; init; }
    public required bool CanEdit { get; init; }
}

/// <summary>Shared wizard/sections navigation projection and smart next-jump targets.</summary>
public sealed record WorkspaceNavigationProjection
{
    public required bool IsWizardNavigation { get; init; }
    public required string? CurrentSectionId { get; init; }
    public required int WizardStepIndex { get; init; }
    public required int WizardStepCount { get; init; }
    public required bool CanAdvanceWizardStep { get; init; }
    public required bool CanMoveBackWizardStep { get; init; }
    public required string? NextStepSectionId { get; init; }
    public required string? NextStepTitle { get; init; }
    public required string? PreviousStepSectionId { get; init; }
    public required string? PreviousStepTitle { get; init; }
    public required string? NextRequiredSectionId { get; init; }
    public required string? NextErrorSectionId { get; init; }
    public required string? NextUnvisitedSectionId { get; init; }
    public required IReadOnlyList<SectionStatusProjection> Steps { get; init; }

    internal static WorkspaceNavigationProjection Create(
        DefinitionFormExperience experience,
        IReadOnlyList<DefinitionFormSection> orderedSections,
        IReadOnlyDictionary<string, SectionStatusProjection> statuses,
        string? currentSectionId)
    {
        bool isWizard = string.Equals(a: experience.Navigation, b: "wizard", StringComparison.OrdinalIgnoreCase);
        var activeSteps = orderedSections
            .Select(section => statuses[section.Id])
            .Where(status => status.ConfigurationStatus != SectionConfigurationStatus.OutsideSelectedScope)
            .ToArray();
        if (activeSteps.Length == 0)
            activeSteps = orderedSections.Select(section => statuses[section.Id]).ToArray();

        int stepIndex = ResolveStep(activeSteps, currentSectionId);
        string? resolvedCurrentId = stepIndex >= 0 ? activeSteps[stepIndex].SectionId : currentSectionId;
        bool canBack = stepIndex > 0;
        bool canNext = stepIndex >= 0 && stepIndex + 1 < activeSteps.Length;
        string? prevId = canBack ? activeSteps[stepIndex - 1].SectionId : null;
        string? prevTitle = canBack ? activeSteps[stepIndex - 1].Title : null;
        string? nextId = canNext ? activeSteps[stepIndex + 1].SectionId : null;
        string? nextTitle = canNext ? activeSteps[stepIndex + 1].Title : null;

        string? nextError = FindCircular(activeSteps, stepIndex, status =>
            status.ConfigurationStatus == SectionConfigurationStatus.Invalid);
        string? nextRequired = FindCircular(activeSteps, stepIndex, status =>
            status.ConfigurationStatus is SectionConfigurationStatus.MissingRequired or SectionConfigurationStatus.SecretDeferred);
        string? nextUnvisited = FindCircular(activeSteps, stepIndex, status =>
            status.Coverage == SectionReviewCoverage.NotVisited);

        return new WorkspaceNavigationProjection
        {
            IsWizardNavigation = isWizard,
            CurrentSectionId = resolvedCurrentId,
            WizardStepIndex = stepIndex,
            WizardStepCount = activeSteps.Length,
            CanAdvanceWizardStep = canNext,
            CanMoveBackWizardStep = canBack,
            NextStepSectionId = nextId,
            NextStepTitle = nextTitle,
            PreviousStepSectionId = prevId,
            PreviousStepTitle = prevTitle,
            NextRequiredSectionId = nextRequired,
            NextErrorSectionId = nextError,
            NextUnvisitedSectionId = nextUnvisited,
            Steps = Array.AsReadOnly(activeSteps)
        };
    }

    private static int ResolveStep(SectionStatusProjection[] activeSteps, string? currentSectionId)
    {
        if (activeSteps.Length == 0) return -1;
        if (currentSectionId is null) return 0;
        int index = Array.FindIndex(activeSteps, step => string.Equals(a: step.SectionId, b: currentSectionId, StringComparison.Ordinal));
        return index < 0 ? 0 : index;
    }

    private static string? FindCircular(
        SectionStatusProjection[] steps,
        int currentIndex,
        Func<SectionStatusProjection, bool> predicate)
    {
        if (steps.Length == 0) return null;
        int start = currentIndex >= 0 ? currentIndex + 1 : 0;
        for (int offset = 0; offset < steps.Length; offset++)
        {
            SectionStatusProjection candidate = steps[(start + offset) % steps.Length];
            if (predicate(candidate)) return candidate.SectionId;
        }
        return null;
    }
}
