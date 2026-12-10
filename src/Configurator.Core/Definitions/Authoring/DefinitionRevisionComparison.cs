namespace Configurator.Core.Definitions.Authoring;

using System.Globalization;
using System.Text.Json;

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
    private static readonly string[] ConstraintKeywords =
    [
        "enum", "const", "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf",
        "minLength", "maxLength", "minItems", "maxItems", "minProperties", "maxProperties", "uniqueItems", "format"
    ];

    private static readonly string[] ExtensionConstraintKeywords =
    [
        "notBlank", "uniqueBy"
    ];

    private static readonly string[] DisplayKeywords =
    [
        "title", "description", "examples", "readOnly", "deprecated"
    ];

    private static readonly string[] ExtensionDisplayKeywords =
    [
        "detail", "guidance", "choices", "units", "propertyOrder", "order", "placeholder", "defaultText",
        "deprecationMessage", "widget", "rows", "syntax", "booleanLabels", "itemTitlePointer", "displayRawKey"
    ];

    private static readonly string[] ExtensionValueKeywords =
    [
        "initialValue", "suggestedValue", "suggestedFrom"
    ];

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

        CompareNodes(
            baseline: baseline.Preparation.Configuration,
            candidate: candidate.Preparation.Configuration,
            "/configuration",
            baselineInherited: FieldSensitivity.Public,
            candidateInherited: FieldSensitivity.Public,
            changes,
            cancellationToken);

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

    private static void CompareNodes(
        DefinitionNode baseline,
        DefinitionNode candidate,
        string path,
        FieldSensitivity baselineInherited,
        FieldSensitivity candidateInherited,
        List<DefinitionRevisionChange> changes,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        FieldSensitivity baselineSensitivity = EffectiveSensitivity(baseline, baselineInherited);
        FieldSensitivity candidateSensitivity = EffectiveSensitivity(candidate, candidateInherited);

        if (baseline.Type != candidate.Type || baseline.IsNullable != candidate.IsNullable)
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.TypeChanged,
                Path: path,
                Detail: "modified"));

        if (baselineSensitivity != candidateSensitivity)
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.SensitivityChanged,
                Path: path,
                Detail: SensitivityName(baselineSensitivity) + "->" + SensitivityName(candidateSensitivity)));

        ComparePresenceProperty(
            baseline: ExtensionMember(baseline.Keywords, "applicableWhen"),
            candidate: ExtensionMember(candidate.Keywords, "applicableWhen"),
            category: DefinitionRevisionChangeCategory.ActivationChanged,
            path: path,
            changes);

        ComparePresenceProperty(
            baseline: ExtensionMember(baseline.Keywords, "requiredWhen"),
            candidate: ExtensionMember(candidate.Keywords, "requiredWhen"),
            category: DefinitionRevisionChangeCategory.RequirednessChanged,
            path: path,
            changes);

        if (!OptionalElementEquals(left: Property(baseline.Keywords, "if"), right: Property(candidate.Keywords, "if"))
            || !OptionalElementEquals(left: Property(baseline.Keywords, "then"), right: Property(candidate.Keywords, "then"))
            || !OptionalElementEquals(left: Property(baseline.Keywords, "else"), right: Property(candidate.Keywords, "else"))
            || !OptionalElementEquals(left: Property(baseline.Keywords, "dependentRequired"), right: Property(candidate.Keywords, "dependentRequired")))
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.RequirednessChanged,
                Path: path,
                Detail: "modified"));
        }

        if (HasConstraintDifference(baseline: baseline.Keywords, candidate: candidate.Keywords)
            || !OptionalElementEquals(left: ExtensionMember(baseline.Keywords, "constraints"),
                right: ExtensionMember(candidate.Keywords, "constraints")))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.ConstraintChanged,
                Path: path,
                Detail: "modified"));

        if (HasInitialValueDifference(baseline: baseline.Keywords, candidate: candidate.Keywords))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.InitialValueChanged,
                Path: path,
                Detail: "modified"));

        CompareSecretPolicy(baseline: baseline.Keywords, candidate: candidate.Keywords, path, changes);

        if (HasDisplayDifference(baseline: baseline.Keywords, candidate: candidate.Keywords))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.DisplayOnly,
                Category: DefinitionRevisionChangeCategory.DisplayTextChanged,
                Path: path,
                Detail: "modified"));

        // Compare declared properties by exact key only (never guess renames).
        var propertyNames = new SortedSet<string>(baseline.Properties.Keys, StringComparer.Ordinal);
        foreach (string name in candidate.Properties.Keys)
            propertyNames.Add(name);

        foreach (string name in propertyNames)
        {
            string childPath = path + "/properties/" + Escape(name);
            bool inBase = baseline.Properties.TryGetValue(name, out DefinitionNode? baseChild);
            bool inCand = candidate.Properties.TryGetValue(name, out DefinitionNode? candChild);
            if (!inBase)
            {
                changes.Add(new DefinitionRevisionChange(
                    DefinitionRevisionImpactKind.Behavioral,
                    Category: DefinitionRevisionChangeCategory.FieldAdded,
                    Path: childPath,
                    Detail: "added"));
                continue;
            }

            if (!inCand)
            {
                changes.Add(new DefinitionRevisionChange(
                    DefinitionRevisionImpactKind.Behavioral,
                    Category: DefinitionRevisionChangeCategory.FieldRemoved,
                    Path: childPath,
                    Detail: "removed"));
                continue;
            }

            bool baseRequired = baseline.RequiredSet.Contains(name);
            bool candRequired = candidate.RequiredSet.Contains(name);
            if (baseRequired != candRequired)
                changes.Add(new DefinitionRevisionChange(
                    DefinitionRevisionImpactKind.Behavioral,
                    Category: DefinitionRevisionChangeCategory.RequirednessChanged,
                    Path: childPath,
                    Detail: candRequired ? "added" : "removed"));

            CompareNodes(baseChild!, candChild!, childPath, baselineInherited: baselineSensitivity, candidateInherited: candidateSensitivity, changes, cancellationToken);
        }

        // Compare array items
        if (baseline.Items is not null && candidate.Items is not null)
        {
            CompareNodes(baseline: baseline.Items, candidate: candidate.Items, path + "/items", baselineInherited: baselineSensitivity, candidateInherited: candidateSensitivity, changes, cancellationToken);
        }
        else if (baseline.Items is not null || candidate.Items is not null)
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.ConstraintChanged,
                Path: path + "/items",
                Detail: candidate.Items is not null ? "added" : "removed"));
        }

        // Compare typed map additionalProperties
        if (baseline.AdditionalProperties is not null && candidate.AdditionalProperties is not null)
        {
            CompareNodes(baseline: baseline.AdditionalProperties, candidate: candidate.AdditionalProperties, path + "/additionalProperties",
                baselineInherited: baselineSensitivity, candidateInherited: candidateSensitivity, changes, cancellationToken);
        }
        else if (baseline.AdditionalProperties is not null || candidate.AdditionalProperties is not null)
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.ConstraintChanged,
                Path: path + "/additionalProperties",
                Detail: candidate.AdditionalProperties is not null ? "added" : "removed"));
        }

        // Compare discriminated oneOf branches
        if (baseline.Variants.Count > 0 || candidate.Variants.Count > 0)
        {
            int shared = Math.Min(val1: baseline.Variants.Count, val2: candidate.Variants.Count);
            if (baseline.Variants.Count != candidate.Variants.Count
                || !string.Equals(a: baseline.Discriminator, b: candidate.Discriminator, StringComparison.Ordinal))
            {
                changes.Add(new DefinitionRevisionChange(
                    DefinitionRevisionImpactKind.Behavioral,
                    Category: DefinitionRevisionChangeCategory.ConstraintChanged,
                    Path: path + "/oneOf",
                    Detail: "modified"));
            }

            for (int index = 0; index < shared; index++)
            {
                CompareNodes(
                    baseline: baseline.Variants[index],
                    candidate: candidate.Variants[index],
                    path + "/oneOf/" + index.ToString(CultureInfo.InvariantCulture),
                    baselineInherited: baselineSensitivity,
                    candidateInherited: candidateSensitivity,
                    changes,
                    cancellationToken);
            }
        }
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

            if (!string.Equals(a: baseArtifact!.FileName, b: candArtifact!.FileName, StringComparison.Ordinal)
                || baseArtifact.Format != candArtifact.Format
                || baseArtifact.ApplySemantics != candArtifact.ApplySemantics
                || baseArtifact.Restart != candArtifact.Restart
                || baseArtifact.EnvironmentDialect != candArtifact.EnvironmentDialect
                || !string.Equals(a: baseArtifact.Surface, b: candArtifact.Surface, StringComparison.Ordinal)
                || !baseArtifact.ConsumerIds.SequenceEqual(candArtifact.ConsumerIds, StringComparer.Ordinal)
                || !JsonElement.DeepEquals(element1: baseArtifact.Projection, element2: candArtifact.Projection))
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
    }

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

    private static void CompareSecretPolicy(
        JsonElement baseline,
        JsonElement candidate,
        string path,
        List<DefinitionRevisionChange> changes)
    {
        JsonElement? baseSecret = ExtensionMember(baseline, "secret");
        JsonElement? candSecret = ExtensionMember(candidate, "secret");
        JsonElement? baseWriteOnly = Property(baseline, "writeOnly");
        JsonElement? candWriteOnly = Property(candidate, "writeOnly");

        if (!OptionalElementEquals(left: baseSecret, right: candSecret))
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.SecretPolicyChanged,
                Path: path,
                Detail: TransitionDetail(baseline: baseSecret, candidate: candSecret)));
        }
        else if (!OptionalElementEquals(left: baseWriteOnly, right: candWriteOnly))
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.SecretPolicyChanged,
                Path: path,
                Detail: TransitionDetail(baseline: baseWriteOnly, candidate: candWriteOnly)));
        }
    }

    private static void ComparePresenceProperty(
        JsonElement? baseline,
        JsonElement? candidate,
        string category,
        string path,
        List<DefinitionRevisionChange> changes)
    {
        if (OptionalElementEquals(left: baseline, right: candidate)) return;
        changes.Add(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: category,
            Path: path,
            Detail: TransitionDetail(baseline: baseline, candidate: candidate)));
    }

    private static bool HasConstraintDifference(JsonElement baseline, JsonElement candidate)
    {
        foreach (string keyword in ConstraintKeywords)
            if (!OptionalElementEquals(left: Property(baseline, keyword), right: Property(candidate, keyword)))
                return true;
        foreach (string keyword in ExtensionConstraintKeywords)
            if (!OptionalElementEquals(left: ExtensionMember(baseline, keyword), right: ExtensionMember(candidate, keyword)))
                return true;
        return false;
    }

    private static bool HasInitialValueDifference(JsonElement baseline, JsonElement candidate)
    {
        if (!OptionalElementEquals(left: Property(baseline, "default"), right: Property(candidate, "default")))
            return true;
        foreach (string keyword in ExtensionValueKeywords)
            if (!OptionalElementEquals(left: ExtensionMember(baseline, keyword), right: ExtensionMember(candidate, keyword)))
                return true;
        return false;
    }

    private static bool HasDisplayDifference(JsonElement baseline, JsonElement candidate)
    {
        foreach (string keyword in DisplayKeywords)
            if (!OptionalElementEquals(left: Property(baseline, keyword), right: Property(candidate, keyword)))
                return true;
        foreach (string keyword in ExtensionDisplayKeywords)
            if (!OptionalElementEquals(left: ExtensionMember(baseline, keyword), right: ExtensionMember(candidate, keyword)))
                return true;
        return false;
    }

    private static FieldSensitivity EffectiveSensitivity(DefinitionNode node, FieldSensitivity inherited) =>
        DefinitionSensitivityPolicy.MostRestrictive(left: inherited, right: DefinitionSensitivityPolicy.SensitivityOf(node));

    private static string SensitivityName(FieldSensitivity sensitivity) => sensitivity switch
    {
        FieldSensitivity.Public => "public",
        FieldSensitivity.Sensitive => "sensitive",
        FieldSensitivity.Secret => "secret",
        _ => "sensitive"
    };

    private static string TransitionDetail(JsonElement? baseline, JsonElement? candidate) =>
        (baseline.HasValue, candidate.HasValue) switch
        {
            (false, true) => "added",
            (true, false) => "removed",
            _ => "modified"
        };

    private static JsonElement? Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : null;

    private static JsonElement? ExtensionMember(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty("x-configurator", out JsonElement extension)
        && extension.ValueKind == JsonValueKind.Object
        && extension.TryGetProperty(name, out JsonElement value)
            ? value
            : null;

    private static bool OptionalElementEquals(JsonElement? left, JsonElement? right) =>
        (left, right) switch
        {
            (null, null) => true,
            (JsonElement a, JsonElement b) => JsonElement.DeepEquals(element1: a, element2: b),
            _ => false
        };

    private static string Escape(string segment) =>
        segment.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);
}
