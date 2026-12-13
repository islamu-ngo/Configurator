namespace Configurator.Browser.Interop.Dom;

using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

/// <summary>One module per mounted panel and a separate, revocable callback for each continuous layout.</summary>
internal sealed class ConfigurePanelObserver(IJSRuntime javascript, Func<string, Task> sectionChanged) : IAsyncDisposable
{
    private Task<IJSObjectReference>? _module;
    private ElementReference _panel;
    private string? _syncedSection;
    private ScrollspySubscription? _subscription;
    private long _generation;
    private long _render;
    private bool _disposed;

    private Task<IJSObjectReference> Module =>
        _module ??= javascript.InvokeAsync<IJSObjectReference>("import", "./js/configuration-rendering.js").AsTask();

    public async Task UpdateAsync(ElementReference panel, ElementReference navigation, string? activeSection,
        bool continuous, CancellationToken cancellation)
    {
        if (Unavailable(cancellation) || string.IsNullOrEmpty(panel.Id)) return;
        long render = ++_render;
        if (!continuous) await DetachAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (!IsCurrent(render, cancellation)) return;

        if (string.IsNullOrEmpty(_panel.Id))
        {
            _panel = panel;
            await InvokeAsync("observeHeaderHeight", cancellation, panel).ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrent(render, cancellation)) return;
        }

        if (NeedsSubscription(continuous))
        {
            await AttachAsync(render, cancellation).ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrent(render, cancellation)) return;
        }

        if (ShouldSync(navigation, activeSection))
        {
            _syncedSection = activeSection;
            await InvokeAsync("syncActiveNavScroll", cancellation, navigation).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private bool Unavailable(CancellationToken cancellation) => _disposed || cancellation.IsCancellationRequested;

    private bool IsCurrent(long render, CancellationToken cancellation) => !Unavailable(cancellation) && render == _render;

    private bool ShouldSync(ElementReference navigation, string? activeSection) =>
        !string.IsNullOrEmpty(navigation.Id) && _syncedSection != activeSection;

    private bool NeedsSubscription(bool continuous) => continuous && _subscription is null;

    public Task RevealAsync(ElementReference panel, string heading, CancellationToken cancellation) =>
        InvokeAsync("revealHeading", cancellation, panel, heading);

    private async Task InvokeAsync(string operation, CancellationToken cancellation, params object?[] arguments)
    {
        if (_disposed || cancellation.IsCancellationRequested) return;
        try
        {
            IJSObjectReference module = await Module.WaitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
            if (_disposed || cancellation.IsCancellationRequested) return;
            await module.InvokeVoidAsync(operation, arguments).AsTask().WaitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (Exception ex) when (ex is OperationCanceledException or JSException or InvalidOperationException)
        {
            // Containment reason: A disconnected document has no layout to synchronize.
        }
    }

    private async Task AttachAsync(long render, CancellationToken cancellation)
    {
        try
        {
            IJSObjectReference module = await Module.WaitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrent(render, cancellation) || _subscription is not null) return;
            var subscription = new ScrollspySubscription(++_generation, sectionChanged);
            _subscription = subscription;
            await module.InvokeVoidAsync("observeScrollspy", _panel, subscription.Reference, subscription.Generation)
                .ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (Exception ex) when (ex is OperationCanceledException or JSException or InvalidOperationException)
        {
            // Containment reason: Section buttons remain usable if observation is unavailable.
        }
    }

    private async Task DetachAsync()
    {
        if (_subscription is null) return;
        long generation = _subscription.Generation;
        _subscription.Dispose();
        _subscription = null;
        if (_module is { IsCompletedSuccessfully: true })
            await DisconnectAsync(await _module.ConfigureAwait(continueOnCapturedContext: true), "unobserveScrollspy", _panel, generation).ConfigureAwait(continueOnCapturedContext: true);
    }

    private static async Task DisconnectAsync(IJSObjectReference module, string operation, params object?[] args)
    {
        try { await module.InvokeVoidAsync(operation, args).ConfigureAwait(continueOnCapturedContext: true); }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or OperationCanceledException)
        {
            // Containment reason: A cancelled DOM detach must still allow module disposal.
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await DetachAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (_module is null) return;
        try
        {
            IJSObjectReference module = await _module.ConfigureAwait(continueOnCapturedContext: true);
            if (!string.IsNullOrEmpty(_panel.Id))
                await DisconnectAsync(module, "unobserveHeaderHeight", _panel).ConfigureAwait(continueOnCapturedContext: true);
            await module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or OperationCanceledException)
        {
            // Containment reason: The panel is retired and the JS runtime can disappear during cleanup.
        }
    }
}

internal sealed class ScrollspySubscription : IDisposable
{
    private Func<string, Task>? _changed;

    public ScrollspySubscription(long generation, Func<string, Task> changed)
    {
        Generation = generation;
        _changed = changed;
        Reference = DotNetObjectReference.Create(this);
    }

    public long Generation { get; }
    public DotNetObjectReference<ScrollspySubscription> Reference { get; }

    [JSInvokable]
    public Task OnScrollspySectionChangedAsync(string sectionId) => _changed?.Invoke(sectionId) ?? Task.CompletedTask;

    public void Dispose()
    {
        _changed = null;
        Reference.Dispose();
    }
}
