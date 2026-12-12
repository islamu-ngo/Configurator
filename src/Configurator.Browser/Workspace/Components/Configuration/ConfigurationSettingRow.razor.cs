namespace Configurator.Browser.Components.Configuration;

using System.Globalization;
using System.Text.Json;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

/// <summary>
/// Lightweight semantic HTML5 control row for scalar, choice, and toggle settings in continuous views.
/// Retains zero answer buffers: all raw drafts and consent checks remain owned by <see cref="DefinitionFormModel"/>.
/// </summary>
public partial class ConfigurationSettingRow
{
    [Inject] private IJSRuntime Javascript { get; set; } = null!;
    [Parameter, EditorRequired] public DefinitionFormModel Form { get; set; } = null!;
    [Parameter, EditorRequired] public DefinitionNode Schema { get; set; } = null!;
    [Parameter, EditorRequired] public IReadOnlyList<string> Path { get; set; } = [];
    [Parameter] public string Identity { get; set; } = string.Empty;
    [Parameter] public DefinitionPath Location { get; set; } = default!;
    [Parameter] public DefinitionValidationResult? Validation { get; set; }
    [Parameter] public bool RequiredOverride { get; set; }
    [Parameter] public bool SectionAllRequired { get; set; }
    [Parameter] public bool InheritedSecret { get; set; }
    [Parameter] public string? TitleOverride { get; set; }
    [Parameter] public bool FocusFirstControl { get; set; }
    [Parameter] public long FocusGeneration { get; set; }
    [Parameter] public IReadOnlyList<string> FocusPath { get; set; } = [];
    [CascadingParameter(Name = "WorkspaceConsentAction")] public EventCallback RequestSecretConsent { get; set; }
    [CascadingParameter(Name = "OnFieldFocused")] public Action<DefinitionPath>? OnFieldFocused { get; set; }
    [CascadingParameter(Name = "OnWorkspaceKeyDown")] public Func<KeyboardEventArgs, Task>? OnWorkspaceKeyDown { get; set; }
    [CascadingParameter(Name = "SuggestionReviewRequested")] private EventCallback<DefinitionPath> SuggestionReviewRequested { get; set; }

    private ElementReference _controlElement;
    private bool _suppressParameterRender;

    private DefinitionSessionPrivacy _lastPrivacy;
    private long _controlGeneration;
    private long _actionGeneration;
    private long _lastInputRevision = -1;
    private long _observedFocusGeneration;
    private bool _focusedForRequest;
    private bool _focusAfterAction;
    private bool _secretRevealed;
    private long _secretRevision = -1;
    private bool _selfRenderRequested;
    private bool _disposed;
    private Func<(IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys)>? _getBindingsDelegate;

    private readonly ConfigurationFieldParameters _parameters = new();
    private readonly ConfigurationFieldRenderState _render = new();
    private ConfigurationSettingRowDisplay? _view;
    private ConfigurationSettingRowDisplay View => _view ??= new(this);
    private ConfigurationFieldRenderInput RenderInput => new()
    {
        Form = Form,
        Schema = Schema,
        Validation = Validation,
        Identity = Identity,
        Location = View.EditorPath,
        RequiredOverride = RequiredOverride,
        SectionAllRequired = SectionAllRequired,
        InheritedSecret = InheritedSecret,
        TitleOverride = TitleOverride,
        FocusFirstControl = FocusFirstControl,
        FocusGeneration = FocusGeneration,
        FocusPath = FocusPath,
        Path = Path
    };

    private Func<(IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys)> GetBindingsDelegate =>
        _getBindingsDelegate ??= () => Form.GetEditorBindings(Path);

    public override Task SetParametersAsync(ParameterView parameters)
    {
        DefinitionFormModel form = parameters.TryGetValue<DefinitionFormModel>(nameof(Form), out var suppliedForm)
            ? suppliedForm : Form;
        _suppressParameterRender = _parameters.Unchanged(parameters, form, this);
        try
        {
            Task updating = base.SetParametersAsync(parameters);
            _parameters.Remember(form);
            return updating;
        }
        finally
        {
            _suppressParameterRender = false;
        }
    }

    protected override bool ShouldRender() => _selfRenderRequested || (!_suppressParameterRender && !_render.Suppressed);

    protected override void OnParametersSet()
    {
        if (Path.Count == 1 && View.RootInput is null)
            View.RootInput = Form.GetFieldEditor(Path[0]).Input;
        if (_suppressParameterRender) return;
        if (_render.TrySuppress(RenderInput, !_selfRenderRequested)) return;
        UpdateSession();
    }

    private void UpdateSession()
    {
        if (!ReferenceEquals(objA: _render.RenderedForm, objB: Form) || _lastPrivacy != Form.SessionPrivacy)
        {
            ++_controlGeneration;
            ++_actionGeneration;
            View.Invalid = false;
            _secretRevealed = false;
            View.RootInput = Path.Count == 1 ? Form.GetFieldEditor(Path[0]).Input : null;
        }
        else if (_secretRevision != Form.InputRevision && _secretRevealed && View.IsMultilineSecret)
        {
            ++_controlGeneration;
            _secretRevealed = false;
        }

        _secretRevision = Form.InputRevision;
        View.Metadata = Form.GetEditorPresentation(View.EditorPath);
        _lastPrivacy = Form.SessionPrivacy;
    }

    protected override void OnAfterRender(bool firstRender) => _render.Remember(RenderInput, Path.Count > 0);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        _selfRenderRequested = false;
        if (_focusAfterAction)
        {
            _focusAfterAction = false;
            if (View.CanEdit && !string.IsNullOrEmpty(_controlElement.Id))
                await _controlElement.FocusAsync(preventScroll: true).ConfigureAwait(continueOnCapturedContext: true);
        }
        if (!FocusFirstControl)
        {
            _focusedForRequest = false;
            return;
        }
        if (_observedFocusGeneration != FocusGeneration)
        {
            _focusedForRequest = false;
            _observedFocusGeneration = FocusGeneration;
        }
        if (_focusedForRequest || !View.CanEdit || string.IsNullOrEmpty(_controlElement.Id)) return;
        _focusedForRequest = true;
        await _controlElement.FocusAsync(preventScroll: false).ConfigureAwait(continueOnCapturedContext: true);
    }

    private bool IsSynchronizedRevision(long expectedRevision) =>
        _render.IsSynchronized(expectedRevision: expectedRevision, currentRevision: Form.InputRevision);

    private bool IsCurrentControl(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation) =>
        !_disposed && generation == _controlGeneration && ReferenceEquals(objA: Form, objB: form) &&
        IsSynchronizedRevision(revision) && Path.SequenceEqual(path) && View.CanEdit;

    private bool IsCurrentAction(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation, bool requiresEdit = true) =>
        !_disposed && generation == _actionGeneration && ReferenceEquals(objA: Form, objB: form) &&
        IsSynchronizedRevision(revision) && Path.SequenceEqual(path) && (!requiresEdit || View.CanEdit);

    private void EditScalarText(string? text, DefinitionFormModel expectedForm, IReadOnlyList<string> expectedPath,
        long expectedRevision, long expectedControlGeneration, bool changeOnly)
    {
        if (!IsCurrentControl(expectedForm, expectedPath, revision: expectedRevision, generation: expectedControlGeneration)) return;
        string normalized = text ?? string.Empty;
        if (changeOnly && _lastInputRevision == expectedRevision && View.TextFor(View.CanEdit) == normalized) return;
        _selfRenderRequested = true;
        bool keepMultilineVisible = View.IsMultilineSecret && _secretRevealed;
        View.Invalid = !Form.EditValue(View.EditorPath, normalized);
        if (keepMultilineVisible) { _secretRevealed = true; _secretRevision = Form.InputRevision; }
        _lastInputRevision = changeOnly ? -1 : Form.InputRevision;
    }

    private void EditSelect(ChangeEventArgs args, DefinitionFormModel expectedForm, IReadOnlyList<string> expectedPath,
        long expectedRevision, long expectedControlGeneration)
    {
        if (!IsCurrentControl(expectedForm, expectedPath, revision: expectedRevision, generation: expectedControlGeneration)) return;
        string selection = args.Value?.ToString() ?? string.Empty;
        _selfRenderRequested = true;
        if (selection.Length == 0)
        {
            View.Invalid = !Form.EditValue(View.EditorPath, null);
            return;
        }
        if (View.HasChoices)
        {
            if (!int.TryParse(selection, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
                index < 0 || index >= View.Choices.GetArrayLength())
                return;
            View.Invalid = !Form.SetValue(View.EditorPath, View.Choices[index]);
            if (View.IsMasked)
            {
                ++_controlGeneration;
                _focusAfterAction = true;
            }
            return;
        }
        View.Invalid = !Form.EditValue(View.EditorPath, selection);
    }

    private void ToggleSwitch(DefinitionFormModel expectedForm, IReadOnlyList<string> expectedPath,
        long expectedRevision, long expectedControlGeneration)
    {
        if (!IsCurrentControl(expectedForm, expectedPath, revision: expectedRevision, generation: expectedControlGeneration)) return;
        string next = View.Value is { ValueKind: JsonValueKind.True } ? "false" : "true";
        _selfRenderRequested = true;
        View.Invalid = !Form.EditValue(View.EditorPath, next);
    }

    private void OmitCurrent(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (!IsCurrentAction(form, path, revision: revision, generation: generation)) return;
        if (!Form.EditValue(View.EditorPath, null)) return;
        _selfRenderRequested = true;
        View.Invalid = false;
        _focusAfterAction = true;
    }

    private void Reset(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (!IsCurrentAction(form, path, revision: revision, generation: generation, requiresEdit: false) || !View.CorrectionFacts.CanReset) return;
        Form.ResetValue(View.EditorPath);
        _selfRenderRequested = true;
        View.Invalid = false;
    }

    private Task Suggest(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (!IsCurrentAction(form, path, revision: revision, generation: generation) || !View.CorrectionFacts.CanApplySuggestion) return Task.CompletedTask;
        if (Schema.PresentationMetadata.SuggestedSource is not null)
        {
            if (!SuggestionReviewRequested.HasDelegate) throw new InvalidOperationException("suggestion-review-owner-missing");
            return SuggestionReviewRequested.InvokeAsync(View.EditorPath);
        }
        Form.ApplySuggestion(View.EditorPath);
        _selfRenderRequested = true;
        View.Invalid = false;
        return Task.CompletedTask;
    }

    private void SupplyNull(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (!IsCurrentAction(form, path, revision: revision, generation: generation) || !View.CorrectionFacts.CanSetNull) return;
        Form.SetNull(View.EditorPath);
        _selfRenderRequested = true;
        View.Invalid = false;
    }

    private void SetSecretRevealed(bool revealed)
    {
        _selfRenderRequested = true;
        if (View.IsMultilineSecret && revealed != _secretRevealed)
        {
            ++_controlGeneration;
            if (revealed) _focusAfterAction = true;
        }
        _secretRevealed = revealed;
    }

    private Task FocusControlAsync() => !View.CanEdit || string.IsNullOrEmpty(_controlElement.Id)
        ? Task.CompletedTask : _controlElement.FocusAsync(preventScroll: true).AsTask();

    private Task HandleControlKeyDownAsync(KeyboardEventArgs args) =>
        !args.CtrlKey && !args.MetaKey && !args.AltKey && args.Key is "/" or "?"
            ? Task.CompletedTask
            : (OnWorkspaceKeyDown?.Invoke(args) ?? Task.CompletedTask);

    private void NotifyFocused() => OnFieldFocused?.Invoke(View.EditorPath);

    private async Task CopyWireKeyAsync()
    {
        if (_disposed || View.Metadata is not { HasCopyableWireToken: true } presentation) return;
        await BrowserArtifactExport.CopyPublicTextAsync(Javascript, presentation.WireToken).ConfigureAwait(continueOnCapturedContext: true);
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || _disposed) return;
        _disposed = true;
        ++_controlGeneration;
        ++_actionGeneration;
        View.Invalid = false;
        _secretRevealed = false;
        View.RootInput = null;
        _render.Clear();
        _controlElement = default;
    }
}
