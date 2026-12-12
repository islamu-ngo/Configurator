namespace Configurator.Core.Secrets;

using Configurator.Core.Definitions;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Math;

/// <summary>Shared algorithm constraints and mathematical checks for JWK and PKCS#8 private keys.</summary>
internal static class SecretKeyParameters
{
    internal static bool ValidPolicy(DefinitionSecretSpecification specification)
    {
        if (!DefinitionSecretVocabulary.IsAdmitted(specification)) return false;
        if (specification.Kind != DefinitionSecretKind.PrivateKey || specification.Encoding is not
            (DefinitionSecretEncoding.Pkcs8Pem or DefinitionSecretEncoding.Jwk or DefinitionSecretEncoding.Jwks)) return false;
        if (IsRsa(specification)) return specification.Constraints.KeySize is 2048 or 3072 or 4096 && specification.Constraints.Curve is null;
        return specification.Algorithm is DefinitionSecretAlgorithm.Es256 or DefinitionSecretAlgorithm.Es384 or DefinitionSecretAlgorithm.Es512 &&
            (specification.Constraints.Curve is null || specification.Constraints.Curve == CurveName(specification));
    }

    internal static bool IsRsa(DefinitionSecretSpecification specification) => specification.Algorithm is DefinitionSecretAlgorithm.Rs256 or DefinitionSecretAlgorithm.Ps256;
    internal static DefinitionSecretCurve CurveName(DefinitionSecretSpecification specification) => specification.Algorithm switch
    {
        DefinitionSecretAlgorithm.Es256 => DefinitionSecretCurve.P256,
        DefinitionSecretAlgorithm.Es384 => DefinitionSecretCurve.P384,
        DefinitionSecretAlgorithm.Es512 => DefinitionSecretCurve.P521,
        _ => throw new ArgumentException("secret-key-policy-invalid"),
    };
    internal static DerObjectIdentifier CurveOid(DefinitionSecretSpecification specification) => specification.Algorithm switch
    {
        DefinitionSecretAlgorithm.Es256 => SecObjectIdentifiers.SecP256r1,
        DefinitionSecretAlgorithm.Es384 => SecObjectIdentifiers.SecP384r1,
        DefinitionSecretAlgorithm.Es512 => SecObjectIdentifiers.SecP521r1,
        _ => throw new ArgumentException("secret-key-policy-invalid"),
    };
    internal static int CoordinateBytes(DefinitionSecretSpecification specification) => specification.Algorithm switch
    {
        DefinitionSecretAlgorithm.Es256 => 32,
        DefinitionSecretAlgorithm.Es384 => 48,
        DefinitionSecretAlgorithm.Es512 => 66,
        _ => throw new ArgumentException("secret-key-policy-invalid"),
    };

    internal static bool ValidateRsa(DefinitionSecretSpecification specification, BigInteger n, BigInteger e, BigInteger d,
        BigInteger p, BigInteger q, BigInteger dp, BigInteger dq, BigInteger qi)
    {
        if (!ValidRsaExponents(specification, n: n, e: e, d: d) || !ValidRsaFactors(n: n, p: p, q: q)) return false;
        BigInteger pMinusOne = p.Subtract(BigInteger.One), qMinusOne = q.Subtract(BigInteger.One);
        BigInteger order = pMinusOne.Divide(pMinusOne.Gcd(qMinusOne)).Multiply(qMinusOne);
        return d.Multiply(e).Mod(order).Equals(BigInteger.One) && dp.Equals(d.Mod(pMinusOne)) &&
            dq.Equals(d.Mod(qMinusOne)) && qi.SignValue > 0 && qi.CompareTo(p) < 0 && q.Multiply(qi).Mod(p).Equals(BigInteger.One);
    }

    private static bool ValidRsaExponents(DefinitionSecretSpecification specification, BigInteger n, BigInteger e, BigInteger d) =>
        n.BitLength == specification.Constraints.KeySize && e.CompareTo(BigInteger.ValueOf(65537)) >= 0 && e.TestBit(0)
        && e.CompareTo(n) < 0 && d.SignValue > 0 && d.CompareTo(n) < 0;

    private static bool ValidRsaFactors(BigInteger n, BigInteger p, BigInteger q) =>
        !p.Equals(q) && p.CompareTo(BigInteger.Three) >= 0 && q.CompareTo(BigInteger.Three) >= 0
        && p.CompareTo(n) < 0 && q.CompareTo(n) < 0 && p.TestBit(0) && q.TestBit(0)
        && p.Multiply(q).Equals(n);

    internal static bool ValidateEc(DefinitionSecretSpecification specification, BigInteger d, BigInteger? x, BigInteger? y)
    {
        X9ECParameters parameters = ECNamedCurveTable.GetByOid(CurveOid(specification));
        if (d.SignValue <= 0 || d.CompareTo(parameters.N) >= 0) return false;
        if (x is null || y is null) return true;
        var supplied = parameters.Curve.ValidatePoint(x: x, y: y).Normalize();
        return !supplied.IsInfinity && supplied.Equals(parameters.G.Multiply(d).Normalize());
    }
}
