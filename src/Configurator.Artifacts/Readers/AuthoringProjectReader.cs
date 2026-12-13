namespace Configurator.Artifacts.Composition;

using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

internal sealed class AuthoringProjectReader(AuthoringProjectFiles files, HashSet<string>? reservedNames, CancellationToken token)
{
    private const int FileLimit = 64, EdgeLimit = 256, DepthLimit = 8;
    private static readonly SearchValues<char> SlugCharacters =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789-");
    private static readonly SearchValues<char> VersionCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789.-");
    private readonly Dictionary<string, Visit> _visits = new(StringComparer.Ordinal);
    private readonly List<AuthoringProjectSource> _sources = [];
    private readonly List<AuthoringProjectEdge> _edges = [];
    private readonly CompositionBudget _budget = new(CompositionLimits.Default);
    private int _declaredEdges;

    // The delegate belongs only to the native coordinator. Core's Merge takes plan, budget, token,
    // never this delegate, the manifest, a resolver, a pathname, a handle or a publication barrier.
    internal static async ValueTask<T> CompileAsync<T>(string entry,
        Func<AuthoringProjectPlan, CompositionBudget, CancellationToken, T> merge,
        ICompositionPublicationCommitBarrier barrier, CancellationToken cancellationToken)
        => await CompileAsync(entry, (plan, budget, _, _, token) => merge(plan, budget, token),
            barrier, reservedNames: null, maximumBytes: null, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);

    internal static async ValueTask<T> CompileAsync<T>(string entry,
        Func<AuthoringProjectPlan, CompositionBudget, AuthoringProjectFiles, ImmutableArray<string>, CancellationToken, T> merge,
        ICompositionPublicationCommitBarrier barrier, HashSet<string>? reservedNames, int? maximumBytes,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!OperatingSystem.IsLinux()) throw new CompositionException(CompositionFailureCode.UnsupportedFilesystem);
            _ = LinuxDirectoryInterop.GetOpenFlags(RuntimeInformation.ProcessArchitecture);
            if (!Path.IsPathFullyQualified(entry) || entry.Length > 4096 ||
                entry.Contains('\0', StringComparison.Ordinal) || Path.GetFullPath(entry) != entry)
                throw new CompositionException(CompositionFailureCode.UnsafePath);
            string name = Path.GetFileName(entry);
            var kind = Path.GetExtension(name) switch
            {
                ".yaml" or ".yml" => AuthoringProjectKind.Yaml,
                ".json" => AuthoringProjectKind.Json,
                _ => throw new CompositionException(CompositionFailureCode.UnsafePath)
            };
            if (!IsEntryStem(Path.GetFileNameWithoutExtension(name)))
                throw new CompositionException(CompositionFailureCode.UnsafePath);
            using var files = new AuthoringProjectFiles(Path.GetDirectoryName(entry)!, maximumBytes);
            var reader = new AuthoringProjectReader(files, reservedNames, cancellationToken);
            await reader.VisitAsync(files.Validate("./" + name), kind, AuthoringProjectSelection.Default, 0, null)
                .ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = merge(new([.. reader._sources], [.. reader._edges]), reader._budget,
                files, [.. reader._visits.Keys.Order(StringComparer.Ordinal)], cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await barrier.AwaitPublicationCommitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
            await RecheckAsync(files, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
            return candidate;
        }
        catch (OperationCanceledException) { throw new OperationCanceledException(cancellationToken); }
        catch (CompositionException ex) { throw new AuthoringProjectException(ex.Code); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Containment reason: Report missing native filesystem support without exposing loader details through the authoring API.
            throw new AuthoringProjectException(CompositionFailureCode.UnsupportedFilesystem);
        }
        catch (OverflowException) { throw new AuthoringProjectException(CompositionFailureCode.LimitExceeded); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Containment reason: Report file and path failures as InvalidSource without exposing the project location.
            throw new AuthoringProjectException(CompositionFailureCode.InvalidSource);
        }
    }

    private static bool IsEntryStem(string stem)
    {
        if (stem == "configurator") return true;
        if (stem.Length > 129) return false;
        // The Store supplies the authoritative slug/version split. The reader only validates
        // whether this component is eligible; it never interprets it as a software version.
        for (int separator = stem.IndexOf('-', StringComparison.Ordinal); separator > 0 && separator <= 64;
            separator = stem.IndexOf('-', separator + 1))
        {
            ReadOnlySpan<char> slug = stem.AsSpan(start: 0, length: separator);
            ReadOnlySpan<char> version = stem.AsSpan(separator + 1);
            if (IsVersionComponent(version) && slug[0] != '-' && slug[^1] != '-' &&
                !slug.ContainsAnyExcept(SlugCharacters)) return true;
        }
        return false;
    }

    private static bool IsVersionComponent(ReadOnlySpan<char> version) =>
        version.Length is >= 1 and <= 64 && char.IsAsciiLetterOrDigit(version[0]) &&
        char.IsAsciiLetterOrDigit(version[^1]) && !version.Contains("..", StringComparison.Ordinal) &&
        !version.ContainsAnyExcept(VersionCharacters);

    internal static async ValueTask RecheckAsync(AuthoringProjectFiles files, CancellationToken token)
    {
        try { await files.RecheckAsync(token).ConfigureAwait(continueOnCapturedContext: false); }
        catch (Exception ex) when (ex is CompositionException or IOException or UnauthorizedAccessException)
        {
            // Containment reason: Treat an unreadable recheck as SourceChanged, but give caller cancellation precedence.
            token.ThrowIfCancellationRequested();
            throw new AuthoringProjectException(CompositionFailureCode.SourceChanged);
        }
    }

    private async ValueTask<int> VisitAsync(string path, AuthoringProjectKind kind, AuthoringProjectSelection selection,
        int depth, DefinitionSourceSpan? declaringSpan)
    {
        token.ThrowIfCancellationRequested();
        if (_visits.TryGetValue(path, out var existing))
        {
            return existing.ReuseHeight(kind, selection, depth, declaringSpan);
        }
        if (depth > DepthLimit || _sources.Count >= FileLimit) throw Limit(declaringSpan);
        int ordinal = _sources.Count;
        _visits.Add(path, new(ordinal, kind, selection, -1));
        var bytes = await files.CaptureAsync(path, ordinal == 0, token).ConfigureAwait(continueOnCapturedContext: false);
        var parsed = AuthoringProjectDeclarations.Discover(ordinal, kind, bytes, _budget, EdgeLimit - _declaredEdges, token);
        // Keep the graph's per-file cap; a standalone root retains the document cap.
        if (ordinal == 0 && parsed.Includes.Length != 0) files.RequireProjectRootSize(bytes.Length);
        _declaredEdges += parsed.Includes.Length;
        _sources.Add(parsed.Source);
        int height = 0;
        for (int slot = 0; slot < parsed.Includes.Length; slot++)
        {
            int childHeight = await VisitIncludeAsync(parsed.Includes[slot], ordinal: ordinal, slot: slot, depth: depth)
                .ConfigureAwait(continueOnCapturedContext: false);
            height = Math.Max(val1: height, val2: 1 + childHeight);
        }
        _visits[path] = new(ordinal, kind, selection, height);
        return height;
    }

    private async ValueTask<int> VisitIncludeAsync(AuthoringProjectInclude include, int ordinal, int slot, int depth)
    {
        try
        {
            string target = files.Validate(include.Path);
            int slash = target.IndexOf('/', StringComparison.Ordinal);
            if (reservedNames?.Contains(slash < 0 ? target : target[..slash]) == true)
                throw new CompositionException(CompositionFailureCode.UnsafePath);
            int to = _visits.TryGetValue(target, out var visited) ? visited.Ordinal : _sources.Count;
            _edges.Add(new AuthoringProjectEdge
            {
                From = ordinal,
                Slot = slot,
                To = to,
                Selection = include.Selection,
                Span = include.Span
            });
            return await VisitAsync(target, include.Kind, include.Selection, depth + 1, include.Span)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (CompositionException ex) { throw new AuthoringProjectException(ex.Code, include.Span); }
    }

    private static AuthoringProjectException Limit(DefinitionSourceSpan? span) => new(CompositionFailureCode.LimitExceeded, span);
    private sealed record Visit(int Ordinal, AuthoringProjectKind Kind, AuthoringProjectSelection Selection, int Height)
    {
        internal int ReuseHeight(AuthoringProjectKind kind, AuthoringProjectSelection selection, int depth, DefinitionSourceSpan? declaringSpan)
        {
            if (Height < 0 || Kind != kind || !Selection.Equivalent(selection))
                throw new AuthoringProjectException(CompositionFailureCode.SourceConflict, declaringSpan);
            // A shallow first visit must not hide a deeper route through the same finished subtree.
            if (depth + Height > DepthLimit) throw Limit(declaringSpan);
            return Height;
        }
    }
}
