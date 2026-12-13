using System.Buffers.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core.Definitions;

namespace Configurator.Core.Secrets;

public static class SecretGenerator
{
    internal static void FillRandom(Span<byte> destination, RandomNumberGenerator? entropy = null)
    {
        if (entropy is null) RandomNumberGenerator.Fill(destination);
        else entropy.GetBytes(destination);
    }
    public static SecretGenerationResult Generate(DefinitionSecretSpecification specification, ReadOnlySpan<char> input = default,
        RandomNumberGenerator? entropy = null) =>
        GenerateCore(specification, null, input, entropy);

    public static SecretGenerationResult Generate(DefinitionSecretSpecification specification, SecretGenerationOptions options,
        ReadOnlySpan<char> input = default, RandomNumberGenerator? entropy = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        return GenerateCore(specification, options, input, entropy);
    }

    private static SecretGenerationResult GenerateCore(DefinitionSecretSpecification specification, SecretGenerationOptions? options,
        ReadOnlySpan<char> input, RandomNumberGenerator? entropy)
    {
        ArgumentNullException.ThrowIfNull(specification);
        if (Preflight(specification, options) is { } refusal) return Denied(refusal);
        SecretValue? original = null;
        try
        {
            string? value;
            if (specification.Kind is DefinitionSecretKind.PasswordHash or DefinitionSecretKind.Digest)
            {
                if (PrepareInput(specification.Generation!, options, input, entropy, out original) is { } error)
                    return Denied(error);
                if (original is not null) input = original.Characters;
                value = SecretDerivation.Derive(specification, input, entropy);
            }
            else value = GenerateFresh(specification, options, entropy);
            if (value is null) return Denied("secret-generation-unavailable");
            IReadOnlyList<string> failures = SecretValueValidator.Validate(specification, value);
            if (failures.Count != 0) return Denied(failures[0]);
            var result = new SecretGenerationResult(output: new SecretValue(value), generatedPassword: original);
            original = null;
            return result;
        }
        catch (ArgumentException) { return Denied("secret-input-invalid"); }
        catch (FormatException) { return Denied("secret-input-invalid"); }
        catch (CryptographicException) { return Denied("secret-generation-failed"); }
        catch (NotSupportedException) { return Denied("secret-profile-unavailable"); }
        finally { original?.Dispose(); }
    }

    private static string? GenerateFresh(DefinitionSecretSpecification specification, SecretGenerationOptions? options,
        RandomNumberGenerator? entropy) => specification.Kind switch
        {
            DefinitionSecretKind.Password => Password(specification, options, entropy),
            DefinitionSecretKind.OpaqueToken or DefinitionSecretKind.SymmetricKey => RandomBytes(specification, options, entropy),
            DefinitionSecretKind.PrivateKey => SecretKeyMaterial.Generate(specification),
            _ => null
        };

    private static string? Preflight(DefinitionSecretSpecification specification, SecretGenerationOptions? options)
    {
        if (!DefinitionSecretVocabulary.IsAdmitted(specification)) return "secret-profile-unavailable";
        if (specification.Acquisition != DefinitionSecretAcquisition.Local || specification.Generation is null)
            return "secret-generation-unavailable";
        if (options is null) return null;
        SecretGenerationAssessment assessment = SecretGenerationBounds.From(specification).Evaluate(options);
        return assessment.IsValid ? null : assessment.ErrorCode ?? "secret-generation-policy-invalid";
    }

    private static string? PrepareInput(DefinitionSecretGeneration generation, SecretGenerationOptions? options,
        ReadOnlySpan<char> input, RandomNumberGenerator? entropy, out SecretValue? original)
    {
        original = null;
        if (generation.Input == DefinitionSecretInput.Entered) return null;
        if (generation.Input != DefinitionSecretInput.Generated || !input.IsEmpty
            || generation.Password is not { Kind: DefinitionSecretKind.Password } password)
            return "secret-input-invalid";
        using var generated = GenerateCore(password, options, default, entropy);
        if (!generated.Succeeded) return generated.ErrorCode;
        original = new SecretValue(generated.Output!.Characters);
        return null;
    }

    private static string RandomBytes(DefinitionSecretSpecification specification, SecretGenerationOptions? options,
        RandomNumberGenerator? entropy)
    {
        int length = options?.Bytes ?? specification.Generation!.Bytes;
        var (floor, exact) = SecretGenerationBounds.ByteRequirements(specification.Algorithm);
        if (length < floor || length > 4096 || length < specification.Constraints.MinBytes
            || length > specification.Constraints.MaxBytes || exact != 0 && length != exact)
            throw new ArgumentException("secret-generation-policy-invalid");
        byte[] bytes = new byte[length];
        try
        {
            FillRandom(bytes, entropy);
            return specification.Encoding switch
            {
                DefinitionSecretEncoding.Base64 => Convert.ToBase64String(bytes),
                DefinitionSecretEncoding.Base64Url => Base64Url.EncodeToString(bytes),
                DefinitionSecretEncoding.Hex => Convert.ToHexStringLower(bytes),
                _ => throw new ArgumentException("secret-encoding-invalid")
            };
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static string Password(DefinitionSecretSpecification specification, SecretGenerationOptions? options,
        RandomNumberGenerator? entropy)
    {
        var policy = specification.Constraints;
        if (!SecretValueValidator.IsPasswordPolicyValid(policy))
            throw new ArgumentException("secret-generation-policy-invalid");
        int length = options?.Length ?? specification.Generation!.Length;
        int[] minima = [policy.MinLowercase, policy.MinUppercase, policy.MinDigits, policy.MinSymbols];
        long required = minima.Sum(value => (long)value);
        CheckPasswordLength(specification, length, minima, required);
        PasswordAlphabet selected = PasswordAlphabet.From(policy).Select(options);
        if (!selected.Satisfies(policy)) throw new ArgumentException("secret-generation-policy-invalid");

        string[] categories = [selected.Lower, selected.Upper, selected.Digits, selected.Symbols];
        string alphabet = string.Concat(categories);
        // Only free draws count toward the bound; category draws and shuffle add no credited entropy.
        if (alphabet.Length < 2 || (length - required) * Math.Log2(alphabet.Length) < SecretGenerationBounds.MinimumEntropyBits)
            throw new ArgumentException("secret-generation-entropy-insufficient");
        return DrawPassword(length, minima, categories, alphabet, entropy);
    }

    private static void CheckPasswordLength(DefinitionSecretSpecification specification, int length, int[] minima, long required)
    {
        if (length is < 1 or > 1024 || length < specification.MinLength || length > specification.MaxLength
            || length > specification.Constraints.MaxUtf8Bytes || minima.Any(value => value is < 0 or > 1024) || required > length)
            throw new ArgumentException("secret-generation-policy-invalid");
    }

    private static string DrawPassword(int length, int[] minima, string[] categories, string alphabet, RandomNumberGenerator? entropy)
    {
        char[] characters = new char[length];
        try
        {
            int cursor = 0;
            for (int category = 0; category < categories.Length; category++)
                for (int count = 0; count < minima[category]; count++)
                    characters[cursor++] = categories[category][SampleIndex(categories[category].Length, entropy)];
            while (cursor < length) characters[cursor++] = alphabet[SampleIndex(alphabet.Length, entropy)];
            for (int index = length - 1; index > 0; index--)
            {
                int other = SampleIndex(index + 1, entropy);
                (characters[index], characters[other]) = (characters[other], characters[index]);
            }
            return new string(characters);
        }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(characters.AsSpan())); }
    }

    /// <summary>Uniform index sampling via 32-bit rejection sampling to eliminate modulo bias.</summary>
    private static int SampleIndex(int exclusiveUpperBound, RandomNumberGenerator? entropy)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value: exclusiveUpperBound, other: 0);
        if (exclusiveUpperBound == 1) return 0;
        uint bound = (uint)exclusiveUpperBound;
        ulong fullRange = 1UL << 32;
        ulong limit = fullRange - (fullRange % bound);
        Span<byte> bytes = stackalloc byte[4];
        try
        {
            for (int attempt = 0; attempt < 1024; attempt++)
            {
                FillRandom(bytes, entropy);
                uint value = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                if (value < limit)
                    return (int)(value % bound);
            }
            throw new CryptographicException("secret-entropy-bias-limit");
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static SecretGenerationResult Denied(string code) => new(null, errorCode: code);
}
