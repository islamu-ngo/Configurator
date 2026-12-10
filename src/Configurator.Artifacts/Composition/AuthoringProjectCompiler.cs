namespace Configurator.Artifacts.Composition;

using System.Collections.Immutable;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

/// <summary>Compiles named, local project roots through the verified native reader.</summary>
public static class AuthoringProjectCompiler
{
    public static async ValueTask<Definition> CompileAsync(string absoluteEntry, CancellationToken cancellationToken) =>
        (await CaptureAsync(absoluteEntry, null, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)).Definition;

    public static ValueTask<AuthoringProjectCapture> CaptureDeclaredAsync(string absoluteEntry,
        IReadOnlySet<string> reservedTopLevelNames, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservedTopLevelNames);
        return CaptureAsync(absoluteEntry, new(reservedTopLevelNames, StringComparer.OrdinalIgnoreCase), cancellationToken);
    }

    /// <summary>Returns exact declared-file hashes only after native capture and recheck succeed.</summary>
    public static async ValueTask<AuthoringProjectSourceCapture> CaptureSourceAsync(string absoluteEntry,
        ReadOnlyMemory<byte> observedRoot, CancellationToken cancellationToken)
    {
        try
        {
            return await AuthoringProjectReader.CompileAsync(absoluteEntry, (plan, budget, files, _, token) =>
            {
                if (!plan.Sources[0].Bytes.AsSpan().SequenceEqual(observedRoot.Span))
                    throw new AuthoringProjectException(CompositionFailureCode.SourceChanged);
                return new AuthoringProjectSourceCapture(
                    DefinitionAuthoringCompiler.Merge(plan, budget, token), files.CaptureHashes());
            }, CompositionImmediatePublicationCommitBarrier.Instance, null, null, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (AuthoringProjectException ex) { throw PublicFailure(ex, cancellationToken); }
        catch (DefinitionException) { throw new AuthoringProjectCaptureException(CompositionFailureCode.InvalidDocument); }
    }

    private static async ValueTask<AuthoringProjectCapture> CaptureAsync(string entry, HashSet<string>? reserved,
        CancellationToken token)
    {
        try
        {
            return await AuthoringProjectReader.CompileAsync(entry, static (plan, budget, _, names, ct) =>
                new AuthoringProjectCapture(DefinitionAuthoringCompiler.Merge(plan, budget, ct), names),
                CompositionImmediatePublicationCommitBarrier.Instance, reserved, null, token).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (AuthoringProjectException ex) { throw PublicFailure(ex, token); }
        catch (DefinitionException) { throw new AuthoringProjectCaptureException(CompositionFailureCode.InvalidDocument); }
    }

    internal static async ValueTask<AuthoringProjectInput> OpenAsync(string entry, ReadOnlyMemory<byte> observedRoot,
        int maximumBytes, ICompositionPublicationCommitBarrier barrier, CancellationToken token)
    {
        try
        {
            return await AuthoringProjectReader.CompileAsync(entry, (plan, budget, files, _, ct) =>
            {
                if (!plan.Sources[0].Bytes.AsSpan().SequenceEqual(observedRoot.Span))
                    throw new AuthoringProjectException(CompositionFailureCode.SourceChanged);
                return new AuthoringProjectInput(DefinitionAuthoringCompiler.Merge(plan, budget, ct), plan, files);
            }, barrier, null, maximumBytes, token).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (AuthoringProjectException ex) { throw PublicFailure(ex, token); }
    }

    internal static AuthoringProjectCaptureException PublicFailure(AuthoringProjectException exception, CancellationToken token)
    {
        if (exception.Code == CompositionFailureCode.Cancelled) throw new OperationCanceledException(token);
        return new(exception.Code, exception.Span);
    }
}

public sealed record AuthoringProjectCapture(Definition Definition, ImmutableArray<string> DeclaredFiles);

public sealed record AuthoringProjectSourceCapture(Definition Definition, ImmutableArray<AuthoringProjectFileHash> Files);
public sealed record AuthoringProjectFileHash(string LogicalName, string Sha256);

public sealed class AuthoringProjectCaptureException(CompositionFailureCode code, DefinitionSourceSpan? span = null)
    : Exception("Authoring project refused.")
{
    public CompositionFailureCode Code { get; } = code;
    public DefinitionSourceSpan? Span { get; } = span;
}

internal sealed class AuthoringProjectInput(Definition definition, AuthoringProjectPlan plan, AuthoringProjectFiles manifest)
{
    internal Definition Definition { get; } = definition;
    internal ReadOnlyMemory<byte> RootBytes => plan.Sources[0].Bytes.AsMemory();

    internal (ReadOnlyMemory<byte> Bytes, Definition Definition) Revise(long revision, CancellationToken token)
    {
        try
        {
            var bytes = DefinitionAuthoringIdentityEditor.ReviseRoot(plan, revision);
            var budget = new CompositionBudget(CompositionLimits.Default);
            var updated = ImmutableArray.CreateBuilder<AuthoringProjectSource>(plan.Sources.Length);
            // The token editor leaves declarations unchanged. Reparse captured bytes under one fresh
            // operation budget, retaining the already validated edges and original fragment ordinals.
            foreach (var source in plan.Sources)
                updated.Add(AuthoringProjectDeclarations.Discover(source.Ordinal, source.Kind,
                    source.Ordinal == 0 ? bytes : source.Bytes, budget, 256, token).Source);
            return (bytes.AsMemory(),
                DefinitionAuthoringCompiler.Merge(plan with { Sources = updated.MoveToImmutable() }, budget, token));
        }
        catch (AuthoringProjectException ex) { throw AuthoringProjectCompiler.PublicFailure(ex, token); }
        catch (Configurator.Core.Composition.CompositionException ex) { throw new AuthoringProjectCaptureException(ex.Code); }
    }

    internal async ValueTask RecheckAsync(CancellationToken token)
    {
        try { await AuthoringProjectReader.RecheckAsync(manifest, token).ConfigureAwait(continueOnCapturedContext: false); }
        catch (AuthoringProjectException ex) { throw AuthoringProjectCompiler.PublicFailure(ex, token); }
    }
}
