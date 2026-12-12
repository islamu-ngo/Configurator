namespace Configurator.Presentation;

using System.Globalization;
using System.Resources;
using Configurator.Core.Definitions;

/// <summary>Resolves provider guidance against the explicit workspace locale without changing process culture.</summary>
public static class PresentationStrings
{
    public static string LocalDisclosure(Core.Definitions.Authoring.EnvSchemaLocalOrigin origin, string locale)
    {
        ArgumentNullException.ThrowIfNull(origin);
        string dialect = origin.Dialect == Core.Dotenv.EnvironmentDestinationDialect.Compose ? "compose" : "docker-run";
        return Format(key: "LocalEnvDisclosure", locale: locale, "\u2068" + dialect + "\u2069", origin.UninitializedManualInputs);
    }
    private static readonly ResourceManager English = new("Configurator.Presentation.Resources.PresentationStrings", typeof(PresentationStrings).Assembly);
    private static readonly ResourceManager Arabic = new("Configurator.Presentation.Resources.PresentationStrings.ar", typeof(PresentationStrings).Assembly);

    public static CultureInfo Culture(string locale)
    {
        try { return CultureInfo.GetCultureInfo(locale); }
        catch (CultureNotFoundException) { return CultureInfo.GetCultureInfo("en"); }
    }

    public static string Get(string key, string locale)
    {
        ArgumentNullException.ThrowIfNull(key);
        ResourceManager resource = Culture(locale).TwoLetterISOLanguageName == "ar" ? Arabic : English;
        return resource.GetString(key, CultureInfo.InvariantCulture)
            ?? English.GetString(key, CultureInfo.InvariantCulture)
            ?? throw new MissingManifestResourceException($"Missing presentation resource: {key}");
    }

    public static string Format(string key, string locale, params object[] arguments) =>
        string.Format(Culture(locale), Get(key: key, locale: locale), arguments);

    public static string Diagnostic(string code, string locale) => Get(key: code switch
    {
        "value-required" => "ValueRequired",
        "value-type-invalid" or "input-type-invalid" => "ValueTypeInvalid",
        "value-duplicate" => "ValueDuplicate",
        "value-invalid" or "value-constraint-invalid" => "ValueConstraintInvalid",
        "answer-budget-exceeded" => "AnswerBudgetExceeded",
        "draft-dependency-unresolved" => "DraftDependencyUnresolved",
        "artifact-omitted" => "ArtifactOmitted",
        "secret-hash-format-invalid" => "SecretHashFormatInvalid",
        "secret-cost-out-of-range" => "SecretCostOutOfRange",
        "secret-profile-unavailable" => "SecretProfileUnavailable",
        "secret-input-invalid" => "SecretInputInvalid",
        "secret-input-limit" => "SecretInputLimit",
        "secret-encoding-invalid" => "SecretEncodingInvalid",
        "secret-cancelled" => "SecretCancelled",
        "secret-stale" => "SecretStale",
        "secret-busy" => "SecretBusy",
        "secret-operation-unavailable" or "secret-generation-unavailable" => "SecretOperationUnavailable",
        "secret-options-out-of-bounds" => "SecretOptionsOutOfBounds",
        "secret-generation-policy-invalid" => "SecretGenerationPolicyInvalid",
        "secret-generation-entropy-insufficient" => "SecretGenerationEntropyInsufficient",
        "secret-generated-value-invalid" => "SecretGeneratedValueInvalid",
        _ => "ValueConstraintInvalid"
    }, locale: locale);

    public static string OutputStatus(DefinitionOutputTaskState state, string locale)
    {
        ArgumentNullException.ThrowIfNull(state);
        return string.Join("; ", new[] { Get(key: "OutputStatus" + state.Status, locale: locale) }
            .Concat(state.Deliveries.Select(delivery => delivery.Kind).Distinct()
                .Select(kind => Get(key: "OutputDelivery" + kind, locale: locale))));
    }

    public static string FieldCorrection(DefinitionFieldValidation facts, string locale)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return string.Join(Environment.NewLine, facts.Reasons.Select(reason => Get(key: "Field" + reason, locale: locale))
            .Concat(facts.Reasons.Count == 0 ? [] : facts.Bounds.Select(bound =>
                Format(key: "Field" + bound.Kind, locale: locale, bound.Value)))
            .Concat(facts.Reasons.Count > 0 && facts.AllowedValues.Count > 0
                ? [Format(key: "FieldAllowedValues", locale: locale, string.Join(", ", facts.AllowedValues.Select(value =>
                    value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : value.GetRawText())))] : []));
    }

    public static string ImportFinding(DefinitionImportFindingKind kind, string locale) => Get(key: kind switch
    {
        DefinitionImportFindingKind.MissingRequired => "ImportMissingRequired",
        DefinitionImportFindingKind.InvalidSuppliedValue => "ImportInvalidValue",
        DefinitionImportFindingKind.UnrecognizedInput => "ImportUnrecognizedInput",
        DefinitionImportFindingKind.StructuralOutputChange => "ImportStructuralChange",
        DefinitionImportFindingKind.Unassessed => "ImportUnassessed",
        _ => "ImportInformation"
    }, locale: locale);

    public static string ImportCompatibility(DefinitionImportCompatibility compatibility, string locale) => Get(key: compatibility switch
    {
        DefinitionImportCompatibility.Compatible => "ImportCompatible",
        DefinitionImportCompatibility.ChangesRequired => "ImportChangesRequired",
        DefinitionImportCompatibility.Incomplete => "ImportIncomplete",
        DefinitionImportCompatibility.Unsupported => "ImportUnsupported",
        _ => "ImportInvalid"
    }, locale: locale);

    public static string ImportAutofill(string? code, string locale) => Get(key: code switch
    {
        "import-ready" => "ImportReady",
        "answer-conflict" => "ImportAnswerConflict",
        "import-secret-consent-required" => "ImportConsentRequired",
        "import-stale" => "ImportStale",
        "import-workspace-unsupported" => "ImportWorkspaceUnsupported",
        _ => "ImportAutofillRefused"
    }, locale: locale);

    /// <summary>Formats controller field/section impact using exact English and 6-form Arabic CLDR plural rules.</summary>
    public static string FormatControllerImpact(string locale, int controlledFields, int controlledSections)
    {
        if (controlledFields <= 0) return string.Empty;

        string fieldCategory = ResolvePluralCategory(locale, controlledFields);
        string settingsPhrase = Format(key: "ControllerImpactSettings" + fieldCategory, locale: locale, controlledFields);
        if (controlledSections <= 1) return settingsPhrase;

        string sectionCategory = ResolvePluralCategory(locale, controlledSections);
        string sectionsPhrase = Format(key: "ControllerImpactSections" + sectionCategory, locale: locale, controlledSections);
        return Format(key: "ControllerImpactWithSections", locale: locale, settingsPhrase, sectionsPhrase);
    }

    private static string ResolvePluralCategory(string locale, int count)
    {
        int n = Math.Abs(count);
        if (Culture(locale).TwoLetterISOLanguageName == "ar")
        {
            if (n == 1) return "One";
            if (n == 2) return "Two";
            int mod100 = n % 100;
            if (mod100 is >= 3 and <= 10) return "Few";
            if (mod100 is >= 11 and <= 99) return "Many";
            return "Other";
        }

        return n == 1 ? "One" : "Other";
    }
}
