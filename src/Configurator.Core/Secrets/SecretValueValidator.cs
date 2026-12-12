namespace Configurator.Core.Secrets;

using System.Buffers;
using System.Buffers.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core.Definitions;

/// <summary>Checks local policy and serialized formats without generating material or verifying passwords.</summary>
public static class SecretValueValidator
{
    public static IReadOnlyList<string> Validate(DefinitionSecretSpecification specification, string value)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(value);
        if (Preflight(specification, value.Length) is { } refusal) return [refusal];
        var failures = new List<string>();
        int scalarLength = value.EnumerateRunes().Count();
        if (scalarLength < specification.MinLength) failures.Add("secret-too-short");
        if (specification.MaxLength is int maximum && scalarLength > maximum) failures.Add("secret-too-long");
        CheckFormat(specification, value, failures);
        return failures.AsReadOnly();
    }

    private static string? Preflight(DefinitionSecretSpecification specification, int length)
    {
        if (specification.Kind == DefinitionSecretKind.Password && !IsPasswordPolicyValid(specification.Constraints))
            return "secret-policy-invalid";
        if (!DefinitionSecretVocabulary.IsAdmitted(specification)) return "secret-profile-unavailable";
        if (specification.Kind == DefinitionSecretKind.PasswordHash && length > 4096) return "secret-hash-format-invalid";
        if (specification.Kind == DefinitionSecretKind.PrivateKey && length > 65536) return "secret-key-format-invalid";
        return null;
    }

    private static void CheckFormat(DefinitionSecretSpecification specification, string value, List<string> failures)
    {
        switch (specification.Kind)
        {
            case DefinitionSecretKind.Password: Password(specification.Constraints, value, failures); break;
            case DefinitionSecretKind.OpaqueToken:
            case DefinitionSecretKind.SymmetricKey:
            case DefinitionSecretKind.Digest: Encoded(specification, value, failures); break;
            case DefinitionSecretKind.PasswordHash:
                Add(SecretDerivation.Validate(specification, value));
                break;
            case DefinitionSecretKind.PrivateKey:
                Add(SecretKeyMaterial.Validate(specification, value));
                break;
            case DefinitionSecretKind.ConnectionString: break;
            default: failures.Add("secret-profile-unavailable"); break;
        }
        void Add(string? code)
        {
            if (code is not null) failures.Add(code);
        }
    }

    internal static bool IsPasswordPolicyValid(DefinitionSecretConstraints policy) =>
        policy.CharacterSet is DefinitionSecretCharacterSet.Unicode or DefinitionSecretCharacterSet.AsciiPrintable
        && policy.MaxUtf8Bytes is null or >= 1 and <= 65536
        && policy.MinLowercase is >= 0 and <= 1024 && policy.MinUppercase is >= 0 and <= 1024
        && policy.MinDigits is >= 0 and <= 1024 && policy.MinSymbols is >= 0 and <= 1024
        && ValidSymbols(policy);

    private static bool ValidSymbols(DefinitionSecretConstraints policy) =>
        policy.AllowedSymbols is { Length: <= 94 } && policy.ForbiddenCharacters is { Length: <= 1024 }
        && policy.AllowedSymbols.Distinct().Count() == policy.AllowedSymbols.Length
        && policy.AllowedSymbols.All(c => c is >= '!' and <= '~' && !char.IsAsciiLetterOrDigit(c));

    private static void Password(DefinitionSecretConstraints policy, string value, List<string> failures)
    {
        if (policy.MaxUtf8Bytes is int maximum && Encoding.UTF8.GetByteCount(value) > maximum)
            failures.Add("secret-utf8-limit");
        if (policy.CharacterSet == DefinitionSecretCharacterSet.AsciiPrintable && value.Any(character => character is < ' ' or > '~'))
            failures.Add("secret-character-set-invalid");
        if (!policy.AllowWhitespace && value.EnumerateRunes().Any(Rune.IsWhiteSpace))
            failures.Add("secret-whitespace-forbidden");
        if (value.EnumerateRunes().Any(rune => policy.ForbiddenCharacters.EnumerateRunes().Contains(rune)))
            failures.Add("secret-character-forbidden");
        CheckRequiredClasses(policy, value, failures);
    }

    private static void CheckRequiredClasses(DefinitionSecretConstraints policy, string value, List<string> failures)
    {
        if (value.Count(char.IsAsciiLetterLower) < policy.MinLowercase) failures.Add("secret-lowercase-required");
        if (value.Count(char.IsAsciiLetterUpper) < policy.MinUppercase) failures.Add("secret-uppercase-required");
        if (value.Count(char.IsAsciiDigit) < policy.MinDigits) failures.Add("secret-digit-required");
        if (value.EnumerateRunes().Count(rune => policy.AllowedSymbols.EnumerateRunes().Contains(rune)) < policy.MinSymbols)
            failures.Add("secret-symbol-required");
    }

    private static void Encoded(DefinitionSecretSpecification specification, string value, List<string> failures)
    {
        if (value.Length > 8192)
        {
            failures.Add("secret-encoding-invalid");
            return;
        }
        Span<byte> bytes = stackalloc byte[4096];
        Span<char> canonical = stackalloc char[8192];
        try
        {
            int length;
            bool valid;
            switch (specification.Encoding)
            {
                case DefinitionSecretEncoding.Base64:
                    valid = CanonicalBase64(value, bytes, canonical, out length);
                    break;
                case DefinitionSecretEncoding.Base64Url:
                    valid = CanonicalBase64Url(value, bytes, canonical, out length);
                    break;
                case DefinitionSecretEncoding.Hex:
                    length = value.Length / 2;
                    valid = value.Length % 2 == 0 && value.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f');
                    break;
                default:
                    failures.Add("secret-profile-unavailable");
                    return;
            }
            if (!valid) { failures.Add("secret-encoding-invalid"); return; }
            CheckDecodedLength(specification, length, failures);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(canonical));
        }
    }

    private static bool CanonicalBase64(string value, Span<byte> bytes, Span<char> canonical, out int length) =>
        Convert.TryFromBase64Chars(value, bytes, out length)
        && Convert.TryToBase64Chars(bytes[..length], canonical, out int characters)
        && value.AsSpan().SequenceEqual(canonical[..characters]);

    private static bool CanonicalBase64Url(string value, Span<byte> bytes, Span<char> canonical, out int length) =>
        Base64Url.DecodeFromChars(value, bytes, out int consumed, out length) == OperationStatus.Done
        && consumed == value.Length
        && Base64Url.TryEncodeToChars(bytes[..length], canonical, out int characters)
        && value.AsSpan().SequenceEqual(canonical[..characters]);

    private static void CheckDecodedLength(DefinitionSecretSpecification specification, int length, List<string> failures)
    {
        if (length < specification.Constraints.MinBytes || length > specification.Constraints.MaxBytes)
            failures.Add("secret-byte-length-invalid");
        if (specification.Kind is not (DefinitionSecretKind.SymmetricKey or DefinitionSecretKind.Digest)) return;
        int required = RequiredBytes(specification.Algorithm);
        if (required == 0) failures.Add("secret-profile-unavailable");
        else if (specification.Algorithm is DefinitionSecretAlgorithm.Hs256 or DefinitionSecretAlgorithm.Hs384 or DefinitionSecretAlgorithm.Hs512
            ? length < required : length != required)
            failures.Add("secret-key-size-invalid");
    }

    private static int RequiredBytes(DefinitionSecretAlgorithm? algorithm) => algorithm switch
    {
        DefinitionSecretAlgorithm.Hs256 or DefinitionSecretAlgorithm.Aes256 or DefinitionSecretAlgorithm.Sha256 => 32,
        DefinitionSecretAlgorithm.Hs384 or DefinitionSecretAlgorithm.Sha384 => 48,
        DefinitionSecretAlgorithm.Hs512 or DefinitionSecretAlgorithm.Sha512 => 64,
        DefinitionSecretAlgorithm.Aes128 => 16,
        DefinitionSecretAlgorithm.Aes192 => 24,
        _ => 0
    };
}
