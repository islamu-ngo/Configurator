using System.Buffers.Binary;
using System.Buffers.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core.Definitions;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace Configurator.Core.Secrets;

/// <summary>Explicit bounded derivation; validation inspects envelopes without executing a KDF.</summary>
public static class SecretDerivation
{
    private const string InvalidInput = "secret-input-invalid";
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static string Derive(DefinitionSecretSpecification specification, ReadOnlySpan<char> input,
        RandomNumberGenerator? entropy = null)
    {
        ArgumentNullException.ThrowIfNull(specification);
        if (specification.Acquisition != DefinitionSecretAcquisition.Local || specification.Generation is null)
            throw new ArgumentException("secret-generation-unavailable");
        string? policyFailure = SecretDerivationFormat.ValidatePolicy(specification);
        if (policyFailure is not null) throw new ArgumentException(policyFailure);
        if (input.Length > 65536) throw new ArgumentException(InvalidInput);
        byte[] bytes = DecodeInput(specification, input);
        try
        {
            if (bytes.Length > 65536 || (specification.Algorithm == DefinitionSecretAlgorithm.Bcrypt &&
                (bytes.Length > 72 || input.Contains('\0')))) throw new ArgumentException(InvalidInput);
            return specification.Kind == DefinitionSecretKind.Digest
                ? DeriveDigest(specification, bytes)
                : DeriveHash(specification, bytes, entropy);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static string? Validate(DefinitionSecretSpecification specification, string value) =>
        SecretDerivationFormat.Validate(specification, value);

    private static byte[] DecodeInput(DefinitionSecretSpecification specification, ReadOnlySpan<char> input)
    {
        DefinitionSecretEncoding encoding = specification.Generation!.InputEncoding;
        if (specification.Kind == DefinitionSecretKind.PasswordHash && encoding != DefinitionSecretEncoding.Utf8) throw new ArgumentException(InvalidInput);
        if (encoding == DefinitionSecretEncoding.Utf8)
        {
            int length = StrictUtf8.GetByteCount(input);
            if (length > 65536) throw new ArgumentException(InvalidInput);
            byte[] bytes = new byte[length];
            try { StrictUtf8.GetBytes(input, bytes); return bytes; }
            catch
            {
                // Containment reason: Wipe any partially encoded UTF-8 secret before propagating the encoding failure.
                CryptographicOperations.ZeroMemory(bytes); throw;
            }
        }
        byte[] decoded = encoding switch
        {
            DefinitionSecretEncoding.Hex => Convert.FromHexString(input),
            DefinitionSecretEncoding.Base64Url => Base64Url.DecodeFromChars(input),
            DefinitionSecretEncoding.Base64 => DecodeBase64(input),
            _ => throw new ArgumentException(InvalidInput),
        };
        if (Encode(decoded, encoding).AsSpan().SequenceEqual(input)) return decoded;
        CryptographicOperations.ZeroMemory(decoded);
        throw new ArgumentException(InvalidInput);
    }

    private static byte[] DecodeBase64(ReadOnlySpan<char> input)
    {
        byte[] buffer = new byte[input.Length / 4 * 3 + 3];
        try
        {
            if (!Convert.TryFromBase64Chars(input, buffer, out int count)) throw new ArgumentException(InvalidInput);
            return buffer.AsSpan(start: 0, length: count).ToArray();
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    private static string DeriveDigest(DefinitionSecretSpecification specification, ReadOnlySpan<byte> input)
    {
        byte[] digest = specification.Algorithm switch
        {
            DefinitionSecretAlgorithm.Sha256 => SHA256.HashData(input),
            DefinitionSecretAlgorithm.Sha384 => SHA384.HashData(input),
            DefinitionSecretAlgorithm.Sha512 => SHA512.HashData(input),
            _ => throw new ArgumentException("secret-profile-unavailable"),
        };
        try { return Encode(digest, specification.Encoding!); }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    private static string DeriveHash(DefinitionSecretSpecification specification, byte[] input, RandomNumberGenerator? entropy)
    {
        DefinitionSecretConstraints policy = specification.Constraints;
        bool fixedFormat = specification.Algorithm is DefinitionSecretAlgorithm.AspNetIdentityV3 or DefinitionSecretAlgorithm.Bcrypt;
        byte[] salt = new byte[fixedFormat ? 16 : policy.SaltBytes];
        byte[] derived = new byte[fixedFormat ? 32 : policy.DerivedBytes];
        try
        {
            SecretGenerator.FillRandom(salt, entropy);
            switch (specification.Algorithm)
            {
                case DefinitionSecretAlgorithm.Bcrypt:
                    return DeriveBcrypt(input: input, salt: salt, policy.Cost);
                case DefinitionSecretAlgorithm.Argon2id:
                    return DeriveArgon(policy, input: input, salt: salt, derived: derived);
                case DefinitionSecretAlgorithm.AspNetIdentityV3:
                    Rfc2898DeriveBytes.Pbkdf2(password: input, salt: salt, derived, 210000, HashAlgorithmName.SHA512);
                    return EncodeIdentity(salt: salt, derived: derived);
                default:
                    Rfc2898DeriveBytes.Pbkdf2(password: input, salt: salt, derived, policy.Iterations,
                        specification.Algorithm == DefinitionSecretAlgorithm.Pbkdf2Sha256 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA512);
                    return SecretDerivationFormat.PbkdfEnvelope(specification.Algorithm!, policy.Iterations,
                        salt: Convert.ToBase64String(salt), derived: Convert.ToBase64String(derived));
            }
        }
        finally { CryptographicOperations.ZeroMemory(salt); CryptographicOperations.ZeroMemory(derived); }
    }

    private static string DeriveBcrypt(byte[] input, byte[] salt, int cost)
    {
        char[] characters = StrictUtf8.GetChars(input);
        try { return OpenBsdBCrypt.Generate("2b", characters, salt, cost); }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(characters.AsSpan())); }
    }

    private static string DeriveArgon(DefinitionSecretConstraints policy, byte[] input, byte[] salt, byte[] derived)
    {
        var builder = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithVersion(Argon2Parameters.Version13).WithMemoryAsKB(policy.MemoryKiB)
            .WithIterations(policy.Iterations).WithParallelism(policy.Parallelism).WithSalt(salt);
        Argon2Parameters parameters = builder.Build();
        try
        {
            var generator = new Argon2BytesGenerator();
            generator.Init(parameters);
            generator.GenerateBytes(password: input, output: derived);
            return FormattableString.Invariant($"$argon2id$v=19$m={policy.MemoryKiB},t={policy.Iterations},p={policy.Parallelism}${Convert.ToBase64String(salt).TrimEnd('=')}${Convert.ToBase64String(derived).TrimEnd('=')}");
        }
        finally { parameters.Clear(); builder.Clear(); }
    }

    private static string EncodeIdentity(ReadOnlySpan<byte> salt, ReadOnlySpan<byte> derived)
    {
        Span<byte> envelope = stackalloc byte[61];
        try
        {
            envelope[0] = 1;
            BinaryPrimitives.WriteUInt32BigEndian(envelope[1..], 2);
            BinaryPrimitives.WriteUInt32BigEndian(envelope[5..], 210000);
            BinaryPrimitives.WriteUInt32BigEndian(envelope[9..], 16);
            salt.CopyTo(envelope[13..29]); derived.CopyTo(envelope[29..]);
            return Convert.ToBase64String(envelope);
        }
        finally { CryptographicOperations.ZeroMemory(envelope); }
    }

    private static string Encode(ReadOnlySpan<byte> bytes, DefinitionSecretEncoding? encoding) => encoding switch
    {
        DefinitionSecretEncoding.Hex => Convert.ToHexStringLower(bytes),
        DefinitionSecretEncoding.Base64 => Convert.ToBase64String(bytes),
        DefinitionSecretEncoding.Base64Url => Base64Url.EncodeToString(bytes),
        _ => throw new ArgumentException(InvalidInput),
    };
}
