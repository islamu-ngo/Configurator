namespace Configurator.Presentation;

/// <summary>Authoritative per-section configuration health ordered from highest-priority blocker downward.</summary>
public enum SectionConfigurationStatus
{
    Invalid,
    MissingRequired,
    UnresolvedApplicability,
    SecretDeferred,
    RequiredComplete,
    OptionalUnset,
    OutsideSelectedScope,
    PendingEvaluation
}

/// <summary>Transient per-section review coverage tracked separately from configuration status.</summary>
public enum SectionReviewCoverage
{
    NotVisited,
    Opened,
    Reviewed
}

/// <summary>Two-dimensional status, review coverage, and hidden-optional inventory for one definition section.</summary>
public sealed record SectionStatusProjection
{
    public required string SectionId { get; init; }
    public required string Title { get; init; }
    public required DefinitionFormProgress Progress { get; init; }
    public required SectionConfigurationStatus ConfigurationStatus { get; init; }
    public required SectionReviewCoverage Coverage { get; init; }
    public required bool HasNewlyRelevantSettings { get; init; }
    public required bool IsApplicable { get; init; }
    public required int AvailableOptionalCount { get; init; }
    public required IReadOnlyList<string> HiddenOptionalTitles { get; init; }
    public required int ActiveFieldCount { get; init; }
    public required int SuppliedOptionalCount { get; init; }
    public bool HasHiddenOptional => AvailableOptionalCount > 0;
    public IReadOnlyList<DefinitionConstraintNotice> Constraints { get; internal init; } = [];
}

/// <summary>Dual workspace progress denominators separating required work from section review coverage.</summary>
public sealed record WorkspaceProgressSummary
{
    public required int ReadyRequired { get; init; }
    public required int TotalRequired { get; init; }
    public required int MissingRequired { get; init; }
    public required int InvalidCount { get; init; }
    public required int DeferredSecretCount { get; init; }
    public required int ActiveSections { get; init; }
    public required int OpenedSections { get; init; }
    public required int ReviewedSections { get; init; }
    public required int OptionalInvalidCount { get; init; }
    public required int OptionalMissing { get; init; }
    public int? RequiredPercent => TotalRequired == 0 ? null : 100 * ReadyRequired / TotalRequired;
    public int TotalInvalidCount => InvalidCount;
    public int RequiredInvalidCount => Math.Max(val1: 0, val2: InvalidCount - OptionalInvalidCount);
    public bool HasBlockingErrors => InvalidCount > 0;
    public bool HasMissingNonDeferredRequired => MissingRequired > DeferredSecretCount;
    public bool IsReadyForCompleteDraft => InvalidCount == 0 && MissingRequired == 0;
    public bool IsReadyWithDeferredSecrets => InvalidCount == 0 && MissingRequired == DeferredSecretCount && DeferredSecretCount > 0;
    public bool IsReadyForExport => MissingRequired == 0 && DeferredSecretCount == 0 && TotalInvalidCount == 0;
}
