namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;

public sealed record DefinitionSecretRule(string Code, string Message);

public sealed record DefinitionSecretValidation
{
    public required long InputRevision { get; init; }
    public required bool IsActive { get; init; }
    public required bool IsDeferred { get; init; }
    public required bool ShowErrors { get; init; }
    public required IReadOnlyList<DefinitionSecretRule> Requirements { get; init; }
    public required IReadOnlyList<DefinitionSecretRule> Failures { get; init; }
}

public sealed partial class DefinitionFormModel
{
    /// <summary>Projects public requirements and safe current-revision diagnostics without retaining answer values.</summary>
    public DefinitionSecretValidation GetSecretValidation(IReadOnlyList<string> path, bool showErrors = false) =>
        GetSecretValidation(DataPath(path), showErrors);
    /// <summary>Projects the same secret policy at literal configuration coordinates.</summary>
    public DefinitionSecretValidation GetSecretValidation(DefinitionPath path, bool showErrors = false) =>
        SecretValidation.Project(this, path, showErrors);
    public static string SecretRuleMessage(string code, string locale) => PresentationStrings.Diagnostic(code: code, locale: locale);

    private static class SecretValidation
    {
        internal static DefinitionSecretValidation Project(DefinitionFormModel form, DefinitionPath path, bool showErrors)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (form._lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(form._lifetime.Disposed, form);
                DefinitionNodeState? state = form.Facts.EditorState(path);
                bool active = state?.IsActive == true;
                bool deferred = form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets && !form.CanEdit(path);
                bool visible = showErrors || form.AnswerOrigin(path) is DefinitionAnswerOrigin.Explicit or DefinitionAnswerOrigin.Generated
                    || form.ReadDraftText(path) is not null;
                DefinitionSecretSpecification? specification = form.GetEditorSchema(path)?.Secret;
                DefinitionSecretValidation Result(IReadOnlyList<DefinitionSecretRule> requirements,
                    IReadOnlyList<DefinitionSecretRule> failures) => new()
                    {
                        InputRevision = form.InputRevision,
                        IsActive = active,
                        IsDeferred = deferred,
                        ShowErrors = visible,
                        Requirements = requirements,
                        Failures = failures
                    };
                if (specification is null) return Result(requirements: [], failures: []);
                var requirements = new SecretRequirements(specification, form.Locale).Rules;
                IReadOnlyList<DefinitionSecretRule> failures = visible && active && !deferred
                    ? Failures(form, path, requirements) : [];
                return Result(requirements: requirements, failures: failures);
            }
        }

        private static ReadOnlyCollection<DefinitionSecretRule> Failures(DefinitionFormModel form, DefinitionPath path,
            IReadOnlyList<DefinitionSecretRule> requirements)
        {
            var failures = new List<DefinitionSecretRule>();
            foreach (DefinitionDiagnostic diagnostic in form.Facts.Validation.Diagnostics.Concat(form.Facts.InputDiagnostics))
            {
                if (diagnostic.Location is not { } location ||
                    !form.TryResolveCorrectionPath(diagnostic.FieldId, location, out DefinitionPath resolved) ||
                    !resolved.Equals(path)) continue;
                DefinitionSecretRule? requirement = requirements.FirstOrDefault(item => item.Code == diagnostic.Code);
                failures.Add(requirement ?? new(Code: diagnostic.Code, Message: SecretRuleMessage(code: diagnostic.Code, locale: form.Locale)));
            }
            return failures.AsReadOnly();
        }
    }
}

internal sealed class SecretRequirements
{
    private readonly List<DefinitionSecretRule> _rules = [];
    private readonly string _locale;

    internal SecretRequirements(DefinitionSecretSpecification specification, string locale)
    {
        _locale = locale;
        if (specification.MinLength > 0) Add(code: "secret-too-short", key: "SecretTooShort", specification.MinLength);
        if (specification.MaxLength is { } maximum) Add(code: "secret-too-long", key: "SecretTooLong", maximum);
        AddCharacterRules(specification.Constraints);
        AddFormatRules(specification);
    }

    internal ReadOnlyCollection<DefinitionSecretRule> Rules => _rules.AsReadOnly();

    private void Add(string code, string key, params object[] arguments) =>
        _rules.Add(new(Code: code, Message: PresentationStrings.Format(key: key, locale: _locale, arguments)));

    private void AddCharacterRules(DefinitionSecretConstraints constraints)
    {
        if (!constraints.AllowWhitespace) Add(code: "secret-whitespace-forbidden", key: "SecretWhitespace");
        if (constraints.MinLowercase > 0) Add(code: "secret-lowercase-required", key: "SecretLowercase", constraints.MinLowercase);
        if (constraints.MinUppercase > 0) Add(code: "secret-uppercase-required", key: "SecretUppercase", constraints.MinUppercase);
        if (constraints.MinDigits > 0) Add(code: "secret-digit-required", key: "SecretDigits", constraints.MinDigits);
        if (constraints.MinSymbols > 0) Add(code: "secret-symbol-required", key: "SecretSymbols", constraints.MinSymbols, constraints.AllowedSymbols);
        if (constraints.MaxUtf8Bytes is { } bytes) Add(code: "secret-utf8-limit", key: "SecretUtf8Limit", bytes);
        if (constraints.CharacterSet == DefinitionSecretCharacterSet.AsciiPrintable) Add(code: "secret-character-set-invalid", key: "SecretCharacterSet");
        if (constraints.ForbiddenCharacters.Length > 0) Add(code: "secret-character-forbidden", key: "SecretForbiddenCharacters");
    }

    private void AddFormatRules(DefinitionSecretSpecification specification)
    {
        DefinitionSecretConstraints constraints = specification.Constraints;
        if (specification.Encoding is { } encoding) Add(code: "secret-encoding-invalid", key: "SecretEncoding", DefinitionSecretVocabulary.Token(encoding));
        if (specification.Algorithm is { } algorithm) Add(code: "secret-format-required", key: "SecretAlgorithm", DefinitionSecretVocabulary.Token(algorithm));
        if (specification.Kind is DefinitionSecretKind.OpaqueToken or DefinitionSecretKind.SymmetricKey)
            Add(code: "secret-byte-length-invalid", key: "SecretByteLength", constraints.MinBytes, constraints.MaxBytes);
        if (specification.Kind == DefinitionSecretKind.PrivateKey && specification.Algorithm is DefinitionSecretAlgorithm.Rs256 or DefinitionSecretAlgorithm.Ps256)
            Add(code: "secret-key-size-invalid", key: "SecretKeySize", constraints.KeySize);
        if (specification.Kind == DefinitionSecretKind.PrivateKey && constraints.Curve is { } curve)
            Add(code: "secret-key-curve-invalid", key: "SecretCurve", DefinitionSecretVocabulary.Token(curve));
    }
}
