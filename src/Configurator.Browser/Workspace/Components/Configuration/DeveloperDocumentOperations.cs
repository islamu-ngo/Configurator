namespace Configurator.Browser.Components.Configuration;

using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using Configurator.Presentation;
using Microsoft.JSInterop;
using EditorState = ConfigurationDeveloper.EditorState;

/// <summary>Owns provisional edits, transferable read buffers, and cancellation of the current parse.</summary>
internal sealed class DeveloperDocumentOperations(DeveloperEditorSession editor) : IDisposable
{
    private byte[]? _formatSource;
    private CancellationTokenSource? _operation;
    private long? _applyingRevision;
    internal DefinitionDocumentParseResult? Preview { get; private set; }
    internal bool Busy { get; private set; }
    private bool CanEdit => !Busy && editor.ModelReady && editor.Permitted;
    internal bool IsApplying(long revision) => revision == _applyingRevision;

    public void Dispose() => CancelOperation();

    private CancellationToken BeginOperation()
    {
        CancelOperation();
        editor.Session?.InvalidateText();
        _operation = CancellationTokenSource.CreateLinkedTokenSource(editor.Token);
        editor.Diagnostics = [];
        editor.DiagnosticsTruncated = false;
        Busy = true;
        return _operation.Token;
    }

    internal void CancelOperation()
    {
        if (_formatSource is { } source) CryptographicOperations.ZeroMemory(source);
        _formatSource = null;
        _operation?.Cancel();
        _operation?.Dispose();
        _operation = null;
        Preview?.Dispose();
        Preview = null;
        Busy = false;
    }

    private async Task<byte[]> ReadEditorAsync(long generation, DefinitionDocumentSession session, long version,
        IJSObjectReference bridge, CancellationToken token)
    {
        byte[]? bytes = null;
        try
        {
            if (!editor.ModelCurrent(generation, session, version, token)) throw new OperationCanceledException(token);
            // Do not abandon a returned private buffer through interop cancellation.
            // The session clears transferred bytes, including delayed stale reads.
            try
            {
                bytes = await bridge.InvokeAsync<byte[]>("read", generation, version).ConfigureAwait(continueOnCapturedContext: true);
                if (!editor.ModelCurrent(generation, session, version, token)) throw new OperationCanceledException(token);
            }
            finally { await bridge.InvokeVoidAsync("releaseRead", generation, version).ConfigureAwait(continueOnCapturedContext: true); }
            if (!editor.ModelCurrent(generation, session, version, token)) throw new OperationCanceledException(token);
            byte[] transferred = bytes;
            bytes = null;
            return transferred;
        }
        finally { if (bytes is not null) CryptographicOperations.ZeroMemory(bytes); }
    }

    internal async Task PreviewAsync()
    {
        if (!CanEdit || editor.Session is not { } session || editor.Interop.Bridge is not { } bridge || editor.Interop.Rendering is not { } rendering) return;
        long generation = editor.Generation;
        long version = editor.Version;
        CancellationToken token = BeginOperation();
        try
        {
            // Acknowledge work before acquiring source or running the bounded parser.
            await rendering.InvokeVoidAsync("nextFrame", token).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.ModelCurrent(generation, session, version, token)) return;
            DefinitionDocumentParseResult parsed = await session.ParseAsync(
                cancellation => ReadEditorAsync(generation, session, version, bridge, cancellation), editor.Mode,
                cancellation => rendering.InvokeVoidAsync("nextTask", cancellation),
                token).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.ModelCurrent(generation, session, version, token)) { parsed.Dispose(); return; }
            Preview = parsed;
            ReportPreview(parsed);
            await bridge.InvokeVoidAsync("diagnostics", generation, version, editor.Diagnostics).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.ModelCurrent(generation, session, version, token)) return;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (JSException)
        {
            if (editor.ModelCurrent(generation, session, version, token)) editor.SetStatus(status: "Unavailable", code: "developer-unavailable");
        }
        finally
        {
            if (editor.ModelCurrent(generation, session, version, token)) Busy = false;
        }
    }

    private void ReportPreview(DefinitionDocumentParseResult parsed)
    {
        editor.Diagnostics = parsed.Diagnostics;
        editor.DiagnosticsTruncated = parsed.DiagnosticsTruncated;
        editor.SetStatus(status: parsed.Succeeded ? "PreviewReady" : "Invalid", code: parsed.Succeeded ? "developer-preview" : "developer-invalid");
    }

    internal async Task<bool> ApplyAsync()
    {
        if (!CanEdit) return false;
        if (Preview?.Candidate is null) await PreviewAsync().ConfigureAwait(continueOnCapturedContext: true);
        return await CommitPreviewAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    private Task<bool> CommitPreviewAsync()
    {
        if (Busy || Preview?.Candidate is not { } candidate || editor.Session is not { } session
            || editor.Interop.Bridge is not { } bridge || editor.Interop.Rendering is not { } rendering) return Task.FromResult(result: false);
        long generation = editor.Generation;
        long version = editor.Version;
        CancellationToken token = _operation?.Token ?? editor.Token;
        if (!editor.ModelCurrent(generation, session, version, token)) return Task.FromResult(result: false);
        Busy = true;
        var commit = new DeveloperDocumentCommit(editor, session, generation: generation, version: version,
            bridge: bridge, rendering: rendering, token);
        return commit.ExecuteAsync(Preview, candidate);
    }

    internal DefinitionDocumentApplyResult Commit(DefinitionDocumentSession session, DefinitionDocumentCandidate candidate,
        CancellationToken token)
    {
        _applyingRevision = checked(session.InputRevision + 1);
        try { return session.Apply(candidate, token); }
        finally { _applyingRevision = null; }
    }

    internal void ReleasePreview(DefinitionDocumentParseResult preview)
    {
        preview.Dispose();
        Preview = null;
    }

    internal void CompleteCommit() => Busy = false;

    internal async Task ApplyRequestedAsync() => await ApplyAsync().ConfigureAwait(continueOnCapturedContext: true);

    internal async Task FormatAsync()
    {
        if (!CanEdit || editor.Session is not { } session || editor.Interop.Bridge is not { } bridge) return;
        long generation = editor.Generation;
        long version = editor.Version;
        CancellationToken token = BeginOperation();
        byte[]? formatted = null;
        try
        {
            using DefinitionDocumentParseResult parsed = await session.ParseAsync(async cancellation =>
            {
                byte[] source = await ReadEditorAsync(generation, session, version, bridge, cancellation).ConfigureAwait(continueOnCapturedContext: true);
                _formatSource = formatted = TryFormat(source, session.Representation);
                return source;
            }, editor.Mode, cancellationToken: token).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.ModelCurrent(generation, session, version, token)) return;
            await ReplaceOrReportAsync(generation, session, version, bridge, parsed, formatted, token).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (JSException)
        {
            if (editor.LeaseCurrent(generation, session, token)) editor.SetStatus(status: "Unavailable", code: "developer-unavailable");
        }
        finally
        {
            if (formatted is not null) CryptographicOperations.ZeroMemory(formatted);
            if (ReferenceEquals(objA: _formatSource, objB: formatted)) _formatSource = null;
            if (editor.LeaseCurrent(generation, session, token)) Busy = false;
        }
    }

    private async Task ReplaceOrReportAsync(long generation, DefinitionDocumentSession session, long version,
        IJSObjectReference bridge, DefinitionDocumentParseResult parsed, byte[]? formatted, CancellationToken token)
    {
        if (!parsed.Succeeded || formatted is null)
        {
            editor.Diagnostics = parsed.Diagnostics;
            editor.DiagnosticsTruncated = parsed.DiagnosticsTruncated;
            editor.SetStatus(status: "Invalid", code: "developer-invalid");
            await bridge.InvokeVoidAsync("diagnostics", generation, version, editor.Diagnostics).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.ModelCurrent(generation, session, version, token)) return;
            return;
        }
        session.InvalidateText();
        EditorState state = await bridge.InvokeAsync<EditorState>("replace", generation, version, formatted).ConfigureAwait(continueOnCapturedContext: true);
        if (!editor.LeaseCurrent(generation, session, token) || state.Version < editor.Version) return;
        editor.Version = state.Version;
        editor.HistoryLimited = state.HistoryLimited;
        editor.SetStatus(status: "Formatted", code: "developer-formatted");
        await editor.SetDirtyAsync(state.Dirty).ConfigureAwait(continueOnCapturedContext: true);
        if (!editor.ModelCurrent(generation, session, state.Version, token)) return;
    }

    private static byte[]? TryFormat(byte[] source, DefinitionDocumentRepresentation representation)
    {
        try { return FormatSource(source, representation); }
        catch (Exception exception) when (exception is DefinitionException or JsonException or InvalidOperationException)
        {
            // Containment reason: Leave text unchanged and let the session parse it for safe diagnostics.
            return null;
        }
    }

    private static byte[]? FormatSource(byte[] source, DefinitionDocumentRepresentation representation)
    {
        if (representation == DefinitionDocumentRepresentation.Environment)
        {
            DotenvParseResult parsed = DotenvCodec.Parse(source, DotenvPurpose.EditableValues);
            if (!parsed.Succeeded) return null;
            DotenvRenderResult rendered = DotenvCodec.Render(parsed.Document!, finalNewline: true, DotenvPurpose.EditableValues);
            return rendered.Succeeded ? rendered.Bytes.ToArray() : null;
        }
        byte[] canonical = AnswerSnapshotCodec.Serialize(AnswerSnapshotCodec.ParseJson(source));
        var buffer = new ArrayBufferWriter<byte>();
        try
        {
            using JsonDocument document = JsonDocument.Parse(canonical);
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true })) document.WriteTo(writer);
            return buffer.WrittenSpan.ToArray();
        }
        finally { CryptographicOperations.ZeroMemory(canonical); buffer.Clear(); }
    }
}
