using System.Buffers;
using System.Buffers.Text;
using System.Formats.Asn1;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Prng;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities;
using static Configurator.Core.Secrets.SecretKeyParameters;

namespace Configurator.Core.Secrets;

/// <summary>Portable private-key encoding with bounded parsing and local mathematical checks.</summary>
public static partial class SecretKeyMaterial
{
    private const string InvalidFormat = "secret-key-format-invalid";

    public static string Generate(DefinitionSecretSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(specification);
        if (!ValidPolicy(specification) || specification.Acquisition != DefinitionSecretAcquisition.Local || specification.Generation is null)
            throw new CryptographicException("secret-generation-unavailable");

        var random = new SecureRandom(new PlatformRandom());
        AsymmetricCipherKeyPair pair;
        if (IsRsa(specification))
        {
            var generator = new RsaKeyPairGenerator();
            generator.Init(new RsaKeyGenerationParameters(BigInteger.ValueOf(65537), random, strength: specification.Constraints.KeySize, certainty: 100));
            pair = generator.GenerateKeyPair();
        }
        else
        {
            var generator = new ECKeyPairGenerator();
            generator.Init(new ECKeyGenerationParameters(CurveOid(specification), random));
            pair = generator.GenerateKeyPair();
        }

        if (specification.Encoding == DefinitionSecretEncoding.Jwk) return WriteJwk(specification, pair);
        if (specification.Encoding == DefinitionSecretEncoding.Jwks) return WriteJwk(specification, pair, set: true);
        byte[] encoded = PrivateKeyInfoFactory.CreatePrivateKeyInfo(pair.Private).GetEncoded();
        try { return PemEncoding.WriteString("PRIVATE KEY", encoded); }
        finally { CryptographicOperations.ZeroMemory(encoded); }
    }

    public static string? Validate(DefinitionSecretSpecification specification, string value)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(value);
        if (!ValidPolicy(specification)) return "secret-key-policy-invalid";
        if (value.Length > 65536 || Encoding.UTF8.GetByteCount(value) > 65536) return InvalidFormat;
        try
        {
            bool valid = specification.Encoding switch
            {
                DefinitionSecretEncoding.Jwk => ValidateJwk(specification, value, set: false),
                DefinitionSecretEncoding.Jwks => ValidateJwk(specification, value, set: true),
                _ => SecretPem.Validate(specification, value)
            };
            return valid ? null : InvalidFormat;
        }
        catch (Exception exception) when (exception is ArgumentException or ArithmeticException or
            InvalidOperationException or JsonException or AsnContentException or KeyNotFoundException or
            IOException or CryptoException or FormatException)
        {
            // Containment reason: Collapse key parser failures into InvalidFormat without echoing encoded key material.
            return InvalidFormat;
        }
    }

    private static string WriteJwk(DefinitionSecretSpecification specification, AsymmetricCipherKeyPair pair, bool set = false)
    {
        var buffer = new ArrayBufferWriter<byte>(8192);
        try
        {
            using (var writer = new Utf8JsonWriter(buffer))
            {
                if (set)
                {
                    writer.WriteStartObject();
                    writer.WriteStartArray("keys");
                }
                writer.WriteStartObject();
                writer.WriteString(propertyName: "kty", value: IsRsa(specification) ? "RSA" : "EC");
                writer.WriteString(propertyName: "alg", value: DefinitionSecretVocabulary.Token(specification.Algorithm!.Value));
                if (set)
                {
                    writer.WriteString(propertyName: "use", value: "sig");
                    writer.WriteString(propertyName: "kid", value: Thumbprint(specification, pair.Public));
                }
                WriteKeyParameters(writer, specification, pair);
                writer.WriteEndObject();
                if (set)
                {
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
            }
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(buffer.WrittenMemory).Span);
            buffer.Clear();
        }
    }

    private static void WriteKeyParameters(Utf8JsonWriter writer, DefinitionSecretSpecification specification,
        AsymmetricCipherKeyPair pair)
    {
        if (pair.Private is RsaPrivateCrtKeyParameters rsa)
        {
            WriteInteger(writer, "n", rsa.Modulus);
            WriteInteger(writer, "e", rsa.PublicExponent);
            WriteInteger(writer, "d", rsa.Exponent);
            WriteInteger(writer, "p", rsa.P);
            WriteInteger(writer, "q", rsa.Q);
            WriteInteger(writer, "dp", rsa.DP);
            WriteInteger(writer, "dq", rsa.DQ);
            WriteInteger(writer, "qi", rsa.QInv);
        }
        else
        {
            var key = (ECPrivateKeyParameters)pair.Private;
            var point = ((ECPublicKeyParameters)pair.Public).Q.Normalize();
            int width = CoordinateBytes(specification);
            writer.WriteString(propertyName: "crv", value: DefinitionSecretVocabulary.Token(CurveName(specification)));
            WriteInteger(writer, "x", point.AffineXCoord.ToBigInteger(), width);
            WriteInteger(writer, "y", point.AffineYCoord.ToBigInteger(), width);
            WriteInteger(writer, "d", key.D, width);
        }
    }

    private static void WriteInteger(Utf8JsonWriter writer, string name, BigInteger integer, int width = 0)
    {
        byte[] bytes = width == 0 ? BigIntegers.AsUnsignedByteArray(integer) : BigIntegers.AsUnsignedByteArray(width, integer);
        try { writer.WriteString(propertyName: name, value: Base64Url.EncodeToString(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static bool ValidateJwk(DefinitionSecretSpecification specification, string value, bool set)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = set ? 16 : 4 });
            JsonElement root = document.RootElement;
            return set ? ValidateSet(specification, root) : ValidateKey(specification, root, extensions: false);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static bool ValidateKey(DefinitionSecretSpecification specification, JsonElement key, bool extensions)
    {
        if (key.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in key.EnumerateObject())
        {
            if (!names.Add(property.Name)) return false;
            if (!extensions && property.Name is not ("kty" or "alg" or "kid" or "use" or "key_ops" or "crv" or "x" or "y" or "d"
                or "n" or "e" or "p" or "q" or "dp" or "dq" or "qi")) return false;
        }
        return ValidateKeyParameters(specification, key, names);
    }

    private static bool ValidateKeyParameters(DefinitionSecretSpecification specification, JsonElement key,
        HashSet<string> names)
    {
        if (key.TryGetProperty("alg", out JsonElement algorithm) && algorithm.GetString() != DefinitionSecretVocabulary.Token(specification.Algorithm!.Value)) return false;
        if (IsRsa(specification))
        {
            if (key.GetProperty("kty").GetString() != "RSA" || names.Overlaps(["crv", "x", "y", "oth"])) return false;
            return ValidateRsa(specification, n: ReadInteger(key, "n"), e: ReadInteger(key, "e"), d: ReadInteger(key, "d"),
                p: ReadInteger(key, "p"), q: ReadInteger(key, "q"), dp: ReadInteger(key, "dp"), dq: ReadInteger(key, "dq"), qi: ReadInteger(key, "qi"));
        }
        if (key.GetProperty("kty").GetString() != "EC" || key.GetProperty("crv").GetString() != DefinitionSecretVocabulary.Token(CurveName(specification))
            || names.Overlaps(["n", "e", "p", "q", "dp", "dq", "qi", "oth"])) return false;
        int width = CoordinateBytes(specification);
        return ValidateEc(specification, d: ReadInteger(key, "d", width), x: ReadInteger(key, "x", width), y: ReadInteger(key, "y", width));
    }

    private static BigInteger ReadInteger(JsonElement root, string name, int width = 0)
    {
        string encoded = root.GetProperty(name).GetString() ?? throw new FormatException();
        if (encoded.Length is < 1 or > 683 || (width > 0 && encoded.Length != (width * 8 + 5) / 6)) throw new FormatException();
        byte[] bytes = Base64Url.DecodeFromChars(encoded);
        try
        {
            if (Base64Url.EncodeToString(bytes) != encoded || (width > 0 ? bytes.Length != width : bytes.Length > 512 || bytes[0] == 0))
                throw new FormatException();
            return new BigInteger(1, bytes);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private sealed class PlatformRandom : IRandomGenerator
    {
        // Entropy comes freshly from the platform; caller seed material is never authoritative.
        public void AddSeedMaterial(byte[] seed) { }
        public void AddSeedMaterial(long seed) { }
        public void AddSeedMaterial(ReadOnlySpan<byte> seed) { }
        public void NextBytes(byte[] bytes) => SecretGenerator.FillRandom(bytes);
        public void NextBytes(byte[] bytes, int start, int len) => SecretGenerator.FillRandom(bytes.AsSpan(start: start, length: len));
        public void NextBytes(Span<byte> bytes) => SecretGenerator.FillRandom(bytes);
    }
}
