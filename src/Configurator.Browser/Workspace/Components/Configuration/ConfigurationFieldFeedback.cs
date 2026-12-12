namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Formats current correction facts without retaining form coordinates, drafts or validation snapshots.</summary>
internal static class ConfigurationFieldFeedback
{
    internal static string EditorError(DefinitionFormModel form, DefinitionNode schema, DefinitionPath location,
        string fieldId, DefinitionValidationResult? validation, bool blurred)
    {
        if (schema.Secret is not null) return SecretError(form, location, validation);

        DefinitionFieldValidation facts = form.GetFieldValidation(location);
        bool hasInputError = form.HasInputError(location);
        bool revealed = validation is not null || hasInputError || blurred;
        string[] relationships = ConstraintGuidance(form, location, facts, DefinitionDiagnosticSeverity.Error, revealed);
        if (!revealed) return string.Join(" ", relationships);

        // Required and relationship timing come from the shared form. Localized notices replace raw constraint codes.
        bool requiredRevealed = facts.Reasons.Contains(DefinitionFieldCorrectionReason.Required);
        var codes = Diagnostics(form, fieldId, validation, hasInputError)
            .Where(diagnostic => diagnostic.Code != "constraint-failed"
                && (diagnostic.Code != "value-required" || requiredRevealed) && Matches(form, location, diagnostic))
            .Select(diagnostic => diagnostic.Code).Distinct(StringComparer.Ordinal);
        return string.Join(" ", codes.Append(PresentationStrings.FieldCorrection(facts, form.Locale)).Concat(relationships)
            .Where(text => text.Length > 0));
    }

    internal static string CompactError(DefinitionFormModel form, DefinitionNode schema, DefinitionPath location,
        string fieldId, DefinitionValidationResult? validation)
    {
        if (schema.Secret is not null) return SecretError(form, location, validation);

        bool hasInputError = form.HasInputError(location);
        if (validation is null && !hasInputError) return string.Empty;
        var codes = Diagnostics(form, fieldId, validation, hasInputError)
            .Where(diagnostic => Matches(form, location, diagnostic))
            .Select(diagnostic => diagnostic.Code).Distinct(StringComparer.Ordinal);
        return string.Join(" ", codes.Append(PresentationStrings.FieldCorrection(form.GetFieldValidation(location), form.Locale)));
    }

    internal static string Advisory(DefinitionFormModel form, DefinitionPath location, DefinitionValidationResult? validation, bool blurred)
    {
        bool revealed = validation is not null || form.HasInputError(location) || blurred;
        return string.Join(" ", ConstraintGuidance(form, location, form.GetFieldValidation(location), DefinitionDiagnosticSeverity.Warning, revealed));
    }

    private static string SecretError(DefinitionFormModel form, DefinitionPath location, DefinitionValidationResult? validation) =>
        string.Join(" ", form.GetSecretValidation(location, validation is not null).Failures.Select(item => item.Message));

    private static IEnumerable<DefinitionDiagnostic> Diagnostics(DefinitionFormModel form, string fieldId,
        DefinitionValidationResult? validation, bool hasInputError)
    {
        IEnumerable<DefinitionDiagnostic> diagnostics = validation?.DiagnosticsForField(fieldId) ?? [];
        return hasInputError ? diagnostics.Concat(form.InputDiagnostics) : diagnostics;
    }

    // A freshly disclosed, still-empty field waits for interaction or an explicit check before showing relationships.
    private static string[] ConstraintGuidance(DefinitionFormModel form, DefinitionPath location,
        DefinitionFieldValidation facts, DefinitionDiagnosticSeverity severity, bool revealed) =>
        facts.Constraints.Count == 0 || !revealed && form.GetEditorState(location)?.IsProvided != true
            ? []
            : facts.Constraints.Where(notice => notice.Severity == severity)
                .Select(ConfigurationDiagnosticText.ConstraintGuidance).Distinct(StringComparer.Ordinal).ToArray();

    private static bool Matches(DefinitionFormModel form, DefinitionPath path, DefinitionDiagnostic diagnostic)
    {
        if (diagnostic.Location is { } location)
            return form.TryResolveCorrectionPath(diagnostic.FieldId, location, out var resolved) &&
                resolved.Segments.Take(path.Segments.Count).SequenceEqual(path.Segments);
        var state = form.GetEditorState(path);
        return state is not null && state.FieldId == diagnostic.FieldId &&
            diagnostic.RelativePath.Take(state.RelativePath.Count).SequenceEqual(state.RelativePath);
    }
}
