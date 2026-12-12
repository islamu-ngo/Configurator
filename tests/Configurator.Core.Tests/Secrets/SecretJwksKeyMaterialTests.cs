using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Secrets;
using Configurator.Core.Tests.Definitions;

namespace Configurator.Core.Tests.Secrets;

internal sealed class SecretJwksKeyMaterialTests
{
    private const string InvalidFormat = "secret-key-format-invalid";

    [Test]
    [Arguments("ES256", "P-256", 32)]
    [Arguments("ES384", "P-384", 48)]
    [Arguments("ES512", "P-521", 66)]
    public async Task GeneratedEcJwksCarriesThumbprintKidAndSignsWithNativeEcdsa(string algorithm, string curve, int width)
    {
        DefinitionSecretSpecification policy = Policy(algorithm: algorithm, curve: curve);
        string value = SecretKeyMaterial.Generate(policy);
        JsonObject key = SingleKey(value);
        await Assert.That(SecretKeyMaterial.Validate(policy, value)).IsNull();
        await Assert.That(SecretValueValidator.Validate(policy, value)).IsEmpty();
        await Assert.That(Text(key, "kty")).IsEqualTo("EC");
        await Assert.That(Text(key, "alg")).IsEqualTo(algorithm);
        await Assert.That(Text(key, "crv")).IsEqualTo(curve);
        await Assert.That(Text(key, "use")).IsEqualTo("sig");
        await Assert.That(Text(key, "kid")).IsEqualTo(Thumbprint(key));
        foreach (string member in new[] { "x", "y", "d" })
            await Assert.That(Base64Url.DecodeFromChars(Text(key, member)).Length).IsEqualTo(width);

        byte[] scalar = Base64Url.DecodeFromChars(Text(key, "d"));
        using var derived = ECDsa.Create(new ECParameters { Curve = NativeCurve(curve), D = scalar });
        ECParameters point = derived.ExportParameters(includePrivateParameters: false);
        await Assert.That(Base64Url.EncodeToString(point.Q.X!)).IsEqualTo(Text(key, "x"));
        await Assert.That(Base64Url.EncodeToString(point.Q.Y!)).IsEqualTo(Text(key, "y"));
        using var verifier = ECDsa.Create(new ECParameters { Curve = NativeCurve(curve), Q = point.Q });
        byte[] data = [1, 2, 3];
        await Assert.That(verifier.VerifyData(data: data, signature: derived.SignData(data, Hash(algorithm)), Hash(algorithm))).IsTrue();
        CryptographicOperations.ZeroMemory(scalar);

        JsonObject other = SingleKey(SecretKeyMaterial.Generate(policy));
        await Assert.That(Text(other, "kid")).IsNotEqualTo(Text(key, "kid"));
    }

    [Test]
    [Arguments("RS256")]
    [Arguments("PS256")]
    public async Task GeneratedRsaJwksCarriesThumbprintKidAndSignsWithNativeRsa(string algorithm)
    {
        DefinitionSecretSpecification policy = Policy(algorithm);
        string value = SecretKeyMaterial.Generate(policy);
        JsonObject key = SingleKey(value);
        await Assert.That(SecretKeyMaterial.Validate(policy, value)).IsNull();
        await Assert.That(SecretValueValidator.Validate(policy, value)).IsEmpty();
        await Assert.That(Text(key, "kty")).IsEqualTo("RSA");
        await Assert.That(Text(key, "alg")).IsEqualTo(algorithm);
        await Assert.That(Text(key, "use")).IsEqualTo("sig");
        await Assert.That(key.ContainsKey("crv")).IsFalse();
        await Assert.That(Text(key, "e")).IsEqualTo("AQAB");
        await Assert.That(Base64Url.DecodeFromChars(Text(key, "n")).Length).IsEqualTo(256);
        await Assert.That(Text(key, "kid")).IsEqualTo(Thumbprint(key));

        using RSA native = ImportRsa(key);
        byte[] data = [4, 5, 6];
        RSASignaturePadding padding = algorithm == "PS256" ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1;
        byte[] signature = native.SignData(data, HashAlgorithmName.SHA256, padding);
        using var verifier = RSA.Create(native.ExportParameters(includePrivateParameters: false));
        await Assert.That(verifier.VerifyData(data: data, signature: signature, HashAlgorithmName.SHA256, padding)).IsTrue();
    }

    [Test]
    [Arguments(2)]
    [Arguments(16)]
    public async Task RotatedEcJwksWithBenignExtensionMembersIsAccepted(int count)
    {
        var keys = new JsonObject[count];
        for (int index = 0; index < count; index++)
        {
            keys[index] = EcJwk();
            keys[index]["status"] = index == 0 ? "active" : "retired";
        }
        string value = Jwks(keys);
        DefinitionSecretSpecification policy = Policy(algorithm: "ES256", curve: "P-256");
        await Assert.That(SecretKeyMaterial.Validate(policy, value)).IsNull();
        await Assert.That(SecretValueValidator.Validate(policy, value)).IsEmpty();
    }

    [Test]
    public async Task RotatedRsaJwksWithBenignExtensionMembersIsAccepted()
    {
        JsonObject active = RsaJwk("RS256");
        active["status"] = "active";
        JsonObject retired = RsaJwk("RS256");
        retired["status"] = "retired";
        await Assert.That(SecretKeyMaterial.Validate(Policy("RS256"), Jwks(active, retired))).IsNull();
    }

    [Test]
    public async Task RotatedJwksImportsFromDotenvWithoutLosingExtensionMembers()
    {
        JsonObject active = EcJwk();
        active["status"] = "active";
        JsonObject retired = EcJwk();
        retired["status"] = "retired";
        string jwks = Jwks(active, retired);
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        source["configuration"]!["properties"]!["signingKeys"] = new JsonObject
        {
            ["type"] = "string",
            ["x-configurator"] = new JsonObject
            {
                ["secret"] = new JsonObject
                {
                    ["kind"] = "private-key",
                    ["acquisition"] = "existing",
                    ["algorithm"] = "ES256",
                    ["encoding"] = "jwks",
                    ["constraints"] = new JsonObject { ["curve"] = "P-256" }
                }
            }
        };
        source["outputs"] = JsonNode.Parse("""
            {"signing.env":{"id":"signing","format":"dotenv","targetUpdateMode":"create","restartRequirement":"process",
             "bindings":{"SIGNING_KEYS":{"scope":"root","path":"/signingKeys"}}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        // The default DockerRun dialect treats everything after '=' as the literal value.
        string line = "SIGNING_KEYS=" + jwks + "\n";
        DefinitionImportResult imported = DefinitionImport.Assess(definition.Preparation, "signing", Encoding.UTF8.GetBytes(line),
            new AnswerSnapshot(0, new Dictionary<string, JsonElement>(StringComparer.Ordinal)));
        await Assert.That(imported.Succeeded).IsTrue().Because(imported.Code);
        string restored = imported.Answers!.Values["signingKeys"].GetString()!;
        await Assert.That(restored).IsEqualTo(jwks);
        await Assert.That(SecretKeyMaterial.Validate(definition.Preparation.Fields.Single(field => field.Id.ToString() == "signingKeys").Node.Secret!, restored)).IsNull();
    }

    [Test]
    public async Task TamperedOrMalformedJwksIsRefusedWithoutEchoingPrivateMaterial()
    {
        DefinitionSecretSpecification ec = Policy(algorithm: "ES256", curve: "P-256");
        DefinitionSecretSpecification rsa = Policy("RS256");
        var cases = new List<(string Scenario, DefinitionSecretSpecification Policy, string Value)>
        {
            ("tampered-x", ec, Jwks(Mutate(EcJwk(), key => key["x"] = FlipLastBit(Text(key, "x"))))),
            ("tampered-y", ec, Jwks(Mutate(EcJwk(), key => key["y"] = FlipLastBit(Text(key, "y"))))),
            ("wrong-curve-label", ec, Jwks(Mutate(EcJwk(), key => key["crv"] = "P-384"))),
            ("wrong-algorithm-policy", Policy(algorithm: "ES384", curve: "P-384"), Jwks(EcJwk())),
            ("wrong-key-type-policy", ec, Jwks(RsaJwk("ES256"))),
            ("missing-d", ec, Jwks(Mutate(EcJwk(), key => key.Remove("d")))),
            ("missing-rsa-d", rsa, Jwks(Mutate(RsaJwk("RS256"), key => key.Remove("d")))),
            ("tampered-dp", rsa, Jwks(Mutate(RsaJwk("RS256"), key => key["dp"] = FlipLastBit(Text(key, "dp"))))),
            ("tampered-qi", rsa, Jwks(Mutate(RsaJwk("RS256"), key => key["qi"] = FlipLastBit(Text(key, "qi"))))),
            ("tampered-q", rsa, Jwks(Mutate(RsaJwk("RS256"), key => key["q"] = FlipLastBit(Text(key, "q"))))),
            ("empty-keys", ec, """{"keys":[]}"""),
            ("missing-keys", ec, "{}"),
            ("single-jwk-not-set", ec, EcJwk().ToJsonString()),
            ("seventeen-keys", ec, Jwks(Enumerable.Range(start: 0, count: 17).Select(_ => EcJwk()).ToArray())),
            ("oversized", ec, Padded(Jwks(EcJwk()), 65_537)),
        };
        JsonObject first = EcJwk();
        JsonObject second = EcJwk();
        second["kid"] = Text(first, "kid");
        cases.Add(("duplicate-kid", ec, Jwks(first, second)));
        string single = Jwks(EcJwk());
        cases.Add(("duplicate-property", ec, single.Replace(oldValue: "\"kty\":\"EC\"", newValue: "\"kty\":\"EC\",\"kty\":\"EC\"", StringComparison.Ordinal)));
        cases.Add(("duplicate-keys-member", ec, single.Insert(1, "\"keys\":[],")));

        foreach ((string scenario, DefinitionSecretSpecification policy, string value) in cases)
        {
            string? code = SecretKeyMaterial.Validate(policy, value);
            await Assert.That(scenario + ":" + code).IsEqualTo(scenario + ":" + InvalidFormat);
            IReadOnlyList<string> failures = SecretValueValidator.Validate(policy, value);
            await Assert.That(failures.Contains(InvalidFormat)).IsTrue();
            string reported = string.Join("|", failures);
            foreach (string privateValue in PrivateMembers(value))
                await Assert.That(reported.Contains(privateValue, StringComparison.Ordinal)).IsFalse();
        }
    }

    [Test]
    public async Task SizeBoundAdmitsExactlySixtyFourKibibytesOfUtf8()
    {
        DefinitionSecretSpecification policy = Policy(algorithm: "ES256", curve: "P-256");
        string value = Jwks(EcJwk());
        await Assert.That(SecretKeyMaterial.Validate(policy, Padded(value, 65_536))).IsNull();
        await Assert.That(SecretKeyMaterial.Validate(policy, Padded(value, 65_537))).IsEqualTo(InvalidFormat);
    }

    [Test]
    public async Task JwksPolicyIsAdmittedOnlyForPrivateKeyMaterial()
    {
        foreach ((string kind, bool admitted) in new[] { ("private-key", true), ("opaque-token", false), ("symmetric-key", false) })
        {
            JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
            JsonObject secret = new() { ["kind"] = kind, ["acquisition"] = "existing", ["encoding"] = "jwks" };
            if (kind != "opaque-token") secret["algorithm"] = kind == "private-key" ? "ES256" : "HS256";
            if (kind == "private-key") secret["constraints"] = new JsonObject { ["curve"] = "P-256" };
            source["configuration"]!["properties"]!["service.name"]!["x-configurator"] = new JsonObject { ["secret"] = secret };
            string? code = null;
            try { _ = DefinitionFixture.Parse(source.ToJsonString()); }
            catch (DefinitionException exception) { code = exception.Code; }
            await Assert.That(kind + ":" + (code is null)).IsEqualTo(kind + ":" + admitted);
        }
    }

    private static DefinitionSecretSpecification Policy(string algorithm, string? curve = null) => new()
    {
        Kind = DefinitionSecretKind.PrivateKey,
        Acquisition = DefinitionSecretAcquisition.Local,
        Algorithm = DefinitionSecretVocabulary.ParseAlgorithm(algorithm),
        Encoding = DefinitionSecretVocabulary.ParseEncoding("jwks"),
        Constraints = new() { KeySize = 2048, Curve = curve is null ? null : DefinitionSecretVocabulary.ParseCurve(curve) },
        Generation = new(),
    };

    private static JsonObject SingleKey(string jwks)
    {
        JsonObject root = JsonNode.Parse(jwks)!.AsObject();
        JsonArray keys = root["keys"]!.AsArray();
        if (root.Count != 1 || keys.Count != 1) throw new InvalidOperationException("Expected one generated key in a closed JWK Set.");
        return keys[0]!.AsObject();
    }

    private static string Text(JsonObject key, string member) => key[member]!.GetValue<string>();

    /// <summary>RFC 7638 section 3.2: required public members only, lexicographic order, no whitespace, SHA-256, base64url.</summary>
    private static string Thumbprint(JsonObject key)
    {
        string canonical = Text(key, "kty") == "EC"
            ? "{\"crv\":\"" + Text(key, "crv") + "\",\"kty\":\"EC\",\"x\":\"" + Text(key, "x") + "\",\"y\":\"" + Text(key, "y") + "\"}"
            : "{\"e\":\"" + Text(key, "e") + "\",\"kty\":\"RSA\",\"n\":\"" + Text(key, "n") + "\"}";
        return Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static JsonObject EcJwk()
    {
        using ECDsa native = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters parameters = native.ExportParameters(includePrivateParameters: true);
        var key = new JsonObject
        {
            ["kty"] = "EC",
            ["alg"] = "ES256",
            ["crv"] = "P-256",
            ["x"] = Base64Url.EncodeToString(parameters.Q.X!),
            ["y"] = Base64Url.EncodeToString(parameters.Q.Y!),
            ["d"] = Base64Url.EncodeToString(parameters.D!),
        };
        CryptographicOperations.ZeroMemory(parameters.D);
        key["kid"] = Thumbprint(key);
        key["use"] = "sig";
        return key;
    }

    private static JsonObject RsaJwk(string algorithm)
    {
        using RSA native = RSA.Create(2048);
        RSAParameters parameters = native.ExportParameters(includePrivateParameters: true);
        var key = new JsonObject
        {
            ["kty"] = "RSA",
            ["alg"] = algorithm,
            ["n"] = Minimal(parameters.Modulus!),
            ["e"] = Minimal(parameters.Exponent!),
            ["d"] = Minimal(parameters.D!),
            ["p"] = Minimal(parameters.P!),
            ["q"] = Minimal(parameters.Q!),
            ["dp"] = Minimal(parameters.DP!),
            ["dq"] = Minimal(parameters.DQ!),
            ["qi"] = Minimal(parameters.InverseQ!),
        };
        foreach (byte[]? secret in new[] { parameters.D, parameters.P, parameters.Q, parameters.DP, parameters.DQ, parameters.InverseQ })
            CryptographicOperations.ZeroMemory(secret);
        key["kid"] = Thumbprint(key);
        key["use"] = "sig";
        return key;
    }

    private static RSA ImportRsa(JsonObject key)
    {
        byte[] modulus = Base64Url.DecodeFromChars(Text(key, "n"));
        byte[] prime = Base64Url.DecodeFromChars(Text(key, "p"));
        int half = Math.Max(val1: prime.Length, val2: Base64Url.DecodeFromChars(Text(key, "q")).Length);
        return RSA.Create(new RSAParameters
        {
            Modulus = modulus,
            Exponent = Base64Url.DecodeFromChars(Text(key, "e")),
            D = Fixed(Text(key, "d"), modulus.Length),
            P = Fixed(Text(key, "p"), half),
            Q = Fixed(Text(key, "q"), half),
            DP = Fixed(Text(key, "dp"), half),
            DQ = Fixed(Text(key, "dq"), half),
            InverseQ = Fixed(Text(key, "qi"), half),
        });
    }

    private static byte[] Fixed(string encoded, int length)
    {
        byte[] value = Base64Url.DecodeFromChars(encoded);
        if (value.Length > length) throw new InvalidOperationException("RSA member exceeds its modulus-derived width.");
        byte[] padded = new byte[length];
        value.CopyTo(padded, length - value.Length);
        CryptographicOperations.ZeroMemory(value);
        return padded;
    }

    private static string Minimal(byte[] value)
    {
        int start = 0;
        while (start < value.Length - 1 && value[start] == 0) start++;
        return Base64Url.EncodeToString(value.AsSpan(start));
    }

    private static string FlipLastBit(string encoded)
    {
        byte[] value = Base64Url.DecodeFromChars(encoded);
        value[^1] ^= 1;
        return Base64Url.EncodeToString(value);
    }

    private static JsonObject Mutate(JsonObject key, Action<JsonObject> mutation)
    {
        mutation(key);
        return key;
    }

    private static string Jwks(params JsonObject[] keys) =>
        new JsonObject { ["keys"] = new JsonArray(keys.Select(key => (JsonNode?)key).ToArray()) }.ToJsonString();

    private static string Padded(string jwks, int utf8Bytes) =>
        jwks.Insert(1, new string(' ', utf8Bytes - Encoding.UTF8.GetByteCount(jwks)));

    private static IEnumerable<string> PrivateMembers(string value)
    {
        foreach (string member in new[] { "\"d\":\"", "\"p\":\"", "\"q\":\"", "\"dp\":\"", "\"dq\":\"", "\"qi\":\"" })
        {
            int index = 0;
            while ((index = value.IndexOf(member, index, StringComparison.Ordinal)) >= 0)
            {
                int start = index + member.Length;
                int end = value.IndexOf('"', start);
                if (end > start) yield return value[start..end];
                index = start;
            }
        }
    }

    private static ECCurve NativeCurve(string curve) => curve switch
    {
        "P-256" => ECCurve.NamedCurves.nistP256,
        "P-384" => ECCurve.NamedCurves.nistP384,
        _ => ECCurve.NamedCurves.nistP521,
    };

    private static HashAlgorithmName Hash(string algorithm) => algorithm switch
    {
        "ES256" => HashAlgorithmName.SHA256,
        "ES384" => HashAlgorithmName.SHA384,
        _ => HashAlgorithmName.SHA512,
    };
}
