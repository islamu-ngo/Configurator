namespace Configurator.Browser.Tests;

using System.Threading.Channels;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

internal sealed partial class BrowserExperienceRecoveryTests
{
    private sealed class RecoveryJsBoundary : IJSRuntime, IAsyncDisposable
    {
        private readonly IJSRuntime _fallback;
        private readonly RenderingModule _rendering;
        private readonly OfflineModule _offline;
        private readonly ArtifactsModule _artifacts;
        private readonly Channel<TaskCompletionSource> _heldStartupSteps = Channel.CreateUnbounded<TaskCompletionSource>();
        private readonly Channel<TaskCompletionSource> _heldMountSteps = Channel.CreateUnbounded<TaskCompletionSource>();
        private readonly List<TaskCompletionSource> _allHeld = [];

        internal BrowserOfflineState OfflineState { get; set; } = new() { AppPrepared = true, OfflineReady = true, Online = true };
        internal bool AcceptWorkspace { get; set; } = true;
        internal bool HoldBeginWorkspace { get; set; }
        internal bool FailRenderingImport { get; set; }
        internal bool FailComparisonYield { get; set; }
        internal bool HoldMountSteps { get; set; } = true;
        internal Func<Task<bool>>? OnCopy { get; set; }
        internal TaskCompletionSource StartupRenderEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource MountStepEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal RecoveryJsBoundary(IJSRuntime fallback)
        {
            _fallback = fallback;
            _rendering = new RenderingModule(this);
            _offline = new OfflineModule(this);
            _artifacts = new ArtifactsModule(this);
        }

        internal void ReleaseStartupFrame()
        {
            if (_heldStartupSteps.Reader.TryRead(out var step))
                step.TrySetResult();
        }

        internal async Task ReleaseStartupFrameAsync<T>(IRenderedComponent<T> component) where T : class, IComponent
        {
            await StartupRenderEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            while (_heldStartupSteps.Reader.TryRead(out var step))
                await component.InvokeAsync(() => step.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true);
        }

        internal Task ReleaseMountStep()
        {
            if (_heldMountSteps.Reader.TryRead(out var step)) step.TrySetResult();
            return Task.CompletedTask;
        }

        internal void ReleaseAllHeldSteps()
        {
            HoldMountSteps = false;
            while (_heldStartupSteps.Reader.TryRead(out var startup)) startup.TrySetResult();
            while (_heldMountSteps.Reader.TryRead(out var step)) step.TrySetResult();
            foreach (var step in _allHeld) step.TrySetResult();
        }

        internal async Task DrainAllMountsAsync<T>(IRenderedComponent<T> component) where T : class, IComponent
        {
            HoldMountSteps = false;
            while (_heldStartupSteps.Reader.TryRead(out var startup))
                await component.InvokeAsync(() => startup.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true);
            while (_heldMountSteps.Reader.TryRead(out var step))
                await component.InvokeAsync(() => step.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(() =>
            {
                ReleaseAllHeldSteps();
                return Task.CompletedTask;
            }).ConfigureAwait(continueOnCapturedContext: true);
        }

        internal Task DrainAllMounts()
        {
            ReleaseAllHeldSteps();
            return Task.CompletedTask;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import" && args?.Length > 0)
            {
                string? path = args[0]?.ToString();
                if (path == "./js/configuration-rendering.js")
                {
                    if (FailRenderingImport) throw new JSException("synthetic rendering module failure");
                    return (TValue)(object)_rendering;
                }
                if (path == "./pwa-lifecycle.js") return (TValue)(object)_offline;
                if (path == "./js/browser-artifacts.js") return (TValue)(object)_artifacts;
            }
            return await _fallback.InvokeAsync<TValue>(identifier, cancellationToken, args).ConfigureAwait(continueOnCapturedContext: true);
        }

        public async ValueTask DisposeAsync()
        {
            ReleaseAllHeldSteps();
            await _rendering.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
            await _offline.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
            await _artifacts.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        }

        private async Task WaitStepAsync(bool isStartup, CancellationToken token)
        {
            if (!isStartup && !HoldMountSteps) return;
            var tcs = new TaskCompletionSource();
            _allHeld.Add(tcs);
            (isStartup ? _heldStartupSteps : _heldMountSteps).Writer.TryWrite(tcs);
            if (isStartup) StartupRenderEntered.TrySetResult();
            else MountStepEntered.TrySetResult();
            using CancellationTokenRegistration registration = token.Register(() => tcs.TrySetCanceled(token));
            await tcs.Task.ConfigureAwait(continueOnCapturedContext: true);
        }

        private sealed class RenderingModule(RecoveryJsBoundary owner) : IJSObjectReference
        {
            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
                InvokeAsync<TValue>(identifier, CancellationToken.None, args);

            public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            {
                if (identifier == "paintWorkspace")
                    await owner.WaitStepAsync(isStartup: true, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
                else if (identifier is "nextFrame" or "nextTask")
                {
                    if (identifier == "nextTask" && owner.FailComparisonYield)
                        throw new JSException("synthetic comparison rendering failure");
                    await owner.WaitStepAsync(isStartup: false, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
                }
                return default!;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        private sealed class OfflineModule(RecoveryJsBoundary owner) : IJSObjectReference
        {
            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
                InvokeAsync<TValue>(identifier, CancellationToken.None, args);

            public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            {
                if (identifier == "initialize")
                    return (TValue)(object)owner.OfflineState;
                if (identifier == "beginWorkspace")
                {
                    if (owner.HoldBeginWorkspace)
                    {
                        var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        using var _ = cancellationToken.Register(() => wait.TrySetCanceled(cancellationToken));
                        await wait.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
                    }
                    return (TValue)(object)owner.AcceptWorkspace;
                }
                return default!;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        private sealed class ArtifactsModule(RecoveryJsBoundary owner) : IJSObjectReference
        {
            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
                InvokeAsync<TValue>(identifier, CancellationToken.None, args);

            public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            {
                if (identifier == "copy" && owner.OnCopy is not null)
                    return (TValue)(object)await owner.OnCopy().ConfigureAwait(continueOnCapturedContext: true);
                if (identifier is "copy" or "download" or "reveal")
                    return (TValue)(object)true;
                return default!;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class HeldReadStream : Stream
    {
        internal TaskCompletionSource ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 128;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _reads) == 1)
            {
                ReadEntered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            }
            byte[] payload = "{\"hostname\":\"stale-import\"}"u8.ToArray();
            if (Position >= payload.Length) return 0;
            int slice = (int)Math.Min(val1: buffer.Length, val2: payload.Length - Position);
            payload.AsSpan(start: (int)Position, length: slice).CopyTo(buffer.Span);
            Position += slice;
            return slice;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
