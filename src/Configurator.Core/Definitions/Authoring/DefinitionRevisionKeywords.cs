namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json;

internal static class DefinitionRevisionKeywords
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

    internal static void Compare(
        JsonElement baseline, JsonElement candidate, string path, List<DefinitionRevisionChange> changes)
    {
        CompareConditions(baseline: baseline, candidate: candidate, path, changes);
        if (HasConstraintDifference(baseline: baseline, candidate: candidate)
            || !OptionalElementEquals(left: ExtensionMember(baseline, "constraints"),
                right: ExtensionMember(candidate, "constraints")))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.ConstraintChanged,
                Path: path,
                Detail: "modified"));

        if (HasInitialValueDifference(baseline: baseline, candidate: candidate))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.InitialValueChanged,
                Path: path,
                Detail: "modified"));

        CompareSecretPolicy(baseline: baseline, candidate: candidate, path, changes);

        if (HasDisplayDifference(baseline: baseline, candidate: candidate))
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.DisplayOnly,
                Category: DefinitionRevisionChangeCategory.DisplayTextChanged,
                Path: path,
                Detail: "modified"));
    }

    private static void CompareConditions(
        JsonElement baseline, JsonElement candidate, string path, List<DefinitionRevisionChange> changes)
    {
        ComparePresenceProperty(
            baseline: ExtensionMember(baseline, "applicableWhen"),
            candidate: ExtensionMember(candidate, "applicableWhen"),
            category: DefinitionRevisionChangeCategory.ActivationChanged,
            path: path,
            changes);

        ComparePresenceProperty(
            baseline: ExtensionMember(baseline, "requiredWhen"),
            candidate: ExtensionMember(candidate, "requiredWhen"),
            category: DefinitionRevisionChangeCategory.RequirednessChanged,
            path: path,
            changes);

        if (!OptionalElementEquals(left: Property(baseline, "if"), right: Property(candidate, "if"))
            || !OptionalElementEquals(left: Property(baseline, "then"), right: Property(candidate, "then"))
            || !OptionalElementEquals(left: Property(baseline, "else"), right: Property(candidate, "else"))
            || !OptionalElementEquals(left: Property(baseline, "dependentRequired"), right: Property(candidate, "dependentRequired")))
        {
            changes.Add(new DefinitionRevisionChange(
                DefinitionRevisionImpactKind.Behavioral,
                Category: DefinitionRevisionChangeCategory.RequirednessChanged,
                Path: path,
                Detail: "modified"));
        }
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

    internal static string TransitionDetail(JsonElement? baseline, JsonElement? candidate) =>
        (baseline.HasValue, candidate.HasValue) switch
        {
            (false, true) => "added",
            (true, false) => "removed",
            _ => "modified"
        };

    internal static JsonElement? Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : null;

    private static JsonElement? ExtensionMember(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty("x-configurator", out JsonElement extension)
        && extension.ValueKind == JsonValueKind.Object
        && extension.TryGetProperty(name, out JsonElement value)
            ? value
            : null;

    internal static bool OptionalElementEquals(JsonElement? left, JsonElement? right) =>
        (left, right) switch
        {
            (null, null) => true,
            (JsonElement a, JsonElement b) => JsonElement.DeepEquals(element1: a, element2: b),
            _ => false
        };

    internal static string Escape(string segment) =>
        segment.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);
}
