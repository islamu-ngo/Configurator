namespace Configurator.Artifacts.Profiles;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core.Profiles;
using Jose;

/// <summary>Translates admitted profile bytes and the selected recipient to and from the reviewed JWE format.</summary>
internal static class ProfileJwe
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly IJsonMapper Mapper = new StrictMapper();

    internal static Task<byte[]> EncryptAsync(byte[] ownedPayload, List<byte[]> materials,
        OsKeyringSecretLease? deviceRecipient, CancellationToken cancellationToken)
    {
        string? deviceMaterial = ReadDeviceMaterial(deviceRecipient);
        Guid? deviceRecipientId = deviceRecipient?.KeyId;
        return Task.Run(() => Encrypt(ownedPayload, materials, deviceMaterial, deviceRecipientId, cancellationToken),
            cancellationToken);
    }

    private static string? ReadDeviceMaterial(OsKeyringSecretLease? deviceRecipient)
    {
        if (deviceRecipient is null) return null;
        byte[] encodedKey = deviceRecipient.CopyRecipientUtf8();
        try { return StrictUtf8.GetString(encodedKey); }
        finally { CryptographicOperations.ZeroMemory(encodedKey); }
    }

    private static byte[] Encrypt(byte[] ownedPayload, List<byte[]> materials, string? deviceMaterial,
        Guid? deviceRecipientId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProfilePayloadCodec.Validate(ownedPayload);
        var recipients = materials.Select(material => new JweRecipient(
            JweAlgorithm.PBES2_HS512_A256KW, StrictUtf8.GetString(material),
            new Dictionary<string, object> { ["p2c"] = ProfileContainerPolicy.Iterations })).ToList();
        if (deviceMaterial is not null)
            recipients.Insert(0, new JweRecipient(JweAlgorithm.PBES2_HS512_A256KW, deviceMaterial,
                new Dictionary<string, object>
                {
                    ["p2c"] = ProfileContainerPolicy.Iterations,
                    ["kid"] = deviceRecipientId!.Value.ToString("N")
                }));
        string encoded = JWE.EncryptBytes(ownedPayload, recipients, JweEncryption.A256GCM,
            extraProtectedHeaders: new Dictionary<string, object> { ["typ"] = "cfgvault" },
            settings: Settings());
        byte[] container = StrictUtf8.GetBytes(encoded);
        try
        {
            _ = ProfileContainerPolicy.Admit(container);
            return container;
        }
        catch
        {
            // Containment reason: Wipe a newly encoded container if admission fails before ownership transfers to the caller.
            CryptographicOperations.ZeroMemory(container);
            throw;
        }
    }

    internal static UnlockedProfile Decrypt(byte[] ownedContainer, int recipientIndex, byte[] material,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int count = ProfileContainerPolicy.Admit(ownedContainer);
        if (recipientIndex < 0 || recipientIndex >= count)
            throw new ProfileException(ProfileFailureCode.InvalidContainer);
        string encoded = StrictUtf8.GetString(ownedContainer);
        var token = JWE.Headers(encoded, Settings());
        token.Recipients.RemoveRange(index: recipientIndex + 1, count: token.Recipients.Count - recipientIndex - 1);
        token.Recipients.RemoveRange(index: 0, count: recipientIndex);
        string selected = token.AsString(Mapper);
        using (JsonDocument original = JsonDocument.Parse(ownedContainer))
        using (JsonDocument filtered = JsonDocument.Parse(selected))
        {
            if (original.RootElement.GetProperty("protected").GetString() !=
                filtered.RootElement.GetProperty("protected").GetString())
                throw new ProfileException(ProfileFailureCode.InvalidContainer);
        }
        byte[] plaintext;
        try
        {
            plaintext = JWE.Decrypt(selected, StrictUtf8.GetString(material),
                JweAlgorithm.PBES2_HS512_A256KW, JweEncryption.A256GCM, Settings()).PlaintextBytes;
        }
        catch (Exception exception) when (exception is JoseException or CryptographicException)
        {
            // Containment reason: Report decryption failure without forwarding JOSE or cryptographic exception details.
            throw new ProfileException(ProfileFailureCode.AuthenticationFailed);
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ProfilePayloadCodec.Admit(plaintext);
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    internal static Guid ReadDeviceRecipientId(byte[] container, int recipientIndex)
    {
        int count = ProfileContainerPolicy.Admit(container);
        if (recipientIndex < 0 || recipientIndex >= count)
            throw new ProfileException(ProfileFailureCode.InvalidContainer);
        var token = JWE.Headers(StrictUtf8.GetString(container), Settings());
        if (!token.Recipients[recipientIndex].Header.TryGetValue("kid", out object? label) ||
            label is not string text || !Guid.TryParseExact(input: text, format: "N", out Guid keyId) || keyId == Guid.Empty)
            throw new OsKeyringException(OsKeyringStatus.InvalidRequest);
        return keyId;
    }

    private static JwtSettings Settings() => new JwtSettings().RegisterMapper(Mapper).RegisterJwa(
        JweAlgorithm.PBES2_HS512_A256KW,
        new Pbse2HmacShaKeyManagementWithAesKeyWrap(256, new AesKeyWrapManagement(256),
            ProfileContainerPolicy.Iterations, ProfileContainerPolicy.Iterations));

    private sealed class StrictMapper : IJsonMapper
    {
        private readonly JsonMapper _mapper = new();
        public string Serialize(object value) => _mapper.Serialize(value);
        public T Parse<T>(string json)
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                MaxDepth = 8
            });
            return _mapper.Parse<T>(json);
        }
    }
}
