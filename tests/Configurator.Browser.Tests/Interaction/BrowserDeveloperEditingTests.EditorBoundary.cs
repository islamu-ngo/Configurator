namespace Configurator.Browser.Tests;

using System.Security.Cryptography;
using System.Text;
using Microsoft.JSInterop;

internal sealed partial class BrowserDeveloperEditingTests
{
    // Only the external engine boundary is replaced. Parsing, candidates, consent,
    // accepted answers and revisions are the real Presentation/Core owners.
    private sealed class EditorBoundary(IJSRuntime fallback) : IJSRuntime, IJSInProcessObjectReference
    {
        private byte[] _source = [];
        private bool _dirty;
        internal TaskCompletionSource Mounted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource MetadataChanged { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string? MetadataLocale { get; private set; }
        internal Dictionary<string, string>? MetadataPhrases { get; private set; }
        internal TaskCompletionSource ReadStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ImportStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ImportReturned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource BridgeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource LateHandleDisposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int DisposeCount { get; private set; }
        private bool _delayedHandleReturned;
        internal TaskCompletionSource FreezeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource FrameStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource TaskStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? ReadRelease { get; set; }
        internal TaskCompletionSource? ImportRelease { get; set; }
        internal TaskCompletionSource? BridgeRelease { get; set; }
        internal TaskCompletionSource? FreezeRelease { get; set; }
        internal TaskCompletionSource? FrameRelease { get; set; }
        internal TaskCompletionSource? TaskRelease { get; set; }
        internal TaskCompletionSource ReplaceStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? ReplaceRelease { get; set; }
        internal ConfigurationDeveloper? Owner { get; private set; }
        internal long Generation { get; private set; }
        internal long Version { get; private set; }
        internal bool Active { get; private set; }
        internal int MountCount { get; private set; }
        internal int ReplacementCount { get; private set; }
        internal byte[]? LastRead { get; private set; }
        internal byte[]? MountSource { get; private set; }
        internal byte[]? LastReplacement { get; private set; }
        internal ConfigurationDeveloper.EditorOptions? Options { get; private set; }
        internal IReadOnlyList<ConfigurationDeveloper.CompletionItem> Completions { get; private set; } = [];
        internal string CurrentText => Encoding.UTF8.GetString(_source);

        internal void AdvanceWithoutNotification(string text)
        {
            CryptographicOperations.ZeroMemory(_source);
            _source = Encoding.UTF8.GetBytes(text);
            Version++;
            _dirty = true;
        }
        internal Task ChangeAsync(string text)
        {
            if (!Active || Owner is null) throw new InvalidOperationException("editor-retired");
            AdvanceWithoutNotification(text);
            return Owner.OnEditorChangedAsync(generation: Generation, version: Version, dirty: true, historyLimited: false);
        }
        public TValue Invoke<TValue>(string identifier, params object?[]? args)
        {
            if (identifier != "retire") throw new JSException("unexpected-synchronous-invocation");
            if (args is not null && (long)args[0]! >= Generation) Retire();
            return default!;
        }
        private void Retire()
        {
            Active = false;
            Owner = null;
            Completions = [];
            CryptographicOperations.ZeroMemory(_source);
            _source = [];
        }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            object? result = null;
            if (identifier == "import" && args?[0]?.ToString() is not ("./js/configuration-developer.js" or "./js/configuration-rendering.js"))
                return await fallback.InvokeAsync<TValue>(identifier, cancellationToken, args).ConfigureAwait(continueOnCapturedContext: true);
            if (identifier == "import")
            {
                if (args?[0]?.ToString() != "./js/configuration-rendering.js")
                {
                    ImportStarted.TrySetResult();
                    if (ImportRelease is not null)
                    {
                        await ImportRelease.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                        _delayedHandleReturned = true;
                    }
                    ImportReturned.TrySetResult();
                }
                result = this;
            }
            else if (identifier == "createBridge")
            {
                BridgeStarted.TrySetResult();
                if (BridgeRelease is not null)
                {
                    await BridgeRelease.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                    _delayedHandleReturned = true;
                }
                result = this;
            }
            else if (identifier == "nextFrame")
            {
                FrameStarted.TrySetResult();
                if (FrameRelease is not null) await FrameRelease.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            }
            else if (identifier == "nextTask")
            {
                TaskStarted.TrySetResult();
                if (TaskRelease is not null) await TaskRelease.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            }
            else if (identifier == "mount")
            {
                Generation = (long)args![0]!;
                Owner = ((DotNetObjectReference<ConfigurationDeveloper>)args[2]!).Value;
                var options = (ConfigurationDeveloper.EditorOptions)args[3]!;
                Options = options;
                MountSource = options.Source;
                CryptographicOperations.ZeroMemory(_source);
                _source = options.Source.ToArray();
                Completions = options.CompletionItems;
                Version = 1;
                _dirty = false;
                Active = true;
                MountCount++;
                result = Version;
                Mounted.TrySetResult();
            }
            else if (identifier == "metadata")
            {
                MetadataLocale = (string)args![3]!;
                MetadataPhrases = args.Length > 4 ? (Dictionary<string, string>)args[4]! : null;
                MetadataChanged.TrySetResult();
            }
            else if (identifier == "read")
            {
                RequireVersion(args!);
                byte[] transferred = _source.ToArray();
                LastRead = transferred;
                ReadStarted.TrySetResult();
                if (ReadRelease is not null) await ReadRelease.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                result = transferred;
            }
            else if (identifier == "freeze")
            {
                if ((bool)args![2]!)
                {
                    RequireVersion(args);
                    FreezeStarted.TrySetResult();
                    if (FreezeRelease is not null) await FreezeRelease.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                    result = true;
                }
            }
            else if (identifier == "markApplied")
            {
                RequireVersion(args!);
                _dirty = false;
                if (Owner is not null) await Owner.OnEditorChangedAsync(generation: Generation, version: Version, dirty: false, historyLimited: false).ConfigureAwait(continueOnCapturedContext: true);
                result = true;
            }
            else if (identifier == "replace")
            {
                RequireVersion(args!);
                LastReplacement = (byte[])args![2]!;
                ReplaceStarted.TrySetResult();
                if (ReplaceRelease is not null) await ReplaceRelease.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                RequireVersion(args);
                CryptographicOperations.ZeroMemory(_source);
                _source = LastReplacement.ToArray();
                Version++;
                _dirty = true;
                ReplacementCount++;
                result = new ConfigurationDeveloper.EditorState(Version, Dirty: _dirty, HistoryLimited: false);
            }
            else if (identifier == "retire" && args is not null && (long)args[0]! >= Generation)
            {
                Retire();
            }
            return result is null ? default! : (TValue)result;
        }
        private void RequireVersion(object?[] args)
        {
            if (!Active || (long)args[0]! != Generation || (long)args[1]! != Version) throw new JSException("developer-stale");
        }
        public void Dispose()
        {
            DisposeCount++;
            if (_delayedHandleReturned) LateHandleDisposed.TrySetResult();
            CryptographicOperations.ZeroMemory(_source);
            _source = [];
            Active = false;
            Owner = null;
        }
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
