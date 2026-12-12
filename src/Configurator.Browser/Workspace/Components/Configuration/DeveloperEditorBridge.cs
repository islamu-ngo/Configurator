namespace Configurator.Browser.Components.Configuration;

using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using CompletionItem = ConfigurationDeveloper.CompletionItem;
using EditorOptions = ConfigurationDeveloper.EditorOptions;

/// <summary>Mounts the private editor and owns its synchronous retirement bridge and transient source.</summary>
internal sealed class DeveloperEditorBridge(DeveloperEditorSession editor) : IAsyncDisposable
{
    private IJSObjectReference? _module;
    private byte[]? _mountSource;
    private DotNetObjectReference<ConfigurationDeveloper>? _callback;
    private bool _mounting;

    internal IJSObjectReference? Bridge { get; private set; }
    internal IJSObjectReference? Rendering { get; private set; }
    internal string Locale { get; set; } = string.Empty;

    internal async Task<bool> UpdateMetadataAsync()
    {
        if (!editor.ModelReady || Locale == editor.Form.Locale || editor.Session is not { } metadataSession ||
            Bridge is not { } metadataBridge) return true;
        long generation = editor.Generation;
        long version = editor.Version;
        CancellationToken metadataToken = editor.Token;
        string locale = editor.Form.Locale;
        try
        {
            await metadataBridge.InvokeVoidAsync("metadata", generation, editor.View.Text("EditorLabel"), editor.View.HelpId, locale, EditorPhrases()).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.ModelCurrent(generation, metadataSession, version, metadataToken)) return false;
            await metadataBridge.InvokeVoidAsync("diagnostics", generation, version, editor.Diagnostics).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.ModelCurrent(generation, metadataSession, version, metadataToken)) return false;
            Locale = locale;
            return true;
        }
        catch (JSException)
        {
            if (editor.ModelCurrent(generation, metadataSession, version, metadataToken))
                editor.SetStatus(status: "Unavailable", code: "developer-metadata-failed");
            return false;
        }
    }

    internal async Task MountAsync()
    {
        if (!CanMount() || editor.Session is not { } session || editor.Form.InputRevision != session.InputRevision) return;
        _mounting = true;
        long owner = ++editor.Generation;
        CancellationToken token = editor.Token;
        byte[]? source = null;
        DotNetObjectReference<ConfigurationDeveloper>? callback = null;
        try
        {
            if (await PrepareAsync(owner, session, token).ConfigureAwait(continueOnCapturedContext: true) is not { } modules) return;
            if (!editor.LeaseCurrent(owner, session, token)) return;
            source = session.ReadSource(token);
            _mountSource = source;
            // Source admission and DOM construction must not consume one browser task.
            await modules.Rendering.InvokeVoidAsync("nextFrame", token).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.LeaseCurrent(owner, session, token)) return;
            callback = DotNetObjectReference.Create(editor.View);
            _callback = callback;
            long version = await modules.Bridge.InvokeAsync<long>("mount", owner, editor.View.Host, callback, Options(source)).ConfigureAwait(continueOnCapturedContext: true);
            await CompleteMountAsync(owner, session, modules.Bridge, callback, version, token).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (Exception exception) when (exception is JSException or InvalidOperationException or OperationCanceledException)
        {
            // Containment reason: Release the failed mount's callback and report unavailability only to the editor that still owns the lease.
            FailMount(owner, session, exception, callback, token);
        }
        finally
        {
            if (source is not null)
            {
                CryptographicOperations.ZeroMemory(source);
                if (ReferenceEquals(objA: _mountSource, objB: source)) _mountSource = null;
            }
            _mounting = false;
            if (!editor.Disposed) await editor.View.RefreshAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private bool CanMount() => editor.Permitted && !editor.Retired && !editor.MountFailed && !_mounting && !editor.ModelReady;

    private async Task<(IJSObjectReference Bridge, IJSObjectReference Rendering)?> PrepareAsync(
        long owner, DefinitionDocumentSession session, CancellationToken token)
    {
        await editor.Retirement.ConfigureAwait(continueOnCapturedContext: true);
        if (!editor.LeaseCurrent(owner, session, token)) return null;
        ValidateCustody();
        IJSObjectReference? bridge = await LoadBridgeAsync(owner, session, token).ConfigureAwait(continueOnCapturedContext: true);
        if (bridge is null || !editor.LeaseCurrent(owner, session, token)) return null;
        IJSObjectReference? rendering = await LoadRenderingAsync(owner, session, token).ConfigureAwait(continueOnCapturedContext: true);
        return rendering is null ? null : (bridge, rendering);
    }

    private void FailMount(long owner, DefinitionDocumentSession session, Exception exception,
        DotNetObjectReference<ConfigurationDeveloper>? callback, CancellationToken token)
    {
        if (editor.LeaseCurrent(owner, session, token))
        {
            editor.MountFailed = true;
            editor.SetStatus(status: exception is InvalidOperationException ? "SourceUnavailable" : "Unavailable", code: "developer-unavailable");
        }
        callback?.Dispose();
        if (ReferenceEquals(objA: _callback, objB: callback)) _callback = null;
    }

    private void ValidateCustody()
    {
        ElementReference custodyAnchor = editor.View.CustodyAnchor is null ? default : editor.View.CustodyAnchor();
        if (editor.View.CustodyAnchor is null || string.IsNullOrEmpty(custodyAnchor.Id) || string.IsNullOrEmpty(editor.View.WorkspaceLifetime))
            throw new JSException("developer-consent-required");
    }

    private async Task<IJSObjectReference?> LoadBridgeAsync(long owner, DefinitionDocumentSession session, CancellationToken token)
    {
        if (_module is null)
        {
            IJSObjectReference module = await editor.View.Runtime.InvokeAsync<IJSObjectReference>("import", "./js/configuration-developer.js").ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.LeaseCurrent(owner, session, token)) { await module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true); return null; }
            _module = module;
        }
        if (Bridge is null)
        {
            IJSObjectReference bridge = await _module.InvokeAsync<IJSObjectReference>("createBridge").ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.LeaseCurrent(owner, session, token)) { await bridge.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true); return null; }
            if (bridge is not IJSInProcessObjectReference)
            {
                await bridge.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
                throw new JSException("developer-synchronous-retirement-required");
            }
            Bridge = bridge;
        }
        return Bridge;
    }

    private async Task<IJSObjectReference?> LoadRenderingAsync(long owner, DefinitionDocumentSession session, CancellationToken token)
    {
        if (Rendering is null)
        {
            IJSObjectReference rendering = await editor.View.Runtime.InvokeAsync<IJSObjectReference>("import", "./js/configuration-rendering.js").ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.LeaseCurrent(owner, session, token)) { await rendering.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true); return null; }
            Rendering = rendering;
        }
        return Rendering;
    }

    private async Task CompleteMountAsync(long owner, DefinitionDocumentSession session, IJSObjectReference ownedBridge,
        DotNetObjectReference<ConfigurationDeveloper> callback, long version, CancellationToken token)
    {
        if (!editor.LeaseCurrent(owner, session, token))
        {
            await ownedBridge.InvokeVoidAsync("retire", editor.Generation).ConfigureAwait(continueOnCapturedContext: true);
            callback.Dispose();
            return;
        }
        editor.Version = version;
        editor.ModelReady = true;
        editor.SetStatus(status: "Ready", code: "developer-ready");
    }

    private EditorOptions Options(byte[] source) => new()
    {
        Source = source,
        Representation = editor.RepresentationName,
        Label = editor.View.Text("EditorLabel"),
        DescribedBy = editor.View.HelpId,
        Locale = editor.Form.Locale,
        CompletionItems = CompletionItems(),
        Phrases = EditorPhrases(),
        CustodyAnchor = editor.View.CustodyAnchor!(),
        WorkspaceLifetime = editor.View.WorkspaceLifetime,
        EditorLifetime = editor.View.EditorId
    };

    private Dictionary<string, string> EditorPhrases() => new()
    {
        ["Search"] = editor.View.Text("Search"),
        ["Find"] = editor.View.Text("Find"),
        ["Replace"] = editor.View.Text("Replace"),
        ["next"] = editor.View.Text("Next"),
        ["previous"] = editor.View.Text("Previous"),
        ["close"] = editor.View.Text("Close"),
        ["replace"] = editor.View.Text("Replace"),
        ["replace all"] = editor.View.Text("ReplaceAll"),
        ["all"] = editor.View.Text("AllMatches"),
        ["match case"] = editor.View.Text("MatchCase"),
        ["regexp"] = editor.View.Text("RegularExpression"),
        ["by word"] = editor.View.Text("WholeWords"),
        ["Completions"] = editor.View.Text("Completions"),
        ["No matches found"] = editor.View.Text("NoMatches"),
        ["historyLimited"] = editor.View.Text("HistoryLimited"),
        ["invalidJson"] = editor.View.Text("InvalidJson"),
        ["invalidEnvironment"] = editor.View.Text("InvalidEnvironment")
    };

    private CompletionItem[] CompletionItems() => editor.Session?.EnvironmentScope is { } environment
        ? environment.Mappings.Take(2048).Select(item => new CompletionItem(Label: item.Key, Apply: item.Key + "=", Detail: CompletionDetail(item.Path), Type: "property")).ToArray()
        : (editor.Session?.Coverage ?? []).Where(item => item.Editable && item.Path.Segments.Count > 0).Take(2048).Select(item =>
            new CompletionItem(Label: item.Path.Segments[^1], Apply: JsonSerializer.Serialize(item.Path.Segments[^1]) + ": ",
                Detail: CompletionDetail(item.Path), Type: "property")).ToArray();

    private static string CompletionDetail(DefinitionPath path)
    {
        string pointer = path.ToPointer();
        return pointer.Length <= 1024 ? pointer : pointer[..1021] + "...";
    }

    internal void ClearSource()
    {
        if (_mountSource is { } source) CryptographicOperations.ZeroMemory(source);
        _mountSource = null;
    }

    internal DotNetObjectReference<ConfigurationDeveloper>? DetachCallback()
    {
        DotNetObjectReference<ConfigurationDeveloper>? callback = _callback;
        _callback = null;
        return callback;
    }

    public async ValueTask DisposeAsync()
    {
        ClearSource();
        _callback?.Dispose();
        _callback = null;
        if (Bridge is not null) await Bridge.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (_module is not null) await _module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (Rendering is not null) await Rendering.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        Bridge = null;
        _module = null;
        Rendering = null;
    }
}
