using System.Buffers.Binary;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Definitions;

namespace Configurator.Core.Secrets;

/// <summary>Checks bounded algorithm parameters and canonical verifier formats without deriving a password.</summary>
internal static class SecretDerivationFormat
{
    private const string InvalidFormat = "secret-hash-format-invalid";
    private const string InvalidCost = "secret-cost-out-of-range";
    private const string BcryptAlphabet = "./ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    internal static string? Validate(DefinitionSecretSpecification specification, string value)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 4096) return InvalidFormat;
        string? failure = ValidatePolicy(specification);
        if (failure is not null) return failure;
        try
        {
            if (specification.Kind == DefinitionSecretKind.Digest) return ValidateDigest(specification, value);
            return specification.Algorithm switch
            {
                DefinitionSecretAlgorithm.Argon2id => ValidateArgon(specification.Constraints, value),
                DefinitionSecretAlgorithm.Bcrypt => ValidateBcrypt(specification.Constraints, value),
                DefinitionSecretAlgorithm.AspNetIdentityV3 => ValidateIdentity(value),
                DefinitionSecretAlgorithm.Pbkdf2Sha256 or DefinitionSecretAlgorithm.Pbkdf2Sha512 => ValidatePbkdf2(specification, value),
                _ => "secret-profile-unavailable",
            };
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or OverflowException)
        {
            // Containment reason: Return InvalidFormat for malformed encoded verifier data without disclosing the supplied value.
            return InvalidFormat;
        }
    }

    internal static string? ValidatePolicy(DefinitionSecretSpecification specification)
    {
        if (!DefinitionSecretVocabulary.IsAdmitted(specification)) return "secret-profile-unavailable";
        if (specification.Kind == DefinitionSecretKind.Digest)
            return specification.Algorithm is DefinitionSecretAlgorithm.Sha256 or DefinitionSecretAlgorithm.Sha384 or DefinitionSecretAlgorithm.Sha512 &&
                specification.Encoding is DefinitionSecretEncoding.Hex or DefinitionSecretEncoding.Base64 or DefinitionSecretEncoding.Base64Url ? null : "secret-profile-unavailable";
        return specification.Kind == DefinitionSecretKind.PasswordHash
            ? ValidateHashPolicy(specification) : "secret-profile-unavailable";
    }

    private static string? ValidateHashPolicy(DefinitionSecretSpecification specification)
    {
        DefinitionSecretConstraints policy = specification.Constraints;
        return specification.Algorithm switch
        {
            DefinitionSecretAlgorithm.Argon2id => ArgonCostAllowed(memory: policy.MemoryKiB, iterations: policy.Iterations, parallelism: policy.Parallelism) &&
                LengthsAllowed(salt: policy.SaltBytes, derived: policy.DerivedBytes) ? null : InvalidCost,
            DefinitionSecretAlgorithm.Pbkdf2Sha256 or DefinitionSecretAlgorithm.Pbkdf2Sha512 => PbkdfCostAllowed(specification.Algorithm, policy.Iterations) &&
                LengthsAllowed(salt: policy.SaltBytes, derived: policy.DerivedBytes) ? null : InvalidCost,
            DefinitionSecretAlgorithm.Bcrypt => policy.Cost is >= 10 and <= 14 ? null : InvalidCost,
            DefinitionSecretAlgorithm.AspNetIdentityV3 => null,
            _ => "secret-profile-unavailable",
        };
    }

    private static string? ValidateArgon(DefinitionSecretConstraints policy, string value)
    {
        string[] pieces = value.Split('$');
        if (pieces.Length != 6 || pieces[0].Length != 0 || pieces[1] != "argon2id" || pieces[2] != "v=19") return InvalidFormat;
        if (ValidateArgonCost(policy, pieces[3]) is { } failure) return failure;
        return CanonicalBase64(pieces[4], policy.SaltBytes, unpadded: true) &&
            CanonicalBase64(pieces[5], policy.DerivedBytes, unpadded: true) ? null : InvalidFormat;
    }

    private static string? ValidateArgonCost(DefinitionSecretConstraints policy, string parameters)
    {
        string[] costs = parameters.Split(',');
        if (costs.Length != 3 || !ReadParameter(value: costs[0], prefix: "m=", out int memory) ||
            !ReadParameter(value: costs[1], prefix: "t=", out int iterations) || !ReadParameter(value: costs[2], prefix: "p=", out int parallelism)) return InvalidFormat;
        if (!ArgonCostAllowed(memory: memory, iterations: iterations, parallelism: parallelism) || memory != policy.MemoryKiB ||
            iterations != policy.Iterations || parallelism != policy.Parallelism) return InvalidCost;
        return null;
    }

    private static string? ValidateBcrypt(DefinitionSecretConstraints policy, string value)
    {
        if (value.Length != 60 || !value.StartsWith("$2b$", StringComparison.Ordinal) || value[6] != '$' ||
            !int.TryParse(value.AsSpan(start: 4, length: 2), NumberStyles.None, CultureInfo.InvariantCulture, out int cost)) return InvalidFormat;
        if (cost is < 10 or > 14 || cost != policy.Cost) return InvalidCost;
        return ValidateBcryptPayload(value);
    }

    private static string? ValidateBcryptPayload(string value)
    {
        foreach (char character in value.AsSpan(7))
            if (!BcryptAlphabet.Contains(character, StringComparison.Ordinal)) return InvalidFormat;
        // Radix64 encodes 16 salt bytes and 23 hash bytes; unused low bits must be zero.
        return BcryptAlphabet.IndexOf(value[28], StringComparison.Ordinal) % 16 == 0 &&
            BcryptAlphabet.IndexOf(value[59], StringComparison.Ordinal) % 4 == 0 ? null : InvalidFormat;
    }

    private static string? ValidateIdentity(string value)
    {
        Span<byte> envelope = stackalloc byte[61];
        try
        {
            if (value.Length != 84 || !Convert.TryFromBase64String(value, envelope, out int written) || written != 61 ||
                Convert.ToBase64String(envelope) != value || envelope[0] != 1) return InvalidFormat;
            return BinaryPrimitives.ReadUInt32BigEndian(envelope[1..]) == 2 &&
                BinaryPrimitives.ReadUInt32BigEndian(envelope[5..]) == 210000 &&
                BinaryPrimitives.ReadUInt32BigEndian(envelope[9..]) == 16 ? null : InvalidCost;
        }
        finally { CryptographicOperations.ZeroMemory(envelope); }
    }

    private static string? ValidatePbkdf2(DefinitionSecretSpecification specification, string value)
    {
        using JsonDocument document = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 2 });
        JsonElement root = document.RootElement;
        if (!HasPbkdfMembers(root)) return InvalidFormat;
        if (!root.GetProperty("version").TryGetInt32(out int version) || version != 1 ||
            root.GetProperty("algorithm").GetString() != DefinitionSecretVocabulary.Token(specification.Algorithm!.Value) ||
            !root.GetProperty("iterations").TryGetInt32(out int iterations)) return InvalidFormat;
        if (!PbkdfCostAllowed(specification.Algorithm!, iterations) || iterations != specification.Constraints.Iterations) return InvalidCost;
        return ValidatePbkdfPayload(specification, root, value, iterations);
    }

    private static bool HasPbkdfMembers(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 5) return false;
        string[] expected = ["version", "algorithm", "iterations", "salt", "derivedKey"];
        int index = 0;
        foreach (JsonProperty property in root.EnumerateObject()) if (property.Name != expected[index++]) return false;
        return true;
    }

    private static string? ValidatePbkdfPayload(DefinitionSecretSpecification specification, JsonElement root,
        string value, int iterations)
    {
        string? salt = root.GetProperty("salt").GetString();
        string? derived = root.GetProperty("derivedKey").GetString();
        if (salt is null || derived is null || !CanonicalBase64(salt, specification.Constraints.SaltBytes) ||
            !CanonicalBase64(derived, specification.Constraints.DerivedBytes)) return InvalidFormat;
        return value == PbkdfEnvelope(specification.Algorithm!, iterations, salt: salt, derived: derived) ? null : InvalidFormat;
    }

    private static string? ValidateDigest(DefinitionSecretSpecification specification, string value)
    {
        int size = specification.Algorithm switch { DefinitionSecretAlgorithm.Sha256 => 32, DefinitionSecretAlgorithm.Sha384 => 48, _ => 64 };
        if (specification.Encoding == DefinitionSecretEncoding.Base64) return CanonicalBase64(value, size) ? null : "secret-encoding-invalid";
        Span<byte> decoded = stackalloc byte[64];
        try
        {
            if (specification.Encoding == DefinitionSecretEncoding.Hex)
                return value.Length == size * 2 && value.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f')
                    ? null : "secret-encoding-invalid";
            if (!Base64Url.TryDecodeFromChars(value, decoded, out int written) || written != size ||
                Base64Url.EncodeToString(decoded[..written]) != value) return "secret-encoding-invalid";
            return null;
        }
        finally { CryptographicOperations.ZeroMemory(decoded); }
    }

    private static bool CanonicalBase64(string value, int bytes, bool unpadded = false)
    {
        if (bytes is < 16 or > 64 || value.Length != (unpadded ? (bytes * 8 + 5) / 6 : (bytes + 2) / 3 * 4)) return false;
        Span<byte> decoded = stackalloc byte[64];
        try
        {
            string padded = unpadded ? value.PadRight((value.Length + 3) / 4 * 4, '=') : value;
            if (!Convert.TryFromBase64String(padded, decoded, out int written) || written != bytes) return false;
            string canonical = Convert.ToBase64String(decoded[..written]);
            return (unpadded ? canonical.TrimEnd('=') : canonical) == value;
        }
        finally { CryptographicOperations.ZeroMemory(decoded); }
    }

    private static bool ReadParameter(string value, string prefix, out int number)
    {
        number = 0;
        return value.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(value.AsSpan(prefix.Length),
            NumberStyles.None, CultureInfo.InvariantCulture, out number) && value.AsSpan(prefix.Length).SequenceEqual(number.ToString(CultureInfo.InvariantCulture));
    }

    private static bool ArgonCostAllowed(int memory, int iterations, int parallelism) =>
        memory is >= 19456 and <= 65536 && iterations is >= 2 and <= 6 && parallelism is >= 1 and <= 4;
    private static bool LengthsAllowed(int salt, int derived) => salt is >= 16 and <= 64 && derived is >= 16 and <= 64;
    private static bool PbkdfCostAllowed(DefinitionSecretAlgorithm? algorithm, int iterations) =>
        iterations >= (algorithm == DefinitionSecretAlgorithm.Pbkdf2Sha256 ? 600000 : 210000) && iterations <= 2000000;
    internal static string PbkdfEnvelope(DefinitionSecretAlgorithm? algorithm, int iterations, string salt, string derived) =>
        FormattableString.Invariant($"{{\"version\":1,\"algorithm\":\"{DefinitionSecretVocabulary.Token(algorithm!.Value)}\",\"iterations\":{iterations},\"salt\":\"{salt}\",\"derivedKey\":\"{derived}\"}}");
}
