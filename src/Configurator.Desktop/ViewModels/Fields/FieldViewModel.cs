namespace Configurator.Desktop.ViewModels.Fields;

using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Presentation;

/// <summary>
/// Projects native binding and focus state. The factory coordinates refresh; the form owns all answers and drafts.
/// </summary>
internal abstract class FieldViewModel : FieldMetadataViewModel, IDisposable
{
    private string _text = string.Empty;
    private bool _editing;
    private int _focusRequestVersion;
    private int _supplyFocusRequestVersion;
    private long _focusInputRevision = -1;
    private string? _focusIdentity;
    private bool _wasEdited;
    private DefinitionFormModel? _form;
    private FieldViewModel? _root;
    private string _wireKeyStatus = string.Empty;

    protected FieldViewModel(FieldProjection projection) : base(projection)
    {
        var actions = new FieldActions(this);
        ClearCommand = new RelayCommand(actions.Clear, () => !IsDisposed && CanClear);
        BlurCommand = new RelayCommand(Blur);
        SupplyCommand = new RelayCommand(actions.Supply, () => !IsDisposed && CanEdit && IsContainer);
        ApplySuggestionCommand = new RelayCommand(actions.ApplySuggestion, () => !IsDisposed && HasSuggestion);
        ResetCommand = new RelayCommand(actions.Reset, () => !IsDisposed && CanReset);
        SetNullCommand = new RelayCommand(actions.SetNull, () => !IsDisposed && CanSetNull);
        RemoveCommand = new RelayCommand(actions.Remove, () => CanRemove);
        CopyWireKeyCommand = new AsyncRelayCommand(CopyWireKeyAsync, () => !IsDisposed && HasCopyableWireToken);
    }

    private void Blur()
    {
        if (IsDisposed || (!_wasEdited && !HasConditionalDisclosure())) return;
        FeedbackRequested = true;
        Form.MarkFieldTouched(FullPath());
        OnPropertyChanged(nameof(ShowError));
    }

    protected override DefinitionFormModel? AttachedForm => Root._form;
    protected FieldViewModel Root => _root ?? this;
    internal ISecretClipboardService? Clipboard { get; set; }
    internal ISecretGeneratorDialogService? SecretGeneratorDialog { get; set; }
    protected ISecretClipboardService? SecretClipboard => Root.Clipboard;
    protected ISecretGeneratorDialogService? SecretGeneratorDialogService => Root.SecretGeneratorDialog;
    internal virtual IEnumerable<FieldViewModel> Descendants => [];
    internal FieldViewModel RootEditor => Root;
    internal event Action<FieldViewModel>? FocusRequested;
    internal Action<DefinitionPath>? SuggestionReviewRequested { get; set; }
    internal bool IsFocusRequestCurrent => !IsDisposed && Root._form is { } form &&
        form.InputRevision == _focusInputRevision && form.GetEditorIdentity(FullPath()) == _focusIdentity;
    public bool CanRemove => !IsDisposed && (Parent is ListFieldViewModel list && list.RemoveItemCommand.CanExecute(this) ||
        Parent is MapFieldViewModel map && map.RemoveEntryCommand.CanExecute(this));
    public bool HasFieldActions => CanClear || HasSuggestion || CanReset || CanSetNull || CanRemove;
    public string WireKeyStatus => _wireKeyStatus;
    public IAsyncRelayCommand CopyWireKeyCommand { get; }
    public int FocusRequestVersion => _focusRequestVersion;
    public int SupplyFocusRequestVersion => _supplyFocusRequestVersion;
    public IRelayCommand ClearCommand { get; }
    public IRelayCommand SupplyCommand { get; }
    public IRelayCommand ApplySuggestionCommand { get; }
    public IRelayCommand ResetCommand { get; }
    public IRelayCommand SetNullCommand { get; }
    public IRelayCommand RemoveCommand { get; }
    public IRelayCommand BlurCommand { get; }

    /// <summary>Native draft text; every deliberate edit goes to the shared literal path.</summary>
    public string Text
    {
        get => _text;
        set
        {
            value ??= string.Empty;
            if (IsDisposed || _editing || Root._form is null || !CanEdit) return;
            if (value != _text) MarkEdited();
            _editing = true;
            try
            {
                SetProperty(ref _text, value);
                IsProvided = true;
                NotifyValue();
                Form.EditValue(FullPath(), value);
            }
            finally { _editing = false; }
        }
    }

    internal void Attach(DefinitionFormModel form, DefinitionFieldInput input)
    {
        _root = this;
        _form = form;
        Input = input;
        Id = input.Definition.Id.ToString();
        AdoptRoot(this);
    }

    internal void AttachRoot(DefinitionFormModel form)
    {
        _root = this;
        _form = form;
        AdoptRoot(this);
    }

    internal void AdoptRoot(FieldViewModel root)
    {
        _root = root;
        foreach (var child in Descendants) child.AdoptRoot(root);
    }

    internal virtual void Load(JsonElement? value)
    {
        if (_editing) return;
        IsProvided = value is not null;
        SetProperty(ref _text, newValue: value is { } supplied ? Display(supplied) : string.Empty, propertyName: nameof(Text));
        NotifyValue();
    }

    protected virtual void NotifyValue() { }
    internal void MarkEdited() => _wasEdited = true;
    private bool HasConditionalDisclosure() =>
        Schema.Keywords.TryGetProperty("x-configurator", out JsonElement settings)
        && (settings.TryGetProperty("applicableWhen", out _) || settings.TryGetProperty("requiredWhen", out _));
    internal void RequestValidationFeedback()
    {
        if (IsDisposed) return;
        FeedbackRequested = true;
        OnPropertyChanged(nameof(ShowError));
        foreach (FieldViewModel child in Descendants) child.RequestValidationFeedback();
    }
    /// <summary>Signals the View focus bridge; structured nodes route to the first visible descendant.</summary>
    public virtual void RequestFocus()
    {
        if (IsDisposed) return;
        RevealForFocus();
        if ((Descendants.FirstOrDefault(child => child.IsVisible && child.HasError) ??
            Descendants.FirstOrDefault(child => child.IsVisible)) is { } first)
        {
            first.RequestFocus();
            return;
        }
        if (IsContainer && (this is not ListFieldViewModel list || !list.AddItemCommand.CanExecute(null)))
        {
            CaptureFocusRequest();
            _supplyFocusRequestVersion++;
            OnPropertyChanged(nameof(SupplyFocusRequestVersion));
        }
        else SignalFocus();
    }

    protected void SignalFocus()
    {
        if (IsDisposed) return;
        RevealForFocus();
        CaptureFocusRequest();
        _focusRequestVersion++;
        OnPropertyChanged(nameof(FocusRequestVersion));
    }

    /// <summary>Reveals only the collection ancestors and pages containing this existing editor.</summary>
    internal void RevealForFocus()
    {
        FieldViewModel child = this;
        for (FieldViewModel? parent = Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            if (parent is ListFieldViewModel list) list.RevealChild(child);
            else if (parent is MapFieldViewModel map) map.RevealChild(child);
            else if (parent is ObjectFieldViewModel mapping) mapping.IsExpanded = true;
            else if (parent is VariantFieldViewModel variant) variant.IsExpanded = true;
        }
    }

    private void CaptureFocusRequest()
    {
        _focusInputRevision = Form.InputRevision;
        _focusIdentity = Form.GetEditorIdentity(FullPath());
        Root.FocusRequested?.Invoke(this);
    }

    /// <summary>Projects one settled root and its literal diagnostics without replacing surviving editors.</summary>
    internal void Refresh(DefinitionValidationResult validation)
    {
        if (IsDisposed || Input is null) return;
        FieldState state = validation.FindField(Input.Definition.Id)
            ?? throw new InvalidOperationException("The attached field has no validation state.");
        // A malformed root denies stale collection projection, but its own raw correction text remains available.
        bool valid = Input.TryValue(out JsonElement? value);
        if (!valid) value = null;
        RefreshNode(FullPath(), value, state.IsActive);
        IsRequired = state.IsRequired;
        HasError |= state.IsActive && state.HasError;
        if (!_editing)
        {
            SetProperty(ref _text, newValue: Input.Text, propertyName: nameof(Text));
            NotifyValue();
        }
    }

    internal void RefreshRoot()
    {
        if (IsDisposed) return;
        RefreshNode(DefinitionPath.FromSegments([]),
            JsonSerializer.SerializeToElement(Form.Snapshot().Values), active: true);
    }

    private void RefreshNode(DefinitionPath path, JsonElement? value, bool active)
    {
        Presentation = Form.GetEditorPresentation(path);
        if (Form.GetEditorState(path) is { } nodeState)
        {
            IsRequired = nodeState.IsRequired;
            active = nodeState.IsActive;
        }
        Load(value);
        IsVisible = Form.IsEditorVisible(path);
        HasError = active && (Form.HasInputError(path) || Form.GetFieldValidation(path).Reasons.Count > 0);
        if (!IsContainer && !_editing && Form.ReadDraftText(path) is { } draft)
        {
            SetProperty(ref _text, newValue: draft, propertyName: nameof(Text));
            IsProvided = true;
            NotifyValue();
        }
        RefreshChildren(path, value, active);
        HasError |= active && Descendants.Any(child => child.IsVisible && child.HasError);
        NotifyMetadata();
        NotifyActions();
        OnRefreshed();
    }

    private void RefreshChildren(DefinitionPath path, JsonElement? value, bool active)
    {
        foreach (var child in Descendants)
        {
            int row = this is ListFieldViewModel list ? list.Items.IndexOf(child) : -1;
            DefinitionPath childPath = this is RootFieldViewModel ? path :
                DefinitionPath.FromSegments([.. path.Segments, row >= 0
                    ? row.ToString(CultureInfo.InvariantCulture) : child.Id]);
            JsonElement? childValue = this is RootFieldViewModel ? value :
                value is { ValueKind: JsonValueKind.Object } mapping &&
                mapping.TryGetProperty(child.Id, out var property) ? property
                : value is { ValueKind: JsonValueKind.Array } items && row >= 0 ? items[row] : null;
            child.RefreshNode(childPath, childValue, active);
        }
    }

    private void NotifyActions()
    {
        OnPropertyChanged(nameof(HelpText));
        CopyWireKeyCommand.NotifyCanExecuteChanged();
        NotifyActionLabels();
        OnPropertyChanged(nameof(HasSuggestion));
        OnPropertyChanged(nameof(CanClear));
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(CanSetNull));
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(HasFieldActions));
        OnPropertyChanged(nameof(CanEdit));
        ClearCommand.NotifyCanExecuteChanged();
        SupplyCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
        SetNullCommand.NotifyCanExecuteChanged();
        ApplySuggestionCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }

    protected virtual void OnRefreshed() { }

    protected override DefinitionPath FullPath() => Parent is RootFieldViewModel
        ? DefinitionPath.FromSegments([])
        : Parent is null
            ? DefinitionPath.FromSegments(Input is null ? [] : [Input.Definition.Name])
            : DefinitionPath.FromSegments([.. Parent.FullPath().Segments, Parent is ListFieldViewModel list
                ? list.Items.IndexOf(this).ToString(CultureInfo.InvariantCulture) : Id]);

    private async Task CopyWireKeyAsync()
    {
        if (IsDisposed || !HasCopyableWireToken || SecretClipboard is not { } clipboard) return;
        bool copied = await clipboard.CopyAsync(WireToken).ConfigureAwait(continueOnCapturedContext: true);
        if (IsDisposed) return;
        _wireKeyStatus = copied ? Strings.Read("WireKeyCopiedStatus") : string.Empty;
        OnPropertyChanged(nameof(WireKeyStatus));
    }

    internal static string Display(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    public virtual void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        foreach (var child in Descendants) child.Dispose();
        _form = null;
        Input = null;
        _root = null;
        _text = string.Empty;
        FocusRequested = null;
        SuggestionReviewRequested = null;
        ClearCommand.NotifyCanExecuteChanged();
        SupplyCommand.NotifyCanExecuteChanged();
        ApplySuggestionCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
        SetNullCommand.NotifyCanExecuteChanged();
        CopyWireKeyCommand.NotifyCanExecuteChanged();
        GC.SuppressFinalize(this);
    }
}
