namespace Configurator.Presentation;

using Configurator.Core.Definitions;

public sealed record DefinitionSecretRule(string Code, string Message);
public sealed record DefinitionSecretValidation(long InputRevision, bool IsActive, bool IsDeferred,
    bool ShowErrors, IReadOnlyList<DefinitionSecretRule> Requirements, IReadOnlyList<DefinitionSecretRule> Failures);

public sealed partial class DefinitionFormModel
{
    /// <summary>Projects public requirements and safe current-revision diagnostics without retaining answer values.</summary>
    public DefinitionSecretValidation GetSecretValidation(IReadOnlyList<string> path, bool showErrors = false) =>
        GetSecretValidation(DataPath(path), showErrors);

    /// <summary>Projects the same secret policy at literal configuration coordinates.</summary>
    public DefinitionSecretValidation GetSecretValidation(DefinitionPath path, bool showErrors = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            DefinitionNodeState? state = Facts.EditorState(path);
            bool active = state?.IsActive == true;
            bool deferred = SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets && !CanEdit(path);
            bool visible = showErrors || AnswerOrigin(path) is DefinitionAnswerOrigin.Explicit or DefinitionAnswerOrigin.Generated
                || ReadDraftText(path) is not null;
            DefinitionSecretSpecification? specification = GetEditorSchema(path)?.Secret;
            if (specification is null) return new(InputRevision, IsActive: active, IsDeferred: deferred, ShowErrors: visible, Requirements: [], Failures: []);
            var requirements = new List<DefinitionSecretRule>();
            void Add(string code, string key, params object[] arguments) =>
                requirements.Add(new(Code: code, Message: PresentationStrings.Format(key: key, locale: Locale, arguments)));
            if (specification.MinLength > 0) Add(code: "secret-too-short", key: "SecretTooShort", specification.MinLength);
            if (specification.MaxLength is { } maximum) Add(code: "secret-too-long", key: "SecretTooLong", maximum);
            DefinitionSecretConstraints constraints = specification.Constraints;
            if (!constraints.AllowWhitespace) Add(code: "secret-whitespace-forbidden", key: "SecretWhitespace");
            if (constraints.MinLowercase > 0) Add(code: "secret-lowercase-required", key: "SecretLowercase", constraints.MinLowercase);
            if (constraints.MinUppercase > 0) Add(code: "secret-uppercase-required", key: "SecretUppercase", constraints.MinUppercase);
            if (constraints.MinDigits > 0) Add(code: "secret-digit-required", key: "SecretDigits", constraints.MinDigits);
            if (constraints.MinSymbols > 0) Add(code: "secret-symbol-required", key: "SecretSymbols", constraints.MinSymbols, constraints.AllowedSymbols);
            if (constraints.MaxUtf8Bytes is { } bytes) Add(code: "secret-utf8-limit", key: "SecretUtf8Limit", bytes);
            if (constraints.CharacterSet == DefinitionSecretCharacterSet.AsciiPrintable) Add(code: "secret-character-set-invalid", key: "SecretCharacterSet");
            if (constraints.ForbiddenCharacters.Length > 0) Add(code: "secret-character-forbidden", key: "SecretForbiddenCharacters");
            if (specification.Encoding is { } encoding) Add(code: "secret-encoding-invalid", key: "SecretEncoding", DefinitionSecretVocabulary.Token(encoding));
            if (specification.Algorithm is { } algorithm) Add(code: "secret-format-required", key: "SecretAlgorithm", DefinitionSecretVocabulary.Token(algorithm));
            if (specification.Kind is DefinitionSecretKind.OpaqueToken or DefinitionSecretKind.SymmetricKey)
                Add(code: "secret-byte-length-invalid", key: "SecretByteLength", constraints.MinBytes, constraints.MaxBytes);
            if (specification.Kind == DefinitionSecretKind.PrivateKey && specification.Algorithm is DefinitionSecretAlgorithm.Rs256 or DefinitionSecretAlgorithm.Ps256)
                Add(code: "secret-key-size-invalid", key: "SecretKeySize", constraints.KeySize);
            if (specification.Kind == DefinitionSecretKind.PrivateKey && constraints.Curve is { } curve)
                Add(code: "secret-key-curve-invalid", key: "SecretCurve", DefinitionSecretVocabulary.Token(curve));
            var failures = new List<DefinitionSecretRule>();
            if (visible && active && !deferred)
                foreach (DefinitionDiagnostic diagnostic in Facts.Validation.Diagnostics.Concat(Facts.InputDiagnostics))
                {
                    if (diagnostic.Location is not { } location ||
                        !TryResolveCorrectionPath(diagnostic.FieldId, location, out DefinitionPath resolved) ||
                        !resolved.Equals(path)) continue;
                    DefinitionSecretRule? requirement = requirements.Find(item => item.Code == diagnostic.Code);
                    failures.Add(requirement ?? new(Code: diagnostic.Code, Message: SecretRuleMessage(code: diagnostic.Code, locale: Locale)));
                }
            return new(InputRevision, IsActive: active, IsDeferred: deferred, ShowErrors: visible, Requirements: requirements.AsReadOnly(), Failures: failures.AsReadOnly());
        }
    }

    public static string SecretRuleMessage(string code, string locale) => PresentationStrings.Diagnostic(code: code, locale: locale);
}
