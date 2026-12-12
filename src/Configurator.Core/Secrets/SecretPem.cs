namespace Configurator.Core.Secrets;

using System.Formats.Asn1;
using System.Security.Cryptography;
using Configurator.Core.Definitions;
using Org.BouncyCastle.Math;
using static Configurator.Core.Secrets.SecretKeyParameters;

internal static class SecretPem
{
    private const string RsaOid = "1.2.840.113549.1.1.1";
    private const string EcOid = "1.2.840.10045.2.1";

    internal static bool Validate(DefinitionSecretSpecification specification, string value)
    {
        ReadOnlySpan<char> text = value.AsSpan().Trim();
        if (!TryFindPrivateKey(text, out PemFields fields)) return false;
        byte[] der = new byte[fields.DecodedDataLength];
        byte[]? privateBytes = null;
        try
        {
            if (!Convert.TryFromBase64Chars(text[fields.Base64Data], der, out int written) || written != der.Length) return false;
            var reader = new AsnReader(der, AsnEncodingRules.DER);
            AsnReader envelope = reader.ReadSequence();
            reader.ThrowIfNotEmpty();
            if (envelope.ReadInteger() != 0) return false;
            if (!MatchesAlgorithm(specification, envelope.ReadSequence())) return false;
            privateBytes = envelope.ReadOctetString();
            envelope.ThrowIfNotEmpty();
            var keyReader = new AsnReader(privateBytes, AsnEncodingRules.DER);
            AsnReader key = keyReader.ReadSequence();
            keyReader.ThrowIfNotEmpty();
            return IsRsa(specification) ? ValidateRsaKey(specification, key) : ValidateEcKey(specification, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(der);
            if (privateBytes is not null) CryptographicOperations.ZeroMemory(privateBytes);
        }
    }

    private static bool TryFindPrivateKey(ReadOnlySpan<char> text, out PemFields fields) =>
        PemEncoding.TryFind(text, out fields) && text[fields.Label].SequenceEqual("PRIVATE KEY")
        && fields.Location.GetOffsetAndLength(text.Length) == (0, text.Length) && fields.DecodedDataLength <= 8192;

    private static bool MatchesAlgorithm(DefinitionSecretSpecification specification, AsnReader algorithm)
    {
        string oid = algorithm.ReadObjectIdentifier();
        if (IsRsa(specification))
        {
            if (oid != RsaOid) return false;
            if (algorithm.HasData) algorithm.ReadNull();
        }
        else if (oid != EcOid || algorithm.ReadObjectIdentifier() != CurveOid(specification).Id) return false;
        algorithm.ThrowIfNotEmpty();
        return true;
    }

    private static bool ValidateRsaKey(DefinitionSecretSpecification specification, AsnReader key)
    {
        if (key.ReadInteger() != 0) return false;
        BigInteger n = ReadDerInteger(key), e = ReadDerInteger(key), d = ReadDerInteger(key);
        BigInteger p = ReadDerInteger(key), q = ReadDerInteger(key), dp = ReadDerInteger(key), dq = ReadDerInteger(key), qi = ReadDerInteger(key);
        key.ThrowIfNotEmpty();
        return ValidateRsa(specification, n: n, e: e, d: d, p: p, q: q, dp: dp, dq: dq, qi: qi);
    }

    private static bool ValidateEcKey(DefinitionSecretSpecification specification, AsnReader key)
    {
        if (key.ReadInteger() != 1) return false;
        byte[] scalar = key.ReadOctetString();
        try
        {
            if (scalar.Length != CoordinateBytes(specification)) return false;
            var d = new BigInteger(1, scalar);
            var curveTag = new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true);
            if (key.HasData && key.PeekTag().HasSameClassAndValue(curveTag))
            {
                AsnReader curve = key.ReadSequence(curveTag);
                if (curve.ReadObjectIdentifier() != CurveOid(specification).Id) return false;
                curve.ThrowIfNotEmpty();
            }
            if (!key.HasData) return ValidateEc(specification, d: d, x: null, y: null);
            return ValidatePoint(specification, key, d);
        }
        finally { CryptographicOperations.ZeroMemory(scalar); }
    }

    private static bool ValidatePoint(DefinitionSecretSpecification specification, AsnReader key, BigInteger d)
    {
        AsnReader publicKey = key.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true));
        byte[] pointBytes = publicKey.ReadBitString(out int unusedBits);
        try
        {
            publicKey.ThrowIfNotEmpty();
            key.ThrowIfNotEmpty();
            int width = CoordinateBytes(specification);
            if (unusedBits != 0 || pointBytes.Length != 1 + 2 * width || pointBytes[0] != 4) return false;
            return ValidateEc(specification, d: d,
                x: FromBytes(pointBytes.AsSpan(start: 1, length: width)),
                y: FromBytes(pointBytes.AsSpan(start: 1 + width, length: width)));
        }
        finally { CryptographicOperations.ZeroMemory(pointBytes); }
    }

    private static BigInteger ReadDerInteger(AsnReader reader)
    {
        ReadOnlySpan<byte> bytes = reader.ReadIntegerBytes().Span;
        if (bytes.Length is < 1 or > 513 || (bytes[0] & 128) != 0) throw new FormatException();
        if (bytes[0] == 0) bytes = bytes[1..];
        if (bytes.Length > 512) throw new FormatException();
        return FromBytes(bytes);
    }

    private static BigInteger FromBytes(ReadOnlySpan<byte> bytes)
    {
        byte[] copy = bytes.ToArray();
        try { return new BigInteger(1, copy); }
        finally { CryptographicOperations.ZeroMemory(copy); }
    }
}
