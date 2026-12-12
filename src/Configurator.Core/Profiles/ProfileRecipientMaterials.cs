namespace Configurator.Core.Profiles;

using System.Security.Cryptography;

/// <summary>Validates recipient routing before copying any portable material into a sealing operation.</summary>
internal static class ProfileRecipientMaterials
{
    internal static void Validate(Guid profileId, Guid? deviceId, int portableCount, Guid? deviceBoundAcknowledgement)
    {
        int maximumPortable = ProfileContainerPolicy.MaximumRecipients - (deviceId is null ? 0 : 1);
        if (deviceId == Guid.Empty || portableCount < 0 || portableCount > maximumPortable ||
            (portableCount == 0 && deviceId is null))
            throw new ProfileException(ProfileFailureCode.LimitExceeded);
        if (portableCount == 0 && deviceBoundAcknowledgement != profileId)
            throw new ProfileRecoveryException(ProfileRecoveryFailure.DeviceBoundAcknowledgementRequired);
    }

    // The caller clears the partially populated buffer array even when a later recipient is invalid.
    internal static ReadOnlyMemory<byte>[] Copy(IReadOnlyList<ReadOnlyMemory<byte>> portableRecipients, byte[][] owned)
    {
        var materials = new ReadOnlyMemory<byte>[owned.Length];
        for (int index = 0; index < owned.Length; index++)
        {
            ReadOnlyMemory<byte> supplied = portableRecipients[index];
            if (supplied.Length is 0 or > ProfileContainerPolicy.MaximumPassphraseUtf8Bytes)
                throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
            owned[index] = supplied.ToArray();
            materials[index] = owned[index];
        }
        return materials;
    }

    internal static void Clear(byte[][] owned)
    {
        foreach (byte[]? material in owned)
            if (material is not null) CryptographicOperations.ZeroMemory(material);
    }
}
