namespace Configurator.Browser.Components.Configuration;

using System.Text.Json;
using Configurator.Browser.Resources;
using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Projects widget and accessibility metadata from current form state without caching answer text.</summary>
internal abstract class ConfigurationFieldDisplay
{
    protected abstract DefinitionFormModel Form { get; }
    protected abstract DefinitionNode Schema { get; }
    protected abstract IReadOnlyList<string> Path { get; }
    protected abstract bool InheritedSecret { get; }
    protected abstract string? TitleOverride { get; }
    protected abstract string Display(JsonElement value);
    internal abstract DefinitionPath EditorPath { get; }
    internal abstract string ControlId { get; }
    internal abstract JsonElement? Value { get; }
    internal DefinitionEditorPresentation? Metadata { get; set; }
    internal DefinitionFieldInput? RootInput { get; set; }
    internal bool Invalid { get; set; }

    internal DefinitionFieldValidation CorrectionFacts => Form.GetFieldValidation(EditorPath);
    internal bool CanEdit => CorrectionFacts.CanEdit;
    internal bool IsRetainedByProfile => Form.BrowserProfile?.RetainedPaths.Any(retained =>
        retained.Segments.Count == 0 || EditorPath.Segments.Count == 0 ||
        retained.Segments[0] == EditorPath.Segments[0]) == true;
    internal string Ui(string key) => BrowserStrings.Get(key: key, locale: Form.Locale);
    internal string UiFormat(string key, params object[] values) =>
        string.Format(System.Globalization.CultureInfo.GetCultureInfo(Form.Locale), Ui(key), values);
    internal string Type => Schema.JsonType;
    internal string Title => TitleOverride ?? Metadata?.Title ?? (Schema.Keywords.TryGetProperty("title", out var value) ? value.GetString()! : Ui("FieldItem"));
    internal bool HasChoices => Schema.Keywords.TryGetProperty("enum", out _);
    internal JsonElement Choices => Schema.Keywords.GetProperty("enum");
    internal bool UseSwitch => !IsMasked && !HasChoices && Type == "boolean"
        && Metadata?.Widget == DefinitionFieldWidget.Switch;
    internal bool UseSlider => !IsMasked && Type is "integer" or "number"
        && Metadata?.Widget == DefinitionFieldWidget.Slider && TryGetSliderBounds(out _, out _, out _);
    internal bool IsMultilineWidget => !IsMasked && Type == "string"
        && Metadata?.Widget is DefinitionFieldWidget.MultiLine or DefinitionFieldWidget.Markdown or DefinitionFieldWidget.Code;
    internal string SwitchAriaChecked => Value switch
    {
        { ValueKind: JsonValueKind.True } => "true",
        { ValueKind: JsonValueKind.False } => "false",
        _ => "mixed"
    };
    internal string SwitchLabelText => Value switch
    {
        { ValueKind: JsonValueKind.True } => Metadata?.BooleanLabels?.TrueLabel ?? Ui("Yes"),
        { ValueKind: JsonValueKind.False } => Metadata?.BooleanLabels?.FalseLabel ?? Ui("No"),
        _ => Ui("SwitchUnset")
    };
    internal bool TryGetSliderBounds(out double min, out double max, out double step)
    {
        min = 0; max = 100; step = Type == "integer" ? 1 : 0.1;
        bool hasMin = Schema.Keywords.TryGetProperty("minimum", out var minEl) && minEl.TryGetDouble(out min);
        bool hasMax = Schema.Keywords.TryGetProperty("maximum", out var maxEl) && maxEl.TryGetDouble(out max);
        if (!hasMin || !hasMax || max <= min) return false;
        if (Schema.Keywords.TryGetProperty("multipleOf", out var stepEl) && stepEl.TryGetDouble(out double declared) && declared > 0)
            step = declared;
        return true;
    }
    internal static string ChoiceIdentity(int index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    internal string ChoiceLabel(int index, JsonElement value)
    {
        string label = Metadata?.Choices[index].Label ?? Display(value);
        return label.Length == 0 ? Ui("EmptyString") : label;
    }
    internal string SelectionLabel(string? identity)
    {
        if (string.IsNullOrEmpty(identity)) return Ui(IsMasked && HasChoices
            ? Value is null ? "MaskedChoiceAbsent" : "MaskedChoiceReplace" : "NotSupplied");
        if (!HasChoices) return Ui(identity == "true" ? "Yes" : "No");
        int index = int.Parse(identity, System.Globalization.CultureInfo.InvariantCulture);
        return ChoiceLabel(index, Choices[index]);
    }
    internal string Selection
    {
        get
        {
            if (Value is not { } value) return "";
            if (!HasChoices) return Display(value);
            int index = 0;
            foreach (JsonElement choice in Choices.EnumerateArray())
            {
                if (JsonElement.DeepEquals(element1: choice, element2: value)) return ChoiceIdentity(index);
                index++;
            }
            return "";
        }
    }
    internal static bool DeclaresSecret(DefinitionNode schema) => DefinitionSensitivityPolicy.DeclaresSecret(schema);
    internal bool IsSecret => InheritedSecret || DeclaresSecret(Schema)
        || Path.Count == 1 && DeclaresSecret(Form.Definition.Configuration);
    internal FieldSensitivity EffectiveSensitivity => IsSecret
        ? FieldSensitivity.Secret
        : Form.GetEditorState(EditorPath)?.Sensitivity ?? FieldSensitivity.Public;
    internal bool IsMultilineSecret => Schema.Secret is { Kind: DefinitionSecretKind.PrivateKey, Encoding: DefinitionSecretEncoding.Pkcs8Pem };
    internal bool SecretsEnabled => Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserSecretsEnabled;
    internal bool IsMasked => CorrectionFacts.RequiresMasking;
    internal string Autocomplete(bool canEdit) => canEdit && Schema.Secret is { Kind: DefinitionSecretKind.Password } secret
        ? secret.Acquisition switch
        {
            DefinitionSecretAcquisition.Local => "section-" + ControlId + " new-password",
            DefinitionSecretAcquisition.Existing => "section-" + ControlId + " current-password",
            _ => "off"
        } : "off";
    internal string? InputPurposeHelp => Schema.Secret is { } secret
        ? secret.Acquisition switch
        {
            DefinitionSecretAcquisition.Issuer => Ui("CredentialIssuerHelp"),
            DefinitionSecretAcquisition.Local => Ui("CredentialCreateHelp"),
            _ => Ui("CredentialExistingHelp")
        }
        : null;
}
