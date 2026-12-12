namespace Configurator.Core.Definitions.Authoring;

using System.Globalization;

internal sealed class DefinitionRevisionTreeComparison(
    List<DefinitionRevisionChange> changes, CancellationToken cancellationToken)
{
    private readonly record struct SensitivityPair(FieldSensitivity Baseline, FieldSensitivity Candidate);

    internal void Compare(DefinitionNode baseline, DefinitionNode candidate) =>
        CompareNodes(baseline: baseline, candidate: candidate, "/configuration",
            new(Baseline: FieldSensitivity.Public, Candidate: FieldSensitivity.Public));

    private void CompareNodes(DefinitionNode baseline, DefinitionNode candidate, string path, SensitivityPair inherited)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sensitivity = new SensitivityPair(
            Baseline: EffectiveSensitivity(baseline, inherited.Baseline),
            Candidate: EffectiveSensitivity(candidate, inherited.Candidate));

        if (baseline.Type != candidate.Type || baseline.IsNullable != candidate.IsNullable)
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.TypeChanged,
                Path: path,
                Detail: "modified"));

        if (sensitivity.Baseline != sensitivity.Candidate)
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.SensitivityChanged,
                Path: path,
                Detail: SensitivityName(sensitivity.Baseline) + "->" + SensitivityName(sensitivity.Candidate)));

        DefinitionRevisionKeywords.Compare(baseline: baseline.Keywords, candidate: candidate.Keywords, path, changes);
        CompareProperties(baseline: baseline, candidate: candidate, path, sensitivity);
        CompareChild(baseline: baseline.Items, candidate: candidate.Items, path + "/items", sensitivity);
        CompareChild(baseline: baseline.AdditionalProperties, candidate: candidate.AdditionalProperties,
            path + "/additionalProperties", sensitivity);
        CompareVariants(baseline: baseline, candidate: candidate, path, sensitivity);
    }

    private void CompareProperties(DefinitionNode baseline, DefinitionNode candidate, string path, SensitivityPair sensitivity)
    {
        // Compare declared properties by exact key only (never guess renames).
        var propertyNames = new SortedSet<string>(baseline.Properties.Keys, StringComparer.Ordinal);
        foreach (string name in candidate.Properties.Keys)
            propertyNames.Add(name);

        foreach (string name in propertyNames)
        {
            string childPath = path + "/properties/" + DefinitionRevisionKeywords.Escape(name);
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

            CompareNodes(baseline: baseChild!, candidate: candChild!, childPath, sensitivity);
        }
    }

    private void CompareChild(DefinitionNode? baseline, DefinitionNode? candidate, string path, SensitivityPair sensitivity)
    {
        if (baseline is not null && candidate is not null)
        {
            CompareNodes(baseline: baseline, candidate: candidate, path, sensitivity);
        }
        else if (baseline is not null || candidate is not null)
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.ConstraintChanged,
                Path: path,
                Detail: candidate is not null ? "added" : "removed"));
        }
    }

    private void CompareVariants(DefinitionNode baseline, DefinitionNode candidate, string path, SensitivityPair sensitivity)
    {
        if (baseline.Variants.Count == 0 && candidate.Variants.Count == 0) return;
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
                sensitivity);
        }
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
}
