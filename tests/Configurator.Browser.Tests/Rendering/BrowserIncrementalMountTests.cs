namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Bunit;
using Configurator.Browser.Layout;
using Configurator.Browser.Resources;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserIncrementalMountTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task NavigatingAwayReleasesLatePanelObserverModuleWithoutMovingFocus(bool cancelDisconnect)
    {
        var context = BrowserFixture.Context();
        await using var lifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime, holdImport: true) { CancelDisconnect = cancelDisconnect };
        context.Services.AddSingleton<IJSRuntime>(frames);
        using var form = new DefinitionFormModel(BrowserFixture.Definition.Preparation);
        form.SetConfigureLayoutMode(ConfigureLayoutMode.AllSections);
        var panel = context.Render<ConfigurationConfigurePanel>(parameters =>
            parameters.Add(item => item.Form, form).Add(item => item.Sections, form.Projection.Sections));
        await frames.ImportRequested.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        int focusCalls = frames.FocusCalls;
        Task disposal = Task.CompletedTask;
        await panel.InvokeAsync(() => { disposal = panel.Instance.DisposeAsync().AsTask(); }).ConfigureAwait(continueOnCapturedContext: true);
        await panel.InvokeAsync(frames.ReleaseImport).ConfigureAwait(continueOnCapturedContext: true);
        await disposal.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await frames.ModuleDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls);
        await Assert.That(panel.Instance.SectionHeading).IsNull();
    }

    [Test]
    [Arguments(null, "ar", "rtl")]
    [Arguments("en", "en", "ltr")]
    public async Task StartupShowsLocalizedPendingBeforeControls(string? initialLocale, string locale, string direction)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["locales"] = new JsonArray("ar", "en");
        source["localization"] = JsonNode.Parse("""
            {"defaultLocale":"ar","translations":{"ar":{"direction":"rtl","overrides":{}},"en":{"direction":"ltr","overrides":{}}}}
            """);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, definition).Add(item => item.InitialLocale, initialLocale));

        await AssertStartupPendingAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        var workspace = component.Find(".workspace");
        await Assert.That(workspace.GetAttribute("lang")).IsEqualTo(locale);
        await Assert.That(workspace.GetAttribute("dir")).IsEqualTo(direction);
        await Assert.That(component.Find("#" + workspace.GetAttribute("aria-labelledby")).TextContent)
            .IsEqualTo(BrowserStrings.Get(key: "WorkspaceTitle", locale: locale));
        await Assert.That(component.Find("[role='status']").TextContent).IsEqualTo(BrowserStrings.Get(key: "Preparing", locale: locale));
        await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
        await Assert.That(context.Services.GetRequiredService<BrowserNavigationState>().Culture).IsEqualTo((locale, direction));

        await component.InvokeAsync(() => component.Render(parameters => parameters
            .Add(item => item.InitialLocale, locale == "ar" ? "en" : "ar"))).ConfigureAwait(continueOnCapturedContext: true);
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationField>()[0].Instance.Form.Locale).IsEqualTo(locale);
    }

    [Test]
    public async Task StartupRepeatedBeginAndRenderCannotBypassPaintOrReadImport()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        Definition definition = Definition();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        using var input = new ObservedStream();
        await component.InvokeAsync(component.Instance.BeginAsync).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.Definition, definition))).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(component.Instance.BeginAsync).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Instance.LoadAsync(input)).ConfigureAwait(continueOnCapturedContext: true);

        await AssertStartupPendingAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(input.Reads).IsEqualTo(0);
        await Assert.That(frames.StartupRequests).IsEqualTo(1);
        await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionFormModel form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(component.Instance.BeginAsync).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationField>()[0].Instance.Form).IsSameReferenceAs(form);
        await Assert.That(frames.StartupRequests).IsEqualTo(1);
    }

    [Test]
    public async Task StartupNavigationRetiresPendingWorkWithoutLossConfirmation()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await AssertStartupPendingAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextStartupAsync().ConfigureAwait(continueOnCapturedContext: true);
        var navigation = context.Services.GetRequiredService<BrowserNavigationState>();
        bool confirmed = false;

        bool left = await component.InvokeAsync(() => navigation.TryLeaveAsync(() =>
        {
            confirmed = true;
            return Task.FromResult(result: false);
        })).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(left).IsTrue();
        await Assert.That(confirmed).IsFalse();
        await Assert.That(navigation.IsActive).IsFalse();
        await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
        await AssertStartupPendingAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments("replacement")]
    [Arguments("removal")]
    [Arguments("discard")]
    public async Task StartupRetirementRejectsHeldPaint(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var host = RenderEditorHost(context, Definition());
        await AssertStartupPendingAsync(host).ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextStartupAsync().ConfigureAwait(continueOnCapturedContext: true);
        ConfigurationEditor editor = host.FindComponent<ConfigurationEditor>().Instance;

        if (transition == "replacement")
            await host.InvokeAsync(() => host.Render(parameters =>
                parameters.Add(item => item.Definition, Definition(prefix: "replacement", revision: 2)))).ConfigureAwait(continueOnCapturedContext: true);
        else if (transition == "removal")
            await host.InvokeAsync(() => host.Render(parameters => parameters.Add(item => item.Show, value: false))).ConfigureAwait(continueOnCapturedContext: true);
        else
            await host.InvokeAsync(editor.DiscardAsync).ConfigureAwait(continueOnCapturedContext: true);
        await host.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(host.FindAll("[data-field]")).IsEmpty();
        await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
        if (transition == "removal")
        {
            await frames.ModuleDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(host.FindAll(".workspace")).IsEmpty();
        }
        else
        {
            await AssertStartupPendingAsync(host).ConfigureAwait(continueOnCapturedContext: true);
            await StartAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
            if (transition == "replacement")
            {
                await CompleteAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(host.FindAll("[data-field^='setting']")).IsEmpty();
            }
            else
            {
                await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
                await Assert.That(host.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("before-entry");
                await Assert.That(host.FindAll("input, select, textarea, .configuration-editor__controls, [data-configuration-mount]")).IsEmpty();
                await host.InvokeAsync(editor.BeginAsync).ConfigureAwait(continueOnCapturedContext: true);
                await CompleteAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsTrue();
            }
        }
    }

    [Test]
    [Arguments("replacement")]
    [Arguments("removal")]
    [Arguments("discard")]
    [Arguments("disposal")]
    public async Task StartupRetirementDuringModuleImportCannotScheduleObsoletePaint(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime, holdImport: true);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var host = RenderEditorHost(context, Definition());
        await frames.ImportRequested.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await AssertStartupPendingAsync(host).ConfigureAwait(continueOnCapturedContext: true);
        ConfigurationEditor editor = host.FindComponent<ConfigurationEditor>().Instance;
        Task disposal = Task.CompletedTask;
        if (transition == "replacement")
            await host.InvokeAsync(() => host.Render(parameters =>
                parameters.Add(item => item.Definition, Definition(prefix: "replacement", revision: 2)))).ConfigureAwait(continueOnCapturedContext: true);
        else if (transition == "removal")
            await host.InvokeAsync(() => host.Render(parameters => parameters.Add(item => item.Show, value: false))).ConfigureAwait(continueOnCapturedContext: true);
        else if (transition == "discard")
            await host.InvokeAsync(editor.DiscardAsync).ConfigureAwait(continueOnCapturedContext: true);
        else
            await host.InvokeAsync(() => { disposal = editor.DisposeAsync().AsTask(); }).ConfigureAwait(continueOnCapturedContext: true);
        await host.InvokeAsync(frames.ReleaseImport).ConfigureAwait(continueOnCapturedContext: true);
        await disposal.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(host.FindAll("[data-field]")).IsEmpty();
        await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
        if (transition is "removal" or "disposal")
        {
            await frames.ModuleDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(frames.StartupRequests).IsEqualTo(0);
        }
        else
        {
            await StartAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(frames.StartupRequests).IsEqualTo(1);
            if (transition == "replacement")
            {
                await CompleteAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(host.FindAll("[data-field^='setting']")).IsEmpty();
            }
            else
            {
                await Assert.That(host.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("before-entry");
                await Assert.That(host.FindAll("[data-configuration-mount], input")).IsEmpty();
                await host.InvokeAsync(editor.BeginAsync).ConfigureAwait(continueOnCapturedContext: true);
                await CompleteAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
            }
        }
    }

    [Test]
    public async Task StartupDiscardReconstructionRetiresAnswersBeforePainting()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionFormModel previous = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.Find("[data-field='setting0'] input").InputAsync(new ChangeEventArgs { Value = "retired-answer" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(component.Instance.DiscardAsync).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(() => previous.Snapshot()).Throws<ObjectDisposedException>();
        await AssertStartupPendingAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Markup).DoesNotContain("retired-answer");
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("before-entry");
        await Assert.That(component.FindAll("[data-configuration-mount], input")).IsEmpty();
        await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
        await component.Find("[data-action='start-workspace']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationField>()[0].Instance.Form.Snapshot().Values).IsEmpty();
    }

    private static bool Busy<T>(IRenderedComponent<T> component) where T : class, IComponent =>
        component.Find("[data-configuration-mount]").GetAttribute("aria-busy") == "true";

    private static int? Pending<T>(IRenderedComponent<T> component) where T : class, IComponent
    {
        var mount = component.Find("[data-configuration-mount]");
        string? count = mount.GetAttribute("data-pending-fields");
        return (mount.GetAttribute("data-discovery-state"), count) switch
        {
            ("pending", "unknown") => null,
            ("complete", _) => int.Parse(count!, System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new InvalidOperationException("invalid-discovery-count-protocol")
        };
    }

    private static bool HasPending<T>(IRenderedComponent<T> component) where T : class, IComponent =>
        Pending(component) is not 0;

    private static async Task CompleteAsync<T>(IRenderedComponent<T> component, FrameBoundary frames) where T : class, IComponent
    {
        // Each iteration awaits a real pending boundary request, not a timer or
        // render-count expectation. Release runs its continuation on the renderer.
        while (Busy(component))
        {
            Frame frame = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(frame.Release).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private static async Task AssertStartupPendingAsync<T>(IRenderedComponent<T> component) where T : class, IComponent
    {
        await Assert.That(component.FindAll("[data-field], [data-required-count], progress, [data-workflow-step]")).IsEmpty();
        await Assert.That(component.Find(".workspace").GetAttribute("aria-busy")).IsEqualTo("true");
        await Assert.That(component.FindAll("[data-code='workspace-ready']")).IsEmpty();
        await Assert.That(component.Find("[role='status']").GetAttribute("data-code")).IsEqualTo("workspace-starting");
    }

    private static async Task StartAsync<T>(IRenderedComponent<T> component, FrameBoundary frames) where T : class, IComponent
    {
        await AssertStartupPendingAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        Frame startup = await frames.NextStartupAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(startup.Release).ConfigureAwait(continueOnCapturedContext: true);
    }

    private sealed class ObservedStream : MemoryStream
    {
        internal int Reads { get; private set; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ++Reads;
            return base.ReadAsync(buffer, cancellationToken);
        }
    }

    private static async Task AssertCompleteAsync<T>(IRenderedComponent<T> component) where T : class, IComponent
    {
        await Assert.That(Busy(component)).IsFalse();
        await Assert.That(Pending(component)).IsEqualTo(0);
        await Assert.That(component.Find("[data-configuration-mount]").GetAttribute("data-mount-state")).IsEqualTo("complete");
    }

    private static Task InvokeInputAsync(object callback, string value)
    {
        var args = new ChangeEventArgs { Value = value };
        return callback switch
        {
            EventCallback<ChangeEventArgs> typed => typed.InvokeAsync(args),
            EventCallback untyped => untyped.InvokeAsync(args),
            MulticastDelegate handler => new EventCallbackWorkItem(handler).InvokeAsync(args),
            _ => throw new InvalidOperationException("input-handler-missing")
        };
    }

    private static IRenderedComponent<MainLayout> RenderWorkspace(BunitContext context)
    {
        Definition definition = Definition();
        return context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));
    }

    private static IRenderedComponent<EditorHost> RenderEditorHost(BunitContext context, Definition definition)
    {
        context.ComponentFactories.Add(static () => new EditorHost());
        return context.Render<EditorHost>(parameters => parameters
            .Add(item => item.Definition, definition).Add(item => item.Show, value: true));
    }

    private sealed class EditorHost : ComponentBase
    {
        [Parameter] public Definition Definition { get; set; } = null!;
        [Parameter] public bool Show { get; set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (!Show) return;
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), Definition);
            builder.CloseComponent();
        }
    }

    private sealed class Frame(string kind)
    {
        // Inline continuations are deliberate: releasing on the renderer drains
        // the awaited JS result before assertions, including obsolete results
        // that correctly cause no render and therefore have no render event.
        internal TaskCompletionSource Completion { get; } = new();
        internal string Kind { get; } = kind;
        internal void Release() => Completion.TrySetResult();
    }

    private sealed class FrameBoundary : IJSRuntime, IDisposable
    {
        private readonly IJSRuntime _fallback;
        private readonly FrameModule _module;
        private readonly Channel<Frame> _frames = Channel.CreateUnbounded<Frame>();
        private readonly Channel<Frame> _startupFrames = Channel.CreateUnbounded<Frame>();
        private readonly List<Frame> _requested = [];
        private readonly TaskCompletionSource<IJSObjectReference> _import = new();
        private readonly bool _holdSettlement;
        private bool _disposed;
        internal int FocusCalls { get; private set; }
        internal int StartupRequests { get; private set; }
        internal bool CancelDisconnect { get; init; }
        internal TaskCompletionSource ImportRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ModuleDisposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task<Frame> NextAsync() => _frames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        internal Task<Frame> NextStartupAsync() => _startupFrames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        internal void ReleaseImport() => _import.TrySetResult(_module);

        internal FrameBoundary(IJSRuntime fallback, bool holdSettlement = false, bool holdImport = false)
        {
            _fallback = fallback;
            _holdSettlement = holdSettlement;
            _module = new FrameModule(this);
            if (!holdImport) ReleaseImport();
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import" && args?.FirstOrDefault()?.ToString() == "./js/configuration-rendering.js")
            {
                ImportRequested.TrySetResult();
                return (TValue)await _import.Task.ConfigureAwait(continueOnCapturedContext: true);
            }
            if (identifier.Contains("focus", StringComparison.OrdinalIgnoreCase)) ++FocusCalls;
            return await _fallback.InvokeAsync<TValue>(identifier, cancellationToken, args).ConfigureAwait(continueOnCapturedContext: true);
        }

        public void Dispose()
        {
            _disposed = true;
            ReleaseImport();
            foreach (Frame frame in _requested) frame.Release();
            _module.Dispose();
        }

        private sealed class FrameModule(FrameBoundary owner) : IJSObjectReference, IDisposable
        {
            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
                InvokeAsync<TValue>(identifier, CancellationToken.None, args);

            public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            {
                if (identifier == "unobserveHeaderHeight" && owner.CancelDisconnect)
                    throw new OperationCanceledException();
                bool settlement = identifier == "revealFocusedControl";
                bool startup = identifier == "paintWorkspace";
                if (!settlement && !startup && identifier is not ("nextFrame" or "nextTask"))
                    throw new InvalidOperationException("unexpected-render-boundary");
                if (settlement || startup)
                {
                    if (args is not [ElementReference, string])
                        throw new InvalidOperationException("settlement-requires-owner-and-generation-only");
                    if (settlement && !owner._holdSettlement) return default!;
                }
                else if (args is { Length: > 0 }) throw new InvalidOperationException("render-boundary-must-not-receive-answers");
                if (owner._disposed) return default!;
                var frame = new Frame(identifier);
                owner._requested.Add(frame);
                if (startup)
                {
                    ++owner.StartupRequests;
                    owner._startupFrames.Writer.TryWrite(frame);
                }
                else owner._frames.Writer.TryWrite(frame);
                await frame.Completion.Task.ConfigureAwait(continueOnCapturedContext: true);
                return default!;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }

            public void Dispose() => owner.ModuleDisposed.TrySetResult();
        }
    }
}
