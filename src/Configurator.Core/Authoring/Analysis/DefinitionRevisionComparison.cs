namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json;
using static DefinitionRevisionKeywords;

public enum DefinitionRevisionImpactKind
{
    Behavioral,
    DisplayOnly
}

public static class DefinitionRevisionChangeCategory
{
    public const string FieldAdded = "field-added";
    public const string FieldRemoved = "field-removed";
    public const string TypeChanged = "type-changed";
    public const string SensitivityChanged = "sensitivity-changed";
    public const string RequirednessChanged = "requiredness-changed";
    public const string ActivationChanged = "activation-changed";
    public const string ConstraintChanged = "constraint-changed";
    public const string InitialValueChanged = "initial-value-changed";
    public const string SecretPolicyChanged = "secret-policy-changed";
    public const string OutputAdded = "output-added";
    public const string OutputRemoved = "output-removed";
    public const string OutputMappingChanged = "output-mapping-changed";
    public const string DeploymentChanged = "deployment-changed";
    public const string CapabilityChanged = "capability-changed";
    public const string DisplayTextChanged = "display-text-changed";
    public const string PresentationChanged = "presentation-changed";
    public const string LocalizationChanged = "localization-changed";
    public const string AnnotationsChanged = "annotations-changed";
}

/// <summary>One value-free semantic difference between two admitted definitions.</summary>
public sealed record DefinitionRevisionChange(
    DefinitionRevisionImpactKind Impact,
    string Category,
    string Path,
    string? Detail = null);

public sealed class DefinitionRevisionComparisonReport
{
    internal DefinitionRevisionComparisonReport(
        Definition baseline,
        Definition candidate,
        IReadOnlyList<DefinitionRevisionChange> changes)
    {
        BaselineFamilyId = baseline.FamilyId;
        BaselineRevision = baseline.Revision;
        BaselineDigest = baseline.Digest.Value;
        CandidateFamilyId = candidate.FamilyId;
        CandidateRevision = candidate.Revision;
        CandidateDigest = candidate.Digest.Value;
        SameFamily = baseline.FamilyId == candidate.FamilyId;
        CanonicalIdentical = baseline.Digest == candidate.Digest;
        Changes = changes;
        HasBehavioralChanges = changes.Any(static change => change.Impact == DefinitionRevisionImpactKind.Behavioral);
        HasDisplayOnlyChanges = changes.Any(static change => change.Impact == DefinitionRevisionImpactKind.DisplayOnly);
    }

    public Guid BaselineFamilyId { get; }
    public long BaselineRevision { get; }
    public string BaselineDigest { get; }
    public Guid CandidateFamilyId { get; }
    public long CandidateRevision { get; }
    public string CandidateDigest { get; }
    public bool SameFamily { get; }
    public bool CanonicalIdentical { get; }
    public bool HasBehavioralChanges { get; }
    public bool HasDisplayOnlyChanges { get; }
    public IReadOnlyList<DefinitionRevisionChange> Changes { get; }
}

/// <summary>
/// Compares two admitted definitions by exact logical field and artifact identities, separating behavioral
/// contract impacts from display-only edits without guessing renames or reading answers.
/// </summary>
public static class DefinitionRevisionComparison
{
    public static DefinitionRevisionComparisonReport Compare(
        Definition baseline,
        Definition candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(candidate);
        cancellationToken.ThrowIfCancellationRequested();

        if (baseline.Digest == candidate.Digest)
            return new DefinitionRevisionComparisonReport(baseline: baseline, candidate: candidate, Array.Empty<DefinitionRevisionChange>());

        var changes = new List<DefinitionRevisionChange>();

        var tree = new DefinitionRevisionTreeComparison(changes, cancellationToken);
        tree.Compare(baseline: baseline.Preparation.Configuration, candidate: candidate.Preparation.Configuration);
        CompareArtifacts(baseline: baseline, candidate: candidate, changes, cancellationToken);
        CompareRootDocuments(baseline: baseline.Document, candidate: candidate.Document, changes);

        changes.Sort(static (left, right) =>
        {
            int impact = left.Impact.CompareTo(right.Impact);
            if (impact != 0) return impact;
            int path = StringComparer.Ordinal.Compare(x: left.Path, y: right.Path);
            if (path != 0) return path;
            int category = StringComparer.Ordinal.Compare(x: left.Category, y: right.Category);
            return category != 0 ? category : StringComparer.Ordinal.Compare(x: left.Detail, y: right.Detail);
        });

        return new DefinitionRevisionComparisonReport(baseline: baseline, candidate: candidate, changes.AsReadOnly());
    }

    private static void CompareArtifacts(
        Definition baseline,
        Definition candidate,
        List<DefinitionRevisionChange> changes,
        CancellationToken cancellationToken)
    {
        var baseMap = new Dictionary<string, ArtifactDefinition>(StringComparer.Ordinal);
        foreach (ArtifactDefinition item in baseline.Preparation.Artifacts) baseMap[item.Id] = item;

        var candMap = new Dictionary<string, ArtifactDefinition>(StringComparer.Ordinal);
        foreach (ArtifactDefinition item in candidate.Preparation.Artifacts) candMap[item.Id] = item;

        var ids = new SortedSet<string>(baseMap.Keys, StringComparer.Ordinal);
        foreach (string id in candMap.Keys) ids.Add(id);

        foreach (string id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = "/artifacts/" + Escape(id);
            bool inBase = baseMap.TryGetValue(id, out ArtifactDefinition? baseArtifact);
            bool inCand = candMap.TryGetValue(id, out ArtifactDefinition? candArtifact);

            if (!inBase)
            {
                changes.Add(new DefinitionRevisionChange(
                    DefinitionRevisionImpactKind.Behavioral,
                    Category: DefinitionRevisionChangeCategory.OutputAdded,
                    Path: path,
                    Detail: "added"));
                continue;
            }

            if (!inCand)
            {
                changes.Add(new DefinitionRevisionChange(
                    DefinitionRevisionImpactKind.Behavioral,
                    Category: DefinitionRevisionChangeCategory.OutputRemoved,
                    Path: path,
                    Detail: "removed"));
                continue;
            }

            CompareArtifact(baseArtifact: baseArtifact!, candArtifact: candArtifact!, path, changes);
        }
    }

    private static void CompareArtifact(
        ArtifactDefinition baseArtifact, ArtifactDefinition candArtifact, string path, List<DefinitionRevisionChange> changes)
    {
        if (MappingChanged(baseArtifact: baseArtifact, candArtifact: candArtifact))
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.OutputMappingChanged,
                Path: path,
                Detail: "modified"));
        }

        if (!string.Equals(a: baseArtifact.Title, b: candArtifact.Title, StringComparison.Ordinal)
            || !string.Equals(a: baseArtifact.Description, b: candArtifact.Description, StringComparison.Ordinal))
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.DisplayOnly,
                Category: DefinitionRevisionChangeCategory.DisplayTextChanged,
                Path: path,
                Detail: "modified"));
        }
    }

    private static bool MappingChanged(ArtifactDefinition baseArtifact, ArtifactDefinition candArtifact) =>
        !string.Equals(a: baseArtifact.FileName, b: candArtifact.FileName, StringComparison.Ordinal)
            || baseArtifact.Format != candArtifact.Format
            || baseArtifact.ApplySemantics != candArtifact.ApplySemantics
            || baseArtifact.Restart != candArtifact.Restart
            || baseArtifact.EnvironmentDialect != candArtifact.EnvironmentDialect
            || !string.Equals(a: baseArtifact.Surface, b: candArtifact.Surface, StringComparison.Ordinal)
            || !baseArtifact.ConsumerIds.SequenceEqual(candArtifact.ConsumerIds, StringComparer.Ordinal)
            || !JsonElement.DeepEquals(element1: baseArtifact.Projection, element2: candArtifact.Projection);

    private static void CompareRootDocuments(
        JsonElement baseline,
        JsonElement candidate,
        List<DefinitionRevisionChange> changes)
    {
        if (!OptionalElementEquals(left: Property(baseline, "deployment"), right: Property(candidate, "deployment")))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.DeploymentChanged,
                Path: "/deployment",
                Detail: TransitionDetail(baseline: Property(baseline, "deployment"), candidate: Property(candidate, "deployment"))));

        foreach (string member in new[] { "requiredCapabilities", "applicationVersions", "entryPoints" })
        {
            if (!OptionalElementEquals(left: Property(baseline, member), right: Property(candidate, member)))
                changes.Add(new DefinitionRevisionChange(
                    DefinitionRevisionImpactKind.Behavioral,
                    Category: DefinitionRevisionChangeCategory.CapabilityChanged,
                    Path: "/" + member,
                    Detail: "modified"));
        }

        CompareDisplayMetadata(baseline: baseline, candidate: candidate, changes);
    }

    private static void CompareDisplayMetadata(
        JsonElement baseline, JsonElement candidate, List<DefinitionRevisionChange> changes)
    {
        if (!OptionalElementEquals(left: Property(baseline, "project"), right: Property(candidate, "project")))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.DisplayOnly,
                Category: DefinitionRevisionChangeCategory.DisplayTextChanged,
                Path: "/project",
                Detail: "modified"));

        if (!OptionalElementEquals(left: Property(baseline, "presentation"), right: Property(candidate, "presentation")))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.DisplayOnly,
                Category: DefinitionRevisionChangeCategory.PresentationChanged,
                Path: "/presentation",
                Detail: TransitionDetail(baseline: Property(baseline, "presentation"), candidate: Property(candidate, "presentation"))));

        if (!OptionalElementEquals(left: Property(baseline, "locales"), right: Property(candidate, "locales"))
            || !OptionalElementEquals(left: Property(baseline, "localization"), right: Property(candidate, "localization")))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.DisplayOnly,
                Category: DefinitionRevisionChangeCategory.LocalizationChanged,
                Path: "/localization",
                Detail: TransitionDetail(baseline: Property(baseline, "localization"), candidate: Property(candidate, "localization"))));

        if (!OptionalElementEquals(left: Property(baseline, "annotations"), right: Property(candidate, "annotations")))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.DisplayOnly,
                Category: DefinitionRevisionChangeCategory.AnnotationsChanged,
                Path: "/annotations",
                Detail: TransitionDetail(baseline: Property(baseline, "annotations"), candidate: Property(candidate, "annotations"))));
    }
}
