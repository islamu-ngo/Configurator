namespace Configurator.Core.Secrets;

using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Definitions;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using static Configurator.Core.Secrets.SecretKeyParameters;

public static partial class SecretKeyMaterial
{
    private static string Thumbprint(DefinitionSecretSpecification policy, AsymmetricKeyParameter key)
    {
        var publicMembers = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(publicMembers))
        {
            // RFC 7638 hashes only the required public members, in lexicographic order.
            writer.WriteStartObject();
            if (key is RsaKeyParameters rsa)
            {
                WriteInteger(writer, "e", rsa.Exponent);
                writer.WriteString(propertyName: "kty", value: "RSA");
                WriteInteger(writer, "n", rsa.Modulus);
            }
            else
            {
                var point = ((ECPublicKeyParameters)key).Q.Normalize();
                writer.WriteString(propertyName: "crv", value: DefinitionSecretVocabulary.Token(CurveName(policy)));
                writer.WriteString(propertyName: "kty", value: "EC");
                WriteInteger(writer, "x", point.AffineXCoord.ToBigInteger(), CoordinateBytes(policy));
                WriteInteger(writer, "y", point.AffineYCoord.ToBigInteger(), CoordinateBytes(policy));
            }
            writer.WriteEndObject();
        }
        return Base64Url.EncodeToString(SHA256.HashData(publicMembers.WrittenSpan));
    }

    private static bool ValidateSet(DefinitionSecretSpecification policy, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !UniqueMembers(root)
            || !root.TryGetProperty("keys", out JsonElement keys) || keys.ValueKind != JsonValueKind.Array
            || keys.GetArrayLength() is < 1 or > 16) return false;
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement key in keys.EnumerateArray())
        {
            if (!AdmitIdentity(key, identities) || !ValidateKey(policy, key, extensions: true)) return false;
        }
        return true;
    }

    private static bool AdmitIdentity(JsonElement key, HashSet<string> identities)
    {
        if (key.ValueKind != JsonValueKind.Object || !key.TryGetProperty("kid", out JsonElement identifier)
            || identifier.ValueKind != JsonValueKind.String
            || identifier.GetString() is not { Length: > 0 and <= 256 } kid
            || string.IsNullOrWhiteSpace(kid) || kid.Any(char.IsControl) || !identities.Add(kid))
            return false;
        return !key.TryGetProperty("use", out JsonElement use) || use.GetString() == "sig";
    }

    private static bool UniqueMembers(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
            return value.EnumerateArray().All(UniqueMembers);
        if (value.ValueKind != JsonValueKind.Object) return true;
        var names = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(member => names.Add(member.Name) && UniqueMembers(member.Value));
    }
}
