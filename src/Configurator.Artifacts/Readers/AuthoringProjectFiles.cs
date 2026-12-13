namespace Configurator.Artifacts.Composition;

using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core.Composition;
using Configurator.Core.Definitions.Authoring;
using Microsoft.Win32.SafeHandles;
using static LinuxDirectoryInterop;

/// <summary>One operation's private native manifest. No directory listing, discovery or writes.</summary>
internal sealed class AuthoringProjectFiles : IDisposable
{
    private readonly string _rootDirectory;
    private readonly SafeFileHandle _root;
    private readonly NativeIdentity _rootIdentity;
    private readonly CompositionDirectoryLimits _limits = new();
    private readonly Dictionary<string, NativeIdentity> _directories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _spellings = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(uint, uint, ulong)> _fileIds = [];
    private readonly List<Observation> _files = [];
    private int _remaining = Math.Min(val1: CompositionLimits.DefaultAggregateSourceBytes,
        val2: new CompositionDirectoryLimits().AggregateDirectoryBytes);

    internal AuthoringProjectFiles(string rootDirectory, int? maximumBytes = null)
    {
        if (maximumBytes is { } maximum) _remaining = Math.Min(val1: _remaining, val2: maximum);
        _rootDirectory = rootDirectory;
        _root = OpenProjectRoot(rootDirectory);
        try { _rootIdentity = NativeIdentity.ReadHandle(_root); }
        catch
        {
            // Containment reason: Close the project root if reading its identity fails before the constructor can transfer ownership.
            _root.Dispose(); throw;
        }
    }

    internal string Validate(string declared)
    {
        if (!declared.StartsWith("./", StringComparison.Ordinal) || declared.Length - 2 > _limits.RelativePathCharacters)
            throw new CompositionException(CompositionFailureCode.UnsafePath);
        string path = declared[2..];
        string[] parts = path.Split('/');
        if (parts.Length > _limits.PathDepth) throw new CompositionException(CompositionFailureCode.LimitExceeded);
        string prefix = "";
        foreach (string part in parts)
        {
            if (IsUnsafeComponent(part))
                throw new CompositionException(CompositionFailureCode.UnsafePath);
            prefix = prefix.Length == 0 ? part : prefix + "/" + part;
            string key = prefix.Normalize(NormalizationForm.FormC);
            if (_spellings.TryGetValue(key, out string? previous) && previous != prefix)
                throw new CompositionException(CompositionFailureCode.PathCollision);
            _spellings[key] = prefix;
        }
        return path;
    }

    private static bool IsUnsafeComponent(string part) =>
        part is "" or "." or ".." || part.StartsWith('~') ||
        part.Any(c => char.IsControl(c) || c is ':' or '\\' or '%' or '*' or '?' or '[' or ']');

    internal async ValueTask<ImmutableArray<byte>> CaptureAsync(string path, bool isRoot, CancellationToken token)
    {
        using var parent = Parent(_root, path, recheck: false, token);
        var directory = parent ?? _root;
        string name = Path.GetFileName(path);
        using var file = OpenFile(_root, path, directory, out var before);
        if (!_fileIds.Add((before.DeviceMajor, before.DeviceMinor, before.Inode)))
            throw new CompositionException(CompositionFailureCode.PathCollision);
        if ((!isRoot && before.Size > _limits.PerFileBytes) || before.Size > _remaining)
            throw new CompositionException(CompositionFailureCode.LimitExceeded);
        _remaining -= checked((int)before.Size);
        byte[] bytes = new byte[checked((int)before.Size)];
        using var stream = new FileStream(file, FileAccess.Read);
        try { await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(continueOnCapturedContext: false); }
        catch (EndOfStreamException) { throw Changed(); }
        CheckEnd(stream, directory, name, file, before);
        _files.Add(new(path, before, SHA256.HashData(bytes)));
        // The freshly allocated array transfers to the plan; no mutable alias is retained.
        return ImmutableCollectionsMarshal.AsImmutableArray(bytes);
    }

    internal void RequireProjectRootSize(int size)
    {
        if (size > _limits.PerFileBytes) throw new CompositionException(CompositionFailureCode.LimitExceeded);
    }

    internal ImmutableArray<AuthoringProjectFileHash> CaptureHashes() =>
        [.. _files.Select(static file =>
            new AuthoringProjectFileHash(LogicalName: file.Path, Sha256: Convert.ToHexStringLower(file.Digest)))];

    internal async ValueTask RecheckAsync(CancellationToken token)
    {
        using var root = OpenProjectRoot(_rootDirectory);
        RequireSameDirectory(left: _rootIdentity, right: NativeIdentity.ReadHandle(root));
        byte[] block = new byte[16_384];
        foreach (var observation in _files)
        {
            token.ThrowIfCancellationRequested();
            using var parent = Parent(root, observation.Path, recheck: true, token);
            var directory = parent ?? root;
            string name = Path.GetFileName(observation.Path);
            using var file = OpenFile(root, observation.Path, directory, out var identity);
            if (!observation.Identity.StableEquals(identity)) throw Changed();
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var stream = new FileStream(file, FileAccess.Read);
            long remaining = observation.Identity.Size;
            while (remaining > 0)
            {
                int count = (int)Math.Min(val1: block.Length, val2: remaining);
                await stream.ReadExactlyAsync(block.AsMemory(start: 0, length: count), token).ConfigureAwait(continueOnCapturedContext: false);
                digest.AppendData(block, offset: 0, count: count);
                remaining -= count;
            }
            CheckEnd(stream, directory, name, file, identity);
            if (!observation.Digest.AsSpan().SequenceEqual(digest.GetHashAndReset())) throw Changed();
        }
        using var finalRoot = OpenProjectRoot(_rootDirectory);
        RequireSameDirectory(left: _rootIdentity, right: NativeIdentity.ReadHandle(finalRoot));
    }

    private SafeFileHandle? Parent(SafeFileHandle root, string path, bool recheck, CancellationToken token)
    {
        // Single-component no-follow stats are performed only relative to such verified parent handles.
        SafeFileHandle? current = null;
        try
        {
            string[] parts = path.Split('/');
            string prefix = "";
            for (int i = 0; i < parts.Length - 1; i++)
            {
                token.ThrowIfCancellationRequested();
                prefix = i == 0 ? parts[i] : prefix + "/" + parts[i];
                var next = NativeMethods.OpenRelative(current ?? root, parts[i], RelativeOpenMode.Directory);
                current?.Dispose();
                current = next;
                var identity = NativeIdentity.ReadHandle(current);
                if (_directories.TryGetValue(prefix, out var previous)) RequireSameDirectory(left: previous, right: identity);
                else if (recheck) throw Changed();
                else if (_directories.Count >= _limits.Directories) throw new CompositionException(CompositionFailureCode.LimitExceeded);
                else _directories.Add(prefix, identity);
            }
            var result = current;
            current = null;
            return result;
        }
        finally { current?.Dispose(); }
    }

    private static SafeFileHandle OpenFile(SafeFileHandle root, string path, SafeFileHandle parent, out NativeIdentity identity)
    {
        var named = NativeIdentity.ReadRelative(parent, Path.GetFileName(path));
        if (!named.IsRegularFile || named.LinkCount != 1) throw new CompositionException(CompositionFailureCode.UnsafeEntry);
        // Resolve the full path beneath the original root, not just beneath a previously opened parent.
        var file = NativeMethods.OpenRelative(root, path, RelativeOpenMode.NonBlockingFile);
        try
        {
            identity = NativeIdentity.ReadHandle(file);
            if (!identity.StableEquals(named)) throw Changed();
            return file;
        }
        catch
        {
            // Containment reason: Close the opened entry if its identity cannot be verified before returning the handle.
            file.Dispose(); throw;
        }
    }

    private static void CheckEnd(FileStream stream, SafeFileHandle directory, string name, SafeFileHandle file,
        NativeIdentity identity)
    {
        if (stream.ReadByte() != -1 || !identity.StableEquals(NativeIdentity.ReadHandle(file)) ||
            !identity.StableEquals(NativeIdentity.ReadRelative(directory, name))) throw Changed();
    }

    private static SafeFileHandle OpenProjectRoot(string path)
    {
        // Trusted explicit absolute entry; resolve its parent from '/', not via a path-following open().
        // Mounts on the way to the project root are allowed. Once at root, mount crossings are not.
        using var slash = NativeMethods.OpenRoot("/");
        return NativeMethods.OpenRelative(slash, path.Length == 1 ? "." : path[1..], RelativeOpenMode.DirectoryAcrossMounts);
    }

    private static void RequireSameDirectory(NativeIdentity left, NativeIdentity right)
    {
        // Directory content timestamps/size can reflect *undeclared* siblings, which are not inputs.
        if (!right.IsDirectory || left.DeviceMajor != right.DeviceMajor || left.DeviceMinor != right.DeviceMinor ||
            left.Inode != right.Inode || left.Mode != right.Mode || left.UserId != right.UserId || left.GroupId != right.GroupId)
            throw Changed();
    }

    public void Dispose() => _root.Dispose();
    private static CompositionException Changed() => new(CompositionFailureCode.SourceChanged);
    private sealed record Observation(string Path, NativeIdentity Identity, byte[] Digest);
}
