namespace Configurator.Artifacts.Profiles;

using System.Security.Cryptography;

/// <summary>The OS boundary completes only after physical native work and cleanup finish.</summary>
internal interface IOsKeyringNative
{
    ValueTask<OsKeyringNativeResult> LookupAsync(Guid id, OsKeyringPurpose purpose, CancellationToken cancellationToken);
    ValueTask<OsKeyringNativeResult> CreateAsync(Guid id, OsKeyringPurpose purpose,
        ReadOnlyMemory<byte> canonicalUtf8, CancellationToken cancellationToken);
}

internal sealed class OsKeyringNativeResult(OsKeyringStatus status, byte[]? value = null,
    OsKeyringCreation creation = OsKeyringCreation.NotAttempted) : IDisposable
{
    internal OsKeyringStatus Status { get; } = status;
    internal byte[]? Value { get; } = value;
    internal OsKeyringCreation Creation { get; } = creation;
    public void Dispose()
    {
        if (Value is not null) CryptographicOperations.ZeroMemory(Value);
    }
}
