namespace Configurator.Browser.Coordination;

using System.Security.Cryptography;
using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>One acquisition or explicit adoption, scoped to a single consented form revision.</summary>
internal sealed class BrowserImportAttempt(DefinitionFormModel form, string artifactId, string purpose, long generation)
    : IDisposable
{
    internal const int MaximumBytes = 1024 * 1024;
    private readonly CancellationTokenSource _cancellation = new();
    private byte[]? _buffer;
    private int _completedPrefix;

    internal DefinitionFormModel Form { get; } = form;
    internal long Revision { get; } = form.InputRevision;
    internal long Generation { get; } = generation;
    internal string Purpose { get; } = purpose;
    internal CancellationToken Token => _cancellation.Token;
    internal bool TooLarge { get; private set; }

    internal bool IsCurrent(DefinitionFormModel? current, long generation) =>
        ReferenceEquals(objA: current, objB: Form) && Generation == generation && !Token.IsCancellationRequested &&
        Revision == Form.InputRevision && Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserSecretsEnabled;

    internal void Retire()
    {
        // The outstanding read owns the suffix. Once Core borrows the complete
        // input, no portion may be touched until CompareAsync settles.
        if (_buffer is not null) CryptographicOperations.ZeroMemory(_buffer.AsSpan(start: 0, length: _completedPrefix));
        _cancellation.Cancel();
    }

    internal async Task<int> ReadBoundedAsync(Stream stream, CancellationToken token)
    {
        byte[] buffer = _buffer!;
        int length = 0;
        while (length < buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            int read = await stream.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(continueOnCapturedContext: true);
            token.ThrowIfCancellationRequested();
            if (read == 0) break;
            length += read;
            _completedPrefix = length;
        }
        return length;
    }

    internal async Task<DefinitionImportComparisonResult> CompareAsync(
        Func<BrowserImportAttempt, CancellationToken, Task<int>> read, Func<CancellationToken, ValueTask> yield)
    {
        await yield(Token).ConfigureAwait(continueOnCapturedContext: true);
        Token.ThrowIfCancellationRequested();
        _buffer ??= new byte[MaximumBytes + 1];
        var comparison = Form.CompareAsync(artifactId, async token =>
        {
            int length = await read(this, token).ConfigureAwait(continueOnCapturedContext: true);
            token.ThrowIfCancellationRequested();
            if (length > MaximumBytes)
            {
                TooLarge = true;
                throw new IOException();
            }
            _completedPrefix = 0;
            return _buffer.AsMemory(start: 0, length: length);
        }, yield, Token);
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
        Configurator.Engineering.ImportComparisonOwnershipProbe.ObserveTask(comparison, handler: false);
#endif
        return await comparison.ConfigureAwait(continueOnCapturedContext: true);
    }

#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
    internal byte[] ObserveBuffer() => _buffer ??= new byte[MaximumBytes + 1];
    internal bool OwnsBuffer => _buffer is not null;
#endif

    public void Dispose()
    {
        if (_buffer is { } buffer)
        {
            _buffer = null;
            CryptographicOperations.ZeroMemory(buffer);
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
            Configurator.Engineering.ImportComparisonOwnershipProbe.CompleteInput(buffer);
#endif
        }
        _cancellation.Dispose();
    }
}
