namespace Configurator.Artifacts.Profiles;

using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Profiles;

public enum ProfileRecipientMethod { PortablePassphrase, DeviceKey }

/// <summary>An unverified routing choice bound to the exact stored ciphertext inspected by the roster.</summary>
public sealed class ProfileRecipientChoice
{
    internal ProfileRecipientChoice(ProfileRevisionDescriptor revision, ArtifactDigest digest, int slot,
        ProfileRecipientMethod method, int ordinal, int methodCount)
    {
        Revision = revision;
        Digest = digest;
        Slot = slot;
        Method = method;
        Ordinal = ordinal;
        MethodCount = methodCount;
    }

    internal ProfileRevisionDescriptor Revision { get; }
    internal ArtifactDigest Digest { get; }
    internal int Slot { get; }
    public ProfileRecipientMethod Method { get; }
    public int Ordinal { get; }
    public int MethodCount { get; }
}

public static class ProfileRecipientRoster
{
    /// <summary>Lists bounded, unauthenticated recipient methods without using any credentials.</summary>
    public static async ValueTask<IReadOnlyList<ProfileRecipientChoice>> ReadAsync(IProfileVaultStore store,
        ProfileRevisionDescriptor revision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(revision);
        if (revision.Kind != ProfileFileKind.Encrypted) return [];
        byte[] buffer = await store.ReadAsync(revision, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Guid?[] routes = Classify(buffer);
            ArtifactDigest digest = ArtifactDigest.Compute(buffer);
            int portableCount = routes.Count(route => route is null);
            int portable = 0, device = 0;
            return Array.AsReadOnly(routes.Select((route, slot) => route is null
                ? new ProfileRecipientChoice(revision, digest, slot, ProfileRecipientMethod.PortablePassphrase, ordinal: ++portable, methodCount: portableCount)
                : new ProfileRecipientChoice(revision, digest, slot, ProfileRecipientMethod.DeviceKey, ordinal: ++device, methodCount: routes.Length - portableCount)).ToArray());
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    internal static Guid? Verify(ReadOnlyMemory<byte> buffer, ProfileRecipientChoice choice)
    {
        if (buffer.Length != choice.Revision.Length || ArtifactDigest.Compute(buffer.Span) != choice.Digest)
            throw new ProfileRecoveryException(ProfileRecoveryFailure.CiphertextMismatch);
        Guid?[] routes = Classify(buffer);
        if (choice.Slot >= routes.Length) throw new ProfileRecoveryException(ProfileRecoveryFailure.MissingRecipient);
        Guid? key = routes[choice.Slot];
        if (key.HasValue != (choice.Method == ProfileRecipientMethod.DeviceKey))
            throw new ProfileException(ProfileFailureCode.InvalidContainer);
        return key;
    }

    private static Guid?[] Classify(ReadOnlyMemory<byte> buffer)
    {
        int count = ProfileContainerPolicy.Admit(buffer);
        using JsonDocument document = JsonDocument.Parse(buffer);
        JsonElement root = document.RootElement;
        bool general = root.TryGetProperty("recipients", out JsonElement recipients);
        var keys = new HashSet<Guid>();
        var routes = new Guid?[count];
        for (int slot = 0; slot < count; slot++)
        {
            JsonElement header = (general ? recipients[slot] : root).GetProperty("header");
            if (!header.TryGetProperty("kid", out JsonElement label)) continue;
            if (!Guid.TryParseExact(input: label.GetString(), format: "N", out Guid key) || key == Guid.Empty || !keys.Add(key))
                throw new ProfileException(ProfileFailureCode.InvalidContainer);
            routes[slot] = key;
        }
        return routes;
    }
}
