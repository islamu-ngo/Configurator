using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Configurator.Artifacts;

/// <summary>
/// Linux-only descriptor-relative, create-only publication. Private staging is
/// anonymous: no replaceable temporary pathname ever identifies its bytes.
/// </summary>
[SupportedOSPlatform("linux")]
internal static partial class UnixProtectedArtifactWriter
{
    private const int CurrentDirectory = -100;
    private static readonly (int Directory, int AnonymousFile) OpenFlags =
        GetOpenFlags(RuntimeInformation.ProcessArchitecture);
    private const int EmptyPath = 0x1000;
    private const int NoFollow = 0x100;
    private const int FollowDescriptorLink = 0x400;
    private const uint BasicStats = 0x7ff;
    private const uint OwnerOnly = 0x180;

    /// <summary>Returns the Linux open flags for a packaged process architecture.</summary>
    internal static (int Directory, int AnonymousFile) GetOpenFlags(Architecture architecture) =>
        architecture switch
        {
            Architecture.Arm64 => (0x4000 | 0x8000 | 0x80000, 0x404000 | 0x80000 | 2),
            Architecture.X64 => (0x10000 | 0x20000 | 0x80000, 0x410000 | 0x80000 | 2),
            _ => throw new PlatformNotSupportedException()
        };

    internal static async Task<ProtectedArtifactPreparation> PrepareAsync(
        string targetPath, ReadOnlyMemory<byte> bytes, Action? beforeVerification, CancellationToken cancellationToken)
    {
        SafeFileHandle? parent = null;
        SafeFileHandle? staged = null;
        try
        {
            string target = Path.GetFullPath(targetPath);
            string directory = Path.GetDirectoryName(target) ?? string.Empty;
            string name = Path.GetFileName(target);
            parent = name.Length == 0 ? null : OpenDirectoryChain(directory);
            if (parent is null)
                return ProtectedArtifactPreparation.Rejected(ProtectedArtifactStatus.UnsafeTarget);
            FileIdentity initialParent = Inspect(parent);
            ProtectedArtifactStatus? existing = ExistingTarget(parent, name);
            if (existing.HasValue)
                return ProtectedArtifactPreparation.Rejected(existing.Value);

            staged = OpenAnonymousFile(parent);
            if (staged is null)
                return ProtectedArtifactPreparation.Rejected(ProtectedArtifactStatus.IoFailure);
            if (!await WriteAndVerifyAsync(staged, bytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
                return ProtectedArtifactPreparation.Rejected(ProtectedArtifactStatus.PermissionDenied);

            ProtectedArtifactPreparation preparation = CreatePreparation(
                directory: directory, name: name, parent, initialParent, staged, bytes.Length, beforeVerification);
            parent = null;
            staged = null;
            return preparation;
        }
        catch (UnauthorizedAccessException)
        {
            return ProtectedArtifactPreparation.Rejected(ProtectedArtifactStatus.PermissionDenied);
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException)
        {
            // Containment reason: Reject staging I/O and unsupported file operations with an IoFailure receipt rather than native exception details.
            return ProtectedArtifactPreparation.Rejected(ProtectedArtifactStatus.IoFailure);
        }
        catch (ArgumentException)
        {
            return ProtectedArtifactPreparation.Rejected(ProtectedArtifactStatus.InvalidRequest);
        }
        finally
        {
            staged?.Dispose();
            parent?.Dispose();
        }
    }

    private static SafeFileHandle? OpenAnonymousFile(SafeFileHandle parent)
    {
        int descriptor = OpenAt(parent, ".", OpenFlags.AnonymousFile, OwnerOnly);
        return descriptor < 0 ? null : new SafeFileHandle((IntPtr)descriptor, ownsHandle: true);
    }

    private static async Task<bool> WriteAndVerifyAsync(
        SafeFileHandle staged, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        if (ChangeMode(staged, OwnerOnly) != 0 || !IsPrivateFile(Inspect(staged), 0))
            return false;

        await RandomAccess.WriteAsync(staged, bytes, 0, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        cancellationToken.ThrowIfCancellationRequested();
        RandomAccess.FlushToDisk(staged);
        cancellationToken.ThrowIfCancellationRequested();
        return IsPrivateFile(Inspect(staged), bytes.Length);
    }

    private static ProtectedArtifactPreparation CreatePreparation(
        string directory, string name, SafeFileHandle ownedParent, FileIdentity initialParent,
        SafeFileHandle ownedStaging, int length, Action? beforeVerification)
    {
        return new ProtectedArtifactPreparation((token, establishInstallation) =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Commit(directory: directory, name: name, ownedParent, initialParent, ownedStaging,
                length, establishInstallation: establishInstallation, beforeVerification: beforeVerification));
        }, () =>
        {
            ownedStaging.Dispose();
            ownedParent.Dispose();
        });
    }

    private static ProtectedArtifactCommitResult Commit(
        string directory, string name, SafeFileHandle parent, FileIdentity initialParent,
        SafeFileHandle staged, int length, Action establishInstallation, Action? beforeVerification)
    {
        bool installationEstablished = false;
        try
        {
            using SafeFileHandle? current = OpenDirectoryChain(directory);
            if (current is null)
                return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsafeTarget);
            if (!Inspect(current).SameFile(initialParent))
                return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.TargetChanged);
            if (!IsTrustedDirectory(Inspect(parent), final: true))
                return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsafeTarget);
            FileIdentity prepared = Inspect(staged);
            if (!IsPrivateFile(prepared, length))
                return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.PermissionDenied);

            ProtectedArtifactStatus? failure = Install(staged: staged, parent: parent, name,
                establishInstallation, ref installationEstablished);
            if (failure.HasValue)
                return ProtectedArtifactCommitResult.NotInstalled(failure.Value);

            beforeVerification?.Invoke();
            return VerifyInstallation(parent, name, prepared, length);
        }
        catch (IOException)
        {
            return installationEstablished ? ProtectedArtifactCommitResult.InstalledUnverified()
                : ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.IoFailure);
        }
    }

    private static ProtectedArtifactCommitResult VerifyInstallation(
        SafeFileHandle parent, string name, FileIdentity prepared, int length)
    {
        if (StatAt(parent, name, NoFollow, BasicStats, out FileIdentity installed) != 0
            || !installed.SameFile(prepared) || !IsPrivateFile(installed, length))
            return ProtectedArtifactCommitResult.InstalledUnverified();
        return ProtectedArtifactCommitResult.InstalledVerified();
    }

    private static ProtectedArtifactStatus? Install(
        SafeFileHandle staged, SafeFileHandle parent, string name, Action establishInstallation, ref bool installationEstablished)
    {
        // linkat follows only our procfs descriptor, not an operator pathname.
        // The kernel installs that inode iff the destination is still absent.
        bool addedRef = false;
        staged.DangerousAddRef(ref addedRef);
        try
        {
            string descriptorPath = "/proc/self/fd/" + staged.DangerousGetHandle()
                .ToInt64().ToString(CultureInfo.InvariantCulture);
            if (LinkAt(CurrentDirectory, descriptorPath, parent, name, FollowDescriptorLink) != 0)
                return Marshal.GetLastPInvokeError() == 17
                    ? ProtectedArtifactStatus.TargetChanged : ProtectedArtifactStatus.IoFailure;
            installationEstablished = true;
            establishInstallation();
            return null;
        }
        finally
        {
            if (addedRef)
                staged.DangerousRelease();
        }
    }

    private static SafeFileHandle? OpenDirectoryChain(string directory)
    {
        if (!Path.IsPathFullyQualified(directory))
            return null;
        int descriptor = OpenRoot("/", OpenFlags.Directory, 0);
        if (descriptor < 0)
            return null;
        SafeFileHandle? current = new((IntPtr)descriptor, ownsHandle: true);
        try
        {
            if (!IsTrustedDirectory(Inspect(current), directory == "/"))
                return null;
            string[] segments = directory.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int index = 0; index < segments.Length; index++)
            {
                int next = OpenAt(current, segments[index], OpenFlags.Directory, 0);
                if (next < 0)
                    return null;
                SafeFileHandle toDispose = current;
                current = new SafeFileHandle((IntPtr)next, ownsHandle: true);
                toDispose.Dispose();
                if (!IsTrustedDirectory(Inspect(current), index == segments.Length - 1))
                    return null;
            }
            SafeFileHandle result = current;
            current = null;
            return result;
        }
        finally
        {
            current?.Dispose();
        }
    }

    internal static readonly uint CurrentEffectiveUserId = GetEffectiveUserId();

    private static uint GetEffectiveUserId() => EffectiveUserId();

    private static bool IsTrustedDirectory(FileIdentity identity, bool final) =>
        (identity.Mode & 0xf000) == 0x4000
        && (identity.UserId == 0 || identity.UserId == CurrentEffectiveUserId)
        && ((identity.Mode & 0x12) == 0
            || (!final && identity.UserId == 0 && (identity.Mode & 0x200) != 0));

    private static bool IsPrivateFile(FileIdentity identity, int length) =>
        identity.UserId == CurrentEffectiveUserId
        && identity.Mode == (0x8000 | OwnerOnly)
        && identity.Size == (ulong)length;

    private static FileIdentity Inspect(SafeFileHandle handle)
    {
        if (StatAt(handle, string.Empty, EmptyPath, BasicStats, out FileIdentity identity) != 0
            || (identity.Mask & 0x31b) != 0x31b)
            throw new IOException("protected-output-stat-failed");
        return identity;
    }

    private static ProtectedArtifactStatus? ExistingTarget(SafeFileHandle parent, string name)
    {
        if (StatAt(parent, name, NoFollow, BasicStats, out FileIdentity target) == 0)
            return (target.Mode & 0xf000) == 0x8000
                ? ProtectedArtifactStatus.TargetExists : ProtectedArtifactStatus.UnsafeTarget;
        return Marshal.GetLastPInvokeError() == 2 ? null : ProtectedArtifactStatus.UnsafeTarget;
    }

    // statx has a fixed, architecture-independent Linux ABI.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct FileIdentity
    {
        [FieldOffset(0)] internal uint Mask;
        [FieldOffset(20)] internal uint UserId;
        [FieldOffset(28)] internal ushort Mode;
        [FieldOffset(32)] internal ulong Inode;
        [FieldOffset(40)] internal ulong Size;
        [FieldOffset(136)] internal uint DeviceMajor;
        [FieldOffset(140)] internal uint DeviceMinor;

        internal readonly bool SameFile(FileIdentity other) =>
            Inode == other.Inode && DeviceMajor == other.DeviceMajor && DeviceMinor == other.DeviceMinor;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int OpenRoot(string path, int flags, uint mode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "openat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int OpenAt(SafeFileHandle directory, string path, int flags, uint mode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int StatAt(SafeFileHandle directory, string path, int flags, uint mask, out FileIdentity identity);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "linkat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int LinkAt(int sourceDirectory, string source, SafeFileHandle directory, string target, int flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "fchmod", SetLastError = true)]
    private static partial int ChangeMode(SafeFileHandle file, uint mode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint EffectiveUserId();
}
