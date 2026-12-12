namespace Configurator.Browser.Components.Configuration;

using Configurator.Browser.Components.Common;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;

public partial class ConfigurationField
{
    [Inject] private IJSRuntime Javascript { get; set; } = null!;
    [Parameter, EditorRequired] public DefinitionFormModel Form { get; set; } = null!;
    [CascadingParameter(Name = "WorkspaceConsentAction")] public EventCallback RequestSecretConsent { get; set; }
    [Parameter, EditorRequired] public DefinitionNode Schema { get; set; } = null!;
    [Parameter, EditorRequired] public ConfigurationMountNode MountNode { get; set; } = null!;
    [Parameter, EditorRequired] public long MountRevision { get; set; } = -1;
    [Parameter, EditorRequired] public IReadOnlyList<string> Path { get; set; } = [];
    [Parameter] public bool LiteralPath { get; set; }
    [CascadingParameter(Name = "OnFieldFocused")] private Action<DefinitionPath>? OnFieldFocused { get; set; }
    [CascadingParameter(Name = "OnWorkspaceKeyDown")] private Func<KeyboardEventArgs, Task>? OnWorkspaceKeyDown { get; set; }
    [CascadingParameter(Name = "SuggestionReviewRequested")] private EventCallback<DefinitionPath> SuggestionReviewRequested { get; set; }
    [Parameter] public DefinitionValidationResult? Validation { get; set; }
    [Parameter] public EventCallback<(string Id, string FieldId, bool Invalid)> ValidationChanged { get; set; }
    [Parameter] public bool InheritedSecret { get; set; }
    [Parameter] public bool? RequiredOverride { get; set; }
    [Parameter] public bool SectionAllRequired { get; set; }
    [Parameter] public string? TitleOverride { get; set; }
    [Parameter] public bool FocusFirstControl { get; set; }
    [Parameter] public long FocusGeneration { get; set; }
    [Parameter] public int FocusRow { get; set; } = -1;
    [Parameter] public IReadOnlyList<string> FocusPath { get; set; } = [];
    private ElementReference _addButton;
    private ElementReference _group;
    private ElementReference _radioGroup;
    private MudSelect<string>? _choiceControl;
    private ChoiceCardsField? _choiceCards;
    private CheckboxGroupField? _checkboxGroup;
    private MudSelect<string>? _variantControl;
    private MudTextField<string>? _mapKeyControl;
    private AppTextField? _textControl;
    private bool _focusedForRequest;
    private long _observedFocusGeneration;
    private DefinitionFormModel? _rootForm;
    private bool _suppressParameterRender;
    private DefinitionSessionPrivacy _lastPrivacy;
    private readonly ConfigurationFieldParameters _parameters = new();
    private readonly ConfigurationFieldRenderState _render = new();
    private ConfigurationFieldView? _view;
    private ConfigurationFieldEdits? _edits;
    private ConfigurationFieldView View => _view ??= new(this);
    private ConfigurationFieldEdits Edits => _edits ??= new(this, View, _render);
    internal EventCallback<DefinitionPath> ReviewSuggestion => SuggestionReviewRequested;

    private ConfigurationFieldRenderInput RenderInput => new()
    {
        Form = Form,
        Schema = Schema,
        Validation = Validation,
        Identity = View.ControlId,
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

    private string FieldPathKey => _render.FieldPathKey(Path);
    private IReadOnlyList<string> CurrentPathSnapshot => _render.Snapshot(Path);
    private string[] ChildPath(string segment) => _render.ChildPath(Path, segment);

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

    // Cascading consent callbacks can arrive before the owner reconciles row paths.
    // Only parameters belonging to the current input revision may render that tree.
    protected override bool ShouldRender() => Edits.RenderRequested || (!_suppressParameterRender && !_render.Suppressed && MountRevision == Form.InputRevision);

    private DefinitionPath EditorLocation(IReadOnlyList<string> path) => DefinitionPath.FromSegments(LiteralPath ? path
        : new[] { Form.GetFieldEditor(path[0]).Input.Definition.Name }.Concat(path.Skip(1)));
    private void ExpandEditor() => Form.SetEditorExpanded(View.EditorPath, expanded: true);
    private void ToggleOptionalEditors() => Form.SetEditorExpanded(View.EditorPath, !View.OptionalEditorsExpanded);
    private void NotifyFocused() => OnFieldFocused?.Invoke(View.EditorPath);
    private void NotifyBlurred()
    {
        if (Edits.Retired || !View.IsVisible || !View.CanEdit) return;
        if (!View.Blurred)
        {
            View.Blurred = true;
            Edits.RenderRequested = true;
        }
        Form.MarkFieldTouched(View.EditorPath);
    }
    private async Task CopyWireKeyAsync()
    {
        if (Edits.Retired || View.Metadata is not { HasCopyableWireToken: true } presentation) return;
        await Configurator.Browser.Services.BrowserArtifactExport.CopyPublicTextAsync(Javascript, presentation.WireToken).ConfigureAwait(continueOnCapturedContext: true);
    }
    private Func<(IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys)>? _getBindingsDelegate;
    private Func<(IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys)> GetBindingsDelegate =>
        _getBindingsDelegate ??= InspectorBindings;

    protected override void OnParametersSet()
    {
        // A field first mounted by a stale plan still renders once; bind its root input before deferring the rest.
        if (!LiteralPath && View.RootInput is null) View.RootInput = Form.GetFieldEditor(Path[0]).Input;
        if (MountRevision != Form.InputRevision)
        {
            _render.Invalidate();
            return;
        }
        if (_suppressParameterRender || _render.TrySuppress(RenderInput, CanReuseScalar)) return;

        bool sessionChanged = !ReferenceEquals(objA: _rootForm, objB: Form) || _lastPrivacy != Form.SessionPrivacy;
        UpdateSession(sessionChanged);
        UpdateMount(sessionChanged);
        _render.Remember(RenderInput, !LiteralPath && MountNode.Admitted && MountNode.Children.Count == 0 &&
            View.Type is not ("object" or "array"));
    }

    private bool CanReuseScalar => !Edits.RenderRequested && !LiteralPath && !View.HasChoices &&
        MountNode is { Admitted: true, Children.Count: 0 };

    private void UpdateSession(bool sessionChanged)
    {
        if (Edits.PendingFocusIdentity is not null && (Edits.PendingFocusRevision != Form.InputRevision || sessionChanged ||
            !ConfigurationMountPlan.Descendants([MountNode]).Any(node => node.Identity == Edits.PendingFocusIdentity)))
            Edits.ClearPendingFocus();
        if (sessionChanged) View.Blurred = false;
        Edits.UpdateSecret(sessionChanged);
        View.Metadata = Form.GetEditorPresentation(View.EditorPath);
    }

    private void UpdateMount(bool sessionChanged)
    {
        var correctionFacts = View.CorrectionFacts;
        bool canEdit = correctionFacts.CanEdit;
        bool visible = View.IsVisible;
        bool actionsMounted = visible && (canEdit || correctionFacts.CanReset);
        Edits.UpdateActions(actionsMounted: actionsMounted, sessionChanged: sessionChanged);
        _lastPrivacy = Form.SessionPrivacy;
        bool controlMounted = visible && canEdit && (View.Type is not ("object" or "array") || View.UseCheckboxGroup);
        bool radiosMounted = controlMounted && !correctionFacts.RequiresMasking
            && !View.HasChoices && View.Type == "boolean";
        Edits.UpdateControl(controlMounted: controlMounted, radiosMounted: radiosMounted);
        UpdateRootInput();
        Edits.SetInvalid(canEdit && Form.HasInputError(View.EditorPath));
    }

    private void UpdateRootInput()
    {
        if (!LiteralPath && (!ReferenceEquals(objA: _rootForm, objB: Form) || View.RootInput?.Definition.Id.ToString() != Path[0]))
        {
            _rootForm = Form;
            View.RootInput = Form.GetFieldEditor(Path[0]).Input;
        }
        if (!FocusFirstControl || _observedFocusGeneration != FocusGeneration) _focusedForRequest = false;
        _observedFocusGeneration = FocusGeneration;
        _rootForm = Form;
    }
    private (IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys) InspectorBindings()
    {
        if (!LiteralPath) return Form.GetEditorBindings(Path);
        DefinitionNodeState? state = Form.GetEditorState(View.EditorPath);
        return state is null || state.FieldId.Length == 0
            ? ([], [])
            : Form.GetEditorBindings([state.FieldId, .. state.RelativePath]);
    }
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        Edits.RenderRequested = false;
        bool pendingFocusMounted = PendingFocusTarget is { Admitted: true };
        if (Edits.FocusAfterAction) await RestoreActionFocusAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (Edits.FocusObjectChildren && pendingFocusMounted && !CanFocus(Schema, Path))
            await _group.FocusAsync(preventScroll: true).ConfigureAwait(continueOnCapturedContext: true);
        if (pendingFocusMounted) Edits.ClearPendingFocus();
        await FocusRequestedControlAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (!Edits.FocusAdd) return;
        Edits.FocusAdd = false;
        await _addButton.FocusAsync(preventScroll: true).ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task RestoreActionFocusAsync()
    {
        Edits.FocusAfterAction = false;
        if (View.CanEdit && View.IsVisible)
        {
            if (View.Type is "object" or "array") await _group.FocusAsync(preventScroll: true).ConfigureAwait(continueOnCapturedContext: true);
            else await FocusScalarAsync(preventScroll: true).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private bool HasFocusableRows => View.Type == "array" && View.Count != 0 && !View.UseCheckboxGroup;

    private async Task FocusRequestedControlAsync()
    {
        if (!FocusFirstControl || _focusedForRequest || !View.CanEdit) return;
        if (View.Type == "object")
        {
            if (FocusPath.Count != Path.Count) return;
            _focusedForRequest = true;
            await FocusObjectAsync().ConfigureAwait(continueOnCapturedContext: true);
            return;
        }
        if (HasFocusableRows) return;
        _focusedForRequest = true;
        if (View.Type == "array" && !View.UseCheckboxGroup) await _addButton.FocusAsync().ConfigureAwait(continueOnCapturedContext: true);
        else await FocusScalarAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task FocusObjectAsync()
    {
        if (_variantControl is not null) await _variantControl.FocusAsync().ConfigureAwait(continueOnCapturedContext: true);
        else if (_mapKeyControl is not null) await _mapKeyControl.FocusAsync().ConfigureAwait(continueOnCapturedContext: true);
        else await _group.FocusAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task FocusScalarAsync(bool preventScroll = false)
    {
        if (ChoiceGroup is { } element)
        {
            DefinitionFormModel form = Form;
            long revision = form.InputRevision;
            long generation = Edits.ControlGeneration;
            long focusGeneration = FocusGeneration;
            string controlId = View.ControlId;
            IJSObjectReference module =
                await Javascript.InvokeAsync<IJSObjectReference>("import", "./js/configuration-rendering.js").ConfigureAwait(continueOnCapturedContext: true);
            await using var lifetime = module.ConfigureAwait(continueOnCapturedContext: true);
            if (!CanFocusChoice(form, revision: revision, generation: generation,
                focusGeneration: focusGeneration, controlId)) return;
            await module.InvokeVoidAsync("focusChoice", element, preventScroll).ConfigureAwait(continueOnCapturedContext: true);
        }
        else if (_textControl is not null && !View.HasChoices && (View.Type != "boolean" || View.IsMasked))
            await _textControl.FocusAsync().ConfigureAwait(continueOnCapturedContext: true);
        else if (_choiceControl is not null) await _choiceControl.FocusAsync().ConfigureAwait(continueOnCapturedContext: true);
    }
    // The control may be replaced or lose edit access while the JS module is loading.
    private bool CanFocusChoice(DefinitionFormModel form, long revision, long generation, long focusGeneration, string controlId) =>
        !Edits.Retired && Edits.ControlMounted && generation == Edits.ControlGeneration && focusGeneration == FocusGeneration
        && ReferenceEquals(objA: form, objB: Form) && revision == form.InputRevision && View.ControlId == controlId
        && ChoiceGroup is not null && View.IsVisible && View.CanEdit;

    private ElementReference? ChoiceGroup => View.UseRadios ? _radioGroup
        : View.UseChoiceCards ? _choiceCards?.Group
        : View.UseCheckboxGroup ? _checkboxGroup?.Group : null;
    private bool CanFocus(DefinitionNode schema, IReadOnlyList<string> path)
    {
        if (FocusPath.Count > 0 && !FocusPath.Take(path.Count).SequenceEqual(path)) return false;
        DefinitionPath location = EditorLocation(path);
        if (location == Form.Definition.Presentation?.OutputSelector?.Location || !Form.GetFieldValidation(location).CanEdit)
            return false;
        if (schema.Type != DefinitionNodeType.Mapping) return true;
        return schema.Properties.Any(child => CanFocus(child.Value, path.Append(child.Key).ToArray()));
    }
    private ConfigurationMountNode? PendingFocusTarget
    {
        get
        {
            if (string.IsNullOrEmpty(Edits.PendingFocusIdentity)) return null;
            ConfigurationMountNode? owner = ConfigurationMountPlan.Descendants([MountNode])
                .FirstOrDefault(node => node.Identity == Edits.PendingFocusIdentity);
            return owner is null ? null : ConfigurationMountPlan.Descendants([owner]).FirstOrDefault(node =>
                Form.IsEditorVisible(node.Location) && Form.GetFieldValidation(node.Location).CanEdit &&
                Form.GetEditorSchema(node.Location)?.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)) ?? owner;
        }
    }
    private IReadOnlyList<string> PendingFocusPath => PendingFocusTarget is { } target
        ? LiteralPath ? target.Location.Segments : new[] { Path[0] }.Concat(target.Location.Segments.Skip(1)).ToArray()
        : [];

    private Task HandleInputKeyDownAsync(KeyboardEventArgs args) =>
        !args.CtrlKey && !args.MetaKey && !args.AltKey && args.Key is "/" or "?"
            ? Task.CompletedTask
            : (OnWorkspaceKeyDown?.Invoke(args) ?? Task.CompletedTask);

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || Edits.Retired) return;
        Edits.Retire();
    }
}
