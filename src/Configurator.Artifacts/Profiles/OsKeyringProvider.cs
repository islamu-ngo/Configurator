namespace Configurator.Artifacts.Profiles;

using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;

/// <summary>
/// One nonqueued process owner admits native work. Cancellation never abandons native work or
/// releases its permit early. Unsupported hosts refuse without another persistence mechanism.
/// </summary>
public sealed class OsKeyringProvider : IOsKeyringProvider
{
    private static readonly SemaphoreSlim Work = new(initialCount: 1, maxCount: 1);
    private readonly IOsKeyringNative? _native;

    public OsKeyringProvider() : this(OperatingSystem.IsLinux() ? new LinuxLibSecretKeyringProvider()
        : OperatingSystem.IsWindows() ? WindowsCredentialKeyringProvider.CreateNative()
        : OperatingSystem.IsMacOS() ? MacOsKeychainProvider.CreateNative() : null)
    { }
    internal OsKeyringProvider(IOsKeyringNative? native) => _native = native;

    public ValueTask<OsKeyringResult> LookupAsync(Guid keyId, OsKeyringPurpose purpose, CancellationToken cancellationToken = default) =>
        ExecuteAsync(keyId, purpose, creating: false, cancellationToken);

    public ValueTask<OsKeyringResult> CreateAsync(OsKeyringPurpose purpose, CancellationToken cancellationToken = default) =>
        ExecuteAsync(Guid.Empty, purpose, creating: true, cancellationToken);

    private async ValueTask<OsKeyringResult> ExecuteAsync(Guid id, OsKeyringPurpose purpose,
        bool creating, CancellationToken cancellationToken)
    {
        OsKeyringResult Refuse(OsKeyringStatus status) => new(status, id, purpose, OsKeyringCreation.NotAttempted);
        if (!Enum.IsDefined(purpose) || (!creating && id == Guid.Empty)) return Refuse(OsKeyringStatus.InvalidRequest);
        if (_native is null) return Refuse(OsKeyringStatus.UnsupportedPlatform);
        if (cancellationToken.IsCancellationRequested) return Refuse(OsKeyringStatus.Cancelled);
        if (!Work.Wait(0, CancellationToken.None)) return Refuse(OsKeyringStatus.Busy);
        try
        {
            return await ExecuteAdmittedAsync(_native, id, purpose, creating, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        finally { Work.Release(); }
    }

    private static async ValueTask<OsKeyringResult> ExecuteAdmittedAsync(IOsKeyringNative provider, Guid id,
        OsKeyringPurpose purpose, bool creating, CancellationToken cancellationToken)
    {
        byte[]? key = null;
        byte[]? encoded = null;
        bool submitted = false;
        OsKeyringResult Failed(OsKeyringStatus status) => submitted
            ? new(OsKeyringStatus.CreationUncertain, id, purpose, OsKeyringCreation.Uncertain)
            : new(status, id, purpose, OsKeyringCreation.NotAttempted);
        try
        {
            if (cancellationToken.IsCancellationRequested) return Failed(OsKeyringStatus.Cancelled);
            if (creating)
            {
                id = Guid.NewGuid();
                key = RandomNumberGenerator.GetBytes(32);
                encoded = new byte[44];
                Base64.EncodeToUtf8(key, encoded, out _, out _);
            }
            submitted = creating;
            using OsKeyringNativeResult native = creating
                ? await provider.CreateAsync(id, purpose, encoded!, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)
                : await provider.LookupAsync(id, purpose, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            return AdoptResult(native, id, purpose, key, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return Failed(OsKeyringStatus.Cancelled);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            System.Runtime.InteropServices.ExternalException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // Containment reason: Refuse failed provider calls without exposing native details or denying a creation that may have been submitted.
            return Failed(OsKeyringStatus.Unavailable);
        }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            if (encoded is not null) CryptographicOperations.ZeroMemory(encoded);
        }
    }

    private static OsKeyringResult AdoptResult(OsKeyringNativeResult native, Guid id, OsKeyringPurpose purpose,
        byte[]? createdKey, CancellationToken cancellationToken)
    {
        OsKeyringResult Refuse(OsKeyringStatus status) => new(status, id, purpose, native.Creation);
        if (native.Creation == OsKeyringCreation.Uncertain)
            return Refuse(OsKeyringStatus.CreationUncertain);
        if (cancellationToken.IsCancellationRequested)
            return Refuse(OsKeyringStatus.Cancelled);
        if (native.Status != OsKeyringStatus.Success) return Refuse(native.Status);
        if (createdKey is not null)
            return new(OsKeyringStatus.Success, id, purpose, native.Creation, new OsKeyringSecretLease(id, purpose, createdKey));

        byte[] key = new byte[32];
        byte[] encoded = new byte[44];
        try
        {
            if (!TryDecodeCanonical(value: native.Value, key: key, encoded: encoded))
                return new(OsKeyringStatus.InvalidValue, id, purpose, OsKeyringCreation.NotAttempted);
            return new(OsKeyringStatus.Success, id, purpose, native.Creation, new OsKeyringSecretLease(id, purpose, key));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(encoded);
        }
    }

    private static bool TryDecodeCanonical(byte[]? value, byte[] key, byte[] encoded)
    {
        if (value is not { Length: 44 } ||
            Base64.DecodeFromUtf8(value, key, out int consumed, out int written) != OperationStatus.Done ||
            consumed != 44 || written != 32)
            return false;
        Base64.EncodeToUtf8(key, encoded, out _, out _);
        return encoded.AsSpan().SequenceEqual(value);
    }
}
