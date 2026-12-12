namespace Configurator.Browser.Components.Configuration;

using System.Globalization;
using Configurator.Browser.Resources;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

/// <summary>Owns one private editor, not a second accepted answer workspace.</summary>
public partial class ConfigurationDeveloper : ComponentBase
{
    [Inject] private IJSRuntime Javascript { get; set; } = null!;
    [Parameter, EditorRequired] public DefinitionFormModel Form { get; set; } = null!;
    [Parameter] public string? EnvironmentArtifactId { get; set; }
    [Parameter] public EventCallback<bool> DirtyChanged { get; set; }
    [Parameter] public EventCallback RequestConsent { get; set; }
    [Parameter] public Func<ElementReference>? CustodyAnchor { get; set; }
    [Parameter] public string WorkspaceLifetime { get; set; } = string.Empty;

    private readonly string _id = "developer-" + Guid.NewGuid().ToString("N");
    private ElementReference _host;
    private ElementReference _resolutionHeading;
    private ElementReference _retiredNotice;
    private bool _focusResolution;
    private long _transitionGeneration;
    private const int PageSize = 50;

    /// <summary>Includes provisional work; mounting a clean editor is not pending answer work.</summary>
    public bool HasWork => IsDirty || Editor.Operations.Busy || Editor.Operations.Preview?.Candidate is not null;
    public bool IsDirty => Editor.IsDirty;

    private DeveloperEditorSession? _editor;
    private DeveloperEditorSession Editor => _editor ??= new(this);

    internal IJSRuntime Runtime => Javascript;
    internal ElementReference Host => _host;
    internal string EditorId => _id;
    internal Task RefreshAsync() => InvokeAsync(StateHasChanged);

    internal string HelpId => _id + "-help";
    private IEnumerable<(string Name, string State)> Coverage => Editor.Session?.EnvironmentScope is { } environment
        ? environment.Coverage.Select(item => (item.Key, item.Kind.ToString()))
        : (Editor.Session?.Coverage ?? []).Select(item => (item.Path.ToPointer(), item.Editable ? "Editable" : "Protected"));
    private int CoverageCount => Coverage.Count();
    private int CoveragePages => Math.Max(val1: 1, val2: (CoverageCount + PageSize - 1) / PageSize);
    private static string LocalizedText(string key, string locale) =>
        BrowserStrings.Get(key: key is "Ready" or "Cancel" ? "Developer" + key : key, locale: locale);
    internal string Text(string key) => LocalizedText(key: key, locale: Form.Locale);
    private string FormatText(string key, params object[] arguments) => string.Format(CultureInfo.GetCultureInfo(Form.Locale), Text(key), arguments);

    /// <summary>Root mode labels share the panel's owned English/Arabic resources.</summary>
    public static string ModeLabel(bool developer, string locale) =>
        LocalizedText(key: developer ? "DeveloperMode" : "FormMode", locale: locale);

    protected override void OnParametersSet() => Editor.ObserveForm();

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (Editor.Disposed) return;
        if (Editor.FocusRetired && !await FocusRetiredAsync().ConfigureAwait(continueOnCapturedContext: true)) return;
        if (!await Editor.Interop.UpdateMetadataAsync().ConfigureAwait(continueOnCapturedContext: true)) return;
        if (_focusResolution && Editor.Resolution is not null)
        {
            _focusResolution = false;
            long generation = Editor.Generation;
            await _resolutionHeading.FocusAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (Editor.Disposed || generation != Editor.Generation) return;
        }
        await Editor.Interop.MountAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task<bool> FocusRetiredAsync()
    {
        Editor.FocusRetired = false;
        if (!Editor.Permitted || !Editor.Retired) return true;
        long generation = Editor.Generation;
        await _retiredNotice.FocusAsync().ConfigureAwait(continueOnCapturedContext: true);
        return !Editor.Disposed && generation == Editor.Generation;
    }

    /// <summary>Only version/dirty/history metadata crosses back from the private editor.</summary>
    [JSInvokable]
    public Task OnEditorChangedAsync(long generation, long version, bool dirty, bool historyLimited)
        => Editor.OnEditorChangedAsync(generation: generation, version: version, dirty: dirty, historyLimited: historyLimited);

    /// <summary>Waits for an explicit Apply/Discard/Stay choice; clean preferences never enter this gate.</summary>
    public async Task<bool> ResolvePendingAsync()
    {
        if (Editor.Disposed) return false;
        if (!IsDirty && !Editor.Operations.Busy) return true;
        if (Editor.Resolution is null)
        {
            Editor.Resolution = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _focusResolution = true;
        }
        Task<bool> decision = Editor.Resolution.Task;
        await InvokeAsync(StateHasChanged).ConfigureAwait(continueOnCapturedContext: true);
        if (Editor.Disposed) return false;
        return await decision.ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task ResolveAsync(string choice)
    {
        if (Editor.Resolution is not { } resolution || Editor.Operations.Busy) return;
        if (choice == "apply" && !await ApplyPendingAsync(resolution).ConfigureAwait(continueOnCapturedContext: true)) return;
        Editor.Resolution = null;
        if (choice == "discard") await RetireAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (Editor.Disposed) { resolution.TrySetResult(result: false); return; }
        resolution.TrySetResult(choice != "stay");
        if (choice == "stay") await FocusEditorAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task<bool> ApplyPendingAsync(TaskCompletionSource<bool> resolution)
    {
        long transition = _transitionGeneration;
        bool applied = await Editor.Operations.ApplyAsync().ConfigureAwait(continueOnCapturedContext: true);
        return !Editor.Disposed && transition == _transitionGeneration && ReferenceEquals(objA: Editor.Resolution, objB: resolution)
            && applied && !IsDirty && !Editor.Operations.Busy;
    }

    private Task PendingKeyAsync(KeyboardEventArgs args) => args.Key == "Escape" ? ResolveAsync("stay") : Task.CompletedTask;
    private async Task FocusEditorAsync()
    {
        if (Editor.Session is not { } session || Editor.Interop.Bridge is not { } bridge || !Editor.ModelReady || !Editor.Permitted) return;
        long generation = Editor.Generation;
        CancellationToken token = Editor.Token;
        await bridge.InvokeVoidAsync("focus", generation, Editor.Version).ConfigureAwait(continueOnCapturedContext: true);
        if (!Editor.LeaseCurrent(generation, session, token)) return;
    }

    private async Task RepresentationChangedAsync(ChangeEventArgs args)
    {
        DefinitionDocumentRepresentation representation = args.Value?.ToString() == "environment"
            ? DefinitionDocumentRepresentation.Environment : DefinitionDocumentRepresentation.Canonical;
        if (representation == Editor.Representation || representation == DefinitionDocumentRepresentation.Environment && EnvironmentArtifactId is null) return;
        DefinitionFormModel form = Form;
        long transition = ++_transitionGeneration;
        if (!await ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true) || !TransitionCurrent(form, transition)) return;
        await RetireAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (!TransitionCurrent(form, transition)) return;
        Editor.ArtifactId = EnvironmentArtifactId;
        Editor.Representation = representation;
        Editor.Mode = DefinitionDocumentApplyMode.Merge;
        Editor.OpenSelectedRepresentation();
    }

    private bool TransitionCurrent(DefinitionFormModel form, long transition) =>
        !Editor.Disposed && transition == _transitionGeneration && ReferenceEquals(objA: Form, objB: form);

    private void ModeChanged(ChangeEventArgs args)
    {
        Editor.Mode = args.Value?.ToString() == "replace" ? DefinitionDocumentApplyMode.ReplaceRepresentedScope : DefinitionDocumentApplyMode.Merge;
        Editor.Session?.InvalidateText();
        Editor.Operations.CancelOperation();
        Editor.Diagnostics = [];
        Editor.SetStatus(status: "Changed", code: "developer-mode-changed");
    }

    private async Task ReopenAsync()
    {
        DefinitionFormModel form = Form;
        await RetireAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (Editor.Disposed || !ReferenceEquals(objA: Form, objB: form)) return;
        Editor.OpenSelectedRepresentation();
    }

    private async Task CancelEditingAsync()
    {
        Task retirement = RetireAsync();
        long generation = Editor.Generation;
        await retirement.ConfigureAwait(continueOnCapturedContext: true);
        if (!Editor.Disposed && generation == Editor.Generation && Editor.Permitted && Editor.Retired) Editor.FocusRetired = true;
    }

    /// <summary>Immediately invalidates managed authority, then destroys JS before releasing its callback.</summary>
    public Task RetireAsync() => Editor.RetireAsync();

    public async ValueTask DisposeAsync()
    {
        await Editor.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        GC.SuppressFinalize(this);
    }

    internal sealed record CompletionItem(string Label, string Apply, string Detail, string Type);

    internal sealed record EditorOptions
    {
        public required byte[] Source { get; init; }
        public required string Representation { get; init; }
        public required string Label { get; init; }
        public required string DescribedBy { get; init; }
        public required string Locale { get; init; }
        public required IReadOnlyList<CompletionItem> CompletionItems { get; init; }
        public required Dictionary<string, string> Phrases { get; init; }
        public required ElementReference CustodyAnchor { get; init; }
        public required string WorkspaceLifetime { get; init; }
        public required string EditorLifetime { get; init; }
    }

    internal sealed record EditorState(long Version, bool Dirty, bool HistoryLimited);
}
