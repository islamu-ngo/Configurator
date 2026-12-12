namespace Configurator.Browser.Components.Configuration;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal sealed class ConfigurationSettingRowDisplay(ConfigurationSettingRow row) : ConfigurationFieldDisplay
{
    protected override DefinitionFormModel Form => row.Form;
    protected override DefinitionNode Schema => row.Schema;
    protected override IReadOnlyList<string> Path => row.Path;
    protected override bool InheritedSecret => row.InheritedSecret;
    protected override string? TitleOverride => row.TitleOverride;
    internal override DefinitionPath EditorPath => row.Location;
    internal override string ControlId => string.IsNullOrEmpty(row.Identity) ? "row-" + FieldKey : row.Identity;
    internal string FieldKey => string.Join('.', Path);
    internal bool Required => row.RequiredOverride;
    internal int ResolvedRows => Metadata?.Rows is > 0 and <= 64 ? Metadata.Rows.Value : 4;

    internal string InputModeToken => Schema.JsonType switch
    {
        "integer" => "numeric",
        "number" => "decimal",
        _ => "text"
    };

    internal override JsonElement? Value =>
        Form.Validate().TryGetEffectiveValue(EditorPath, out var effective) ? effective : null;

    internal string TextFor(bool canEdit) => !canEdit ? string.Empty : Path.Count == 1 && RootInput is not null
        ? RootInput.Text
        : Form.ReadDraftText(EditorPath) ?? (Value is { } value ? Display(value) : string.Empty);
    protected override string Display(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => string.Empty,
        _ => value.GetRawText()
    };

    internal DefinitionAnswerOrigin CompactOrigin => Form.AnswerOrigin(Path);
    internal string CompactFieldOrigin => CompactOrigin switch
    {
        DefinitionAnswerOrigin.Omitted => "omitted",
        DefinitionAnswerOrigin.Defaulted => "defaulted",
        DefinitionAnswerOrigin.Imported => "imported",
        DefinitionAnswerOrigin.Explicit => "explicit",
        DefinitionAnswerOrigin.Generated => "generated",
        _ => throw new InvalidOperationException()
    };
    internal string CompactFieldState
    {
        get
        {
            if (Invalid || Error.Length > 0) return "invalid";
            if (IsSecret && !CanEdit) return "secret-locked";
            if (Required && Value is null) return "missing-required";
            if (Value is not null && CompactOrigin == DefinitionAnswerOrigin.Defaulted) return "defaulted";
            if (Value is not null) return "supplied";
            return "omitted";
        }
    }

    internal string CompactStatusLabel => CompactFieldState switch
    {
        "invalid" => Ui("CompactStateInvalid"),
        "secret-locked" => Ui("CompactStateSecretLocked"),
        "missing-required" => Ui("CompactStateMissingRequired"),
        "defaulted" => Ui("CompactStateDefaulted"),
        "supplied" => UiFormat("CompactStateSupplied", CompactFieldOrigin),
        _ => Ui("CompactStateOmitted")
    };

    internal bool HasHelp(bool isMasked) =>
        InputPurposeHelp is not null || (isMasked && IsMultilineSecret);

    internal bool HasError(string error) => Invalid || error.Length > 0;
    internal string ErrorMessage(string error) => Invalid ? Ui("FieldInputTypeInvalid") : error;

    internal string? BuildDescribedBy(bool isMasked, string error)
    {
        var ids = new List<string>(3);
        if (HasHelp(isMasked)) ids.Add(ControlId + "-help");
        if (HasError(error)) ids.Add(ControlId + "-error");
        if (Schema.Secret is not null && CanEdit) ids.Add(ControlId + "-rules");
        return ids.Count == 0 ? null : string.Join(' ', ids);
    }

    internal string Error => ConfigurationFieldFeedback.CompactError(Form, Schema, EditorPath,
        Path.Count > 0 ? Path[0] : string.Empty, row.Validation);

}
