namespace Configurator.Desktop.ViewModels.Fields;

using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Configurator.Core.Definitions;
using Configurator.Desktop.Resources;
using Configurator.Desktop.Services;
using Configurator.Presentation;

/// <summary>
/// Projects native binding and focus state. The factory coordinates refresh; the form owns all answers and drafts.
/// </summary>
public abstract class FieldViewModel : ObservableObject, IDisposable
{
    private readonly bool _declaresProtectedChain;
    private readonly bool _requiresMasking;
    private string _text = string.Empty;
    private bool _provided;
    private bool _hasError;
    private bool _isVisible = true;
    private bool _isRequired;
    private bool _suppressRequiredPill;
    private bool _editing;
    private int _focusRequestVersion;
    private int _supplyFocusRequestVersion;
    private long _focusInputRevision = -1;
    private string? _focusIdentity;
    private bool _wasEdited;
    private bool _feedbackRequested;
    private DefinitionFormModel? _form;
    private DefinitionFieldInput? _input;
    private FieldViewModel? _root;
    private DefinitionEditorPresentation? _presentation;
    private readonly string _name;
    private string _id;
    private string? _dynamicItemTitle;
    private string _wireKeyStatus = string.Empty;

    protected FieldViewModel(DefinitionNode schema, string name, bool required,
        FieldViewModel? parent, bool listItem, bool inheritedMasking = false)
    {
        Schema = schema;
        _name = name;
        _id = name;
        Parent = parent;
        IsListItem = listItem;
        _declaresProtectedChain = inheritedMasking || parent?._declaresProtectedChain == true ||
            DefinitionSensitivityPolicy.SensitivityOf(schema) != FieldSensitivity.Public;
        _requiresMasking = _declaresProtectedChain || HasNonPublicSchema(schema);
        _isRequired = required;
        ClearCommand = new RelayCommand(Clear, () => !IsDisposed && CanClear);
        BlurCommand = new RelayCommand(() =>
        {
            if (IsDisposed || (!_wasEdited && !HasConditionalDisclosure())) return;
            _feedbackRequested = true;
            Form.MarkFieldTouched(FullPath());
            OnPropertyChanged(nameof(ShowError));
        });
        SupplyCommand = new RelayCommand(Supply, () => !IsDisposed && CanEdit && IsContainer);
        ApplySuggestionCommand = new RelayCommand(ApplySuggestion, () => !IsDisposed && HasSuggestion);
        ResetCommand = new RelayCommand(() => { if (!IsDisposed) { Form.ResetValue(FullPath()); RequestFocus(); } }, () => !IsDisposed && Validation?.CanReset == true);
        SetNullCommand = new RelayCommand(() => { if (!IsDisposed) { Form.SetNull(FullPath()); RequestFocus(); } }, () => !IsDisposed && CanSetNull);
        RemoveCommand = new RelayCommand(() =>
        {
            if (Parent is ListFieldViewModel list) list.RemoveItemCommand.Execute(this);
            else if (Parent is MapFieldViewModel map) map.RemoveEntryCommand.Execute(this);
        }, () => !IsDisposed && (Parent is ListFieldViewModel list && list.RemoveItemCommand.CanExecute(this) ||
            Parent is MapFieldViewModel map && map.RemoveEntryCommand.CanExecute(this)));
        CopyWireKeyCommand = new AsyncRelayCommand(CopyWireKeyAsync, () => !IsDisposed && HasCopyableWireToken);
    }

    protected DefinitionNode Schema { get; }
    protected FieldViewModel? Parent { get; }
    public bool IsListItem { get; }
    /// <summary>Opaque automation identity for this retained editor, independent of private paths and answers.</summary>
    public string AutomationId { get; } = "field-" + Guid.NewGuid().ToString("N");
    protected bool IsDisposed { get; private set; }
    protected bool IsProvided => _provided;
    protected FieldViewModel Root => _root ?? this;
    protected DefinitionFormModel Form => Root._form!;
    public DesktopStrings Strings => new(Root._form?.Locale);
    internal ISecretClipboardService? Clipboard { get; set; }
    internal ISecretGeneratorDialogService? SecretGeneratorDialog { get; set; }
    protected ISecretClipboardService? SecretClipboard => Root.Clipboard;
    protected ISecretGeneratorDialogService? SecretGeneratorDialogService => Root.SecretGeneratorDialog;
    internal virtual IEnumerable<FieldViewModel> Descendants => [];
    internal string EditorIdentity { get; set; } = string.Empty;
    internal DefinitionPath EditorPath => FullPath();
    internal FieldViewModel RootEditor => Root;
    internal event Action<FieldViewModel>? FocusRequested;
    internal Action<DefinitionPath>? SuggestionReviewRequested { get; set; }
    internal bool IsFocusRequestCurrent => !IsDisposed && Root._form is { } form &&
        form.InputRevision == _focusInputRevision && form.GetEditorIdentity(FullPath()) == _focusIdentity;
    public string Id => _id;
    public string Title
    {
        get
        {
            if (Parent is RootFieldViewModel) return Parent.Title;
            if (Parent is MapFieldViewModel map && !map.Schema.Properties.ContainsKey(Id))
            {
                string key = string.IsNullOrWhiteSpace(_name) || _name.Any(char.IsControl) ? JsonSerializer.Serialize(_name) : _name;
                return key.Length <= 256 ? key : key[..256];
            }
            if (IsListItem && !string.IsNullOrWhiteSpace(_dynamicItemTitle)) return _dynamicItemTitle;
            if (IsListItem && ReadMetadata("title").Length == 0) return Strings.Format("ItemTitle", Parent!.Title);
            if (_presentation?.Title is { Length: > 0 } localized) return localized;
            if (Parent is null && _input is not null) return _input.Definition.Title;
            if (ReadMetadata("title") is { Length: > 0 } title) return title;
            if (IsListItem) return Strings.Format("ItemTitle", Parent!.Title);
            string inferred = string.IsNullOrWhiteSpace(_name) ? Strings["Setting"] : _name;
            if (inferred.Any(char.IsControl)) inferred = JsonSerializer.Serialize(inferred);
            return inferred.Length <= 256 ? inferred : inferred[..256];
        }
    }
    internal void SetItemDisplayTitle(string? title)
    {
        string? normalized = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        if (string.Equals(a: _dynamicItemTitle, b: normalized, StringComparison.Ordinal)) return;
        _dynamicItemTitle = normalized;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Name));
    }
    public string Name => Title;
    public string ClearLabel => Strings.ClearLabel;
    public string ClearName => Strings.ClearName(Title);
    public string ClearHelp => Strings.ClearHelp;
    public string SupplyLabel => Strings.SupplyLabel;
    public string SupplyName => Strings.SupplyName(Title);
    public string SupplyHelp => Strings.SupplyHelp;
    public bool IsContainer => Schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence;
    public string SuggestionLabel => Strings.SuggestionLabel;
    public string SuggestionName => Strings.SuggestionName(Title);
    public string ResetLabel => Strings.ResetLabel;
    public string ResetName => Strings.ResetName(Title);
    public string ResetHelp => Strings.ResetHelp;
    public string NullLabel => Strings.NullLabel;
    public string NullName => Strings.NullName(Title);
    private DefinitionFieldValidation? Validation => Root._form?.GetFieldValidation(FullPath());
    public bool CanClear => IsListItem && Schema.Type == DefinitionNodeType.Text
        ? CanEdit : Validation?.CanOmit == true;
    public bool CanReset => Validation?.CanReset == true;
    public bool CanEdit => Validation?.CanEdit == true;
    public bool CanSetNull => Validation?.CanSetNull == true;
    public bool CanRemove => !IsDisposed && (Parent is ListFieldViewModel list && list.RemoveItemCommand.CanExecute(this) ||
        Parent is MapFieldViewModel map && map.RemoveEntryCommand.CanExecute(this));
    public bool HasFieldActions => CanClear || HasSuggestion || CanReset || CanSetNull || CanRemove;
    public string RemoveLabel => Parent is MapFieldViewModel ? Strings["RemoveEntry"] : Strings["RemoveItem"];
    public string RemoveName => Parent is MapFieldViewModel
        ? $"{Strings["RemoveEntry"].Replace(oldValue: "_", newValue: "", StringComparison.Ordinal)}: {Title}"
        : RemoveItemName;
    public string RemoveItemName => Strings.Format("RemoveItemName", Parent?.Title ?? Title);
    public string Help => _presentation?.Description ?? ReadMetadata("description");
    public string Instructions => _presentation?.Instructions ?? string.Empty;
    public string Units => _presentation?.Units ?? string.Empty;
    public string UnitsDisplay => Units.Length > 0 ? Strings.UnitsText(Units) : string.Empty;
    public string PlaceholderText => _presentation?.Placeholder ?? string.Empty;
    public string IfOmittedDisplay => _presentation?.IfOmittedDisplay ?? string.Empty;
    public bool IsDeprecated => _presentation?.IsDeprecated == true;
    public string DeprecationGuidance => _presentation?.DeprecationGuidance ?? string.Empty;
    public string DeprecationDisplay => DeprecationGuidance.Length > 0
        ? Strings.DeprecatedText(DeprecationGuidance)
        : IsDeprecated ? Strings["DeprecatedBadge"] : string.Empty;
    public bool HasDeprecationBanner => IsDeprecated || DeprecationGuidance.Length > 0;
    public bool IsController => _presentation?.IsController == true;
    public string ControllerImpactSummary => _presentation?.ControllerImpactSummary ?? string.Empty;
    public IReadOnlyList<string> ControllerDependents => !IsDisposed && IsController
        ? Form.GetDeclaredControllerDependents(EditorPath).Select(path => path.ToPointer()).ToArray()
        : [];
    public string WireToken => IsPublic && !RequiresMasking ? (_presentation?.WireToken ?? string.Empty) : string.Empty;
    public bool HasCopyableWireToken => IsPublic && !RequiresMasking &&
        _presentation?.HasCopyableWireToken == true && WireToken.Length > 0;
    public string CopyWireKeyLabel => Strings.CopyWireKeyLabel;
    public string CopyWireKeyName => $"{Strings.CopyWireKeyLabel}: {Title}";
    public string WireKeyStatus => _wireKeyStatus;
    public IAsyncRelayCommand CopyWireKeyCommand { get; }
    protected DefinitionEditorPresentation? Presentation => _presentation;
    public string HelpText
    {
        get
        {
            if (_presentation is not { } display) return Help is { Length: > 0 } help ? help : Title;
            string text = string.Join(Environment.NewLine, new[] { Help, display.Instructions, display.Units }
                .Concat(display.Choices.Select(choice => choice.Explanation))
                .Concat(display.Links.Select(link => link.Title + ": " + link.Url.OriginalString)).Where(item => !string.IsNullOrWhiteSpace(item)));
            return text.Length > 0 ? text : Title;
        }
    }
    public string Format => ReadMetadata("format");
    public string ConstraintsSummary => string.Join(" | ", Validation?.Bounds
        .Where(bound => Schema.Secret is null ||
            bound.Kind is not (DefinitionFieldBoundKind.MinLength or DefinitionFieldBoundKind.MaxLength))
        .Select(bound => PresentationStrings.Format(key: "Field" + bound.Kind, locale: Form.Locale, bound.Value)) ?? []);
    public bool RequiresMasking => Validation?.RequiresMasking ?? _requiresMasking;
    public virtual char PasswordChar => RequiresMasking ? '●' : '\0';
    public bool IsPublic => !RequiresMasking;
    public bool HasProtectedDescendants => Validation?.HasProtectedDescendants ?? RequiresMasking;
    public bool HasSuggestion => Validation?.CanApplySuggestion == true;
    public bool HasError
    {
        get => _hasError;
        private set
        {
            if (SetProperty(ref _hasError, value))
            {
                OnPropertyChanged(nameof(ShowError));
                OnPropertyChanged(nameof(IsModifiedStripe));
                OnPropertyChanged(nameof(IsRequiredStripe));
            }
        }
    }
    public bool ShowError => HasError && _feedbackRequested;
    public bool ShowRequiredPill => IsRequired && !_suppressRequiredPill;
    public bool IsModifiedStripe => !ShowError && _provided;
    public bool IsRequiredStripe => !ShowError && !IsModifiedStripe && IsRequired;
    public string CompactMetadataLine => string.Join(" · ", new[]
    {
        UnitsDisplay,
        Format,
        ConstraintsSummary,
        IfOmittedDisplay,
        RequiresMasking ? Strings["ProtectedInput"] : string.Empty
    }.Where(part => !string.IsNullOrWhiteSpace(part)));

    internal void SetUniformRequiredSection(bool suppress)
    {
        if (_suppressRequiredPill == suppress) return;
        _suppressRequiredPill = suppress;
        OnPropertyChanged(nameof(ShowRequiredPill));
    }
    public bool IsVisible { get => _isVisible; private set => SetProperty(ref _isVisible, value); }
    public bool IsRequired { get => _isRequired; private set => SetProperty(ref _isRequired, value); }
    public virtual string ErrorText => Validation is { Reasons.Count: > 0 } facts
        ? PresentationStrings.FieldCorrection(facts, Form.Locale)
        : Strings[HasError ? "InvalidValue" : IsRequired ? "Required" : "Optional"];
    public string RelationshipErrors => RelationshipFeedback(DefinitionDiagnosticSeverity.Error);
    public string RelationshipWarnings => RelationshipFeedback(DefinitionDiagnosticSeverity.Warning);

    private string RelationshipFeedback(DefinitionDiagnosticSeverity severity) =>
        string.Join(Environment.NewLine, (Validation?.Constraints ?? [])
            .Where(notice => notice.Severity == severity).Select(notice => notice.Message ?? notice.Title));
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
                _provided = true;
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
        _input = input;
        _id = input.Definition.Id;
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
        _provided = value is not null;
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
        _feedbackRequested = true;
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
    internal void Refresh(FieldState state)
    {
        if (IsDisposed || _input is null) return;
        // A malformed root denies stale collection projection, but its own raw correction text remains available.
        bool valid = _input.TryValue(out JsonElement? value);
        if (!valid) value = null;
        RefreshNode(FullPath(), value, state.IsActive);
        IsRequired = state.IsRequired;
        HasError |= state.IsActive && state.HasError;
        if (!_editing)
        {
            SetProperty(ref _text, newValue: _input.Text, propertyName: nameof(Text));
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
        _presentation = Form.GetEditorPresentation(path);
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
            _provided = true;
            NotifyValue();
        }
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
        HasError |= active && Descendants.Any(child => child.IsVisible && child.HasError);
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(RelationshipErrors));
        OnPropertyChanged(nameof(RelationshipWarnings));
        OnPropertyChanged(nameof(ShowError));
        OnPropertyChanged(nameof(ShowRequiredPill));
        OnPropertyChanged(nameof(IsModifiedStripe));
        OnPropertyChanged(nameof(IsRequiredStripe));
        OnPropertyChanged(nameof(CompactMetadataLine));
        OnPropertyChanged(nameof(Strings));
        OnPropertyChanged(nameof(ConstraintsSummary));
        OnPropertyChanged(nameof(ClearLabel));
        OnPropertyChanged(nameof(ClearHelp));
        OnPropertyChanged(nameof(SupplyLabel));
        OnPropertyChanged(nameof(SupplyHelp));
        OnPropertyChanged(nameof(SuggestionLabel));
        OnPropertyChanged(nameof(ResetLabel));
        OnPropertyChanged(nameof(ResetHelp));
        OnPropertyChanged(nameof(NullLabel));
        OnPropertyChanged(nameof(RequiresMasking));
        OnPropertyChanged(nameof(PasswordChar));
        OnPropertyChanged(nameof(IsPublic));
        OnPropertyChanged(nameof(HasProtectedDescendants));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Help));
        OnPropertyChanged(nameof(Instructions));
        OnPropertyChanged(nameof(Units));
        OnPropertyChanged(nameof(UnitsDisplay));
        OnPropertyChanged(nameof(PlaceholderText));
        OnPropertyChanged(nameof(IfOmittedDisplay));
        OnPropertyChanged(nameof(IsDeprecated));
        OnPropertyChanged(nameof(DeprecationGuidance));
        OnPropertyChanged(nameof(DeprecationDisplay));
        OnPropertyChanged(nameof(HasDeprecationBanner));
        OnPropertyChanged(nameof(IsController));
        OnPropertyChanged(nameof(ControllerImpactSummary));
        OnPropertyChanged(nameof(ControllerDependents));
        OnPropertyChanged(nameof(WireToken));
        OnPropertyChanged(nameof(HasCopyableWireToken));
        OnPropertyChanged(nameof(CopyWireKeyLabel));
        OnPropertyChanged(nameof(CopyWireKeyName));
        OnPropertyChanged(nameof(HelpText));
        CopyWireKeyCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ClearName));
        OnPropertyChanged(nameof(SupplyName));
        OnPropertyChanged(nameof(SuggestionName));
        OnPropertyChanged(nameof(ResetName));
        OnPropertyChanged(nameof(NullName));
        OnPropertyChanged(nameof(RemoveLabel));
        OnPropertyChanged(nameof(RemoveName));
        OnPropertyChanged(nameof(RemoveItemName));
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
        OnRefreshed();
    }

    protected virtual void OnRefreshed() { }

    protected DefinitionPath FullPath() => Parent is RootFieldViewModel
        ? DefinitionPath.FromSegments([])
        : Parent is null
            ? DefinitionPath.FromSegments(_input is null ? [] : [_input.Definition.Name])
            : DefinitionPath.FromSegments([.. Parent.FullPath().Segments, Parent is ListFieldViewModel list
                ? list.Items.IndexOf(this).ToString(CultureInfo.InvariantCulture) : Id]);

    private void Clear()
    {
        if (IsDisposed || !CanClear) return;
        if (IsListItem && Schema.Type == DefinitionNodeType.Text)
            Form.EditValue(FullPath(), "");
        else Form.SetValue(FullPath(), null);
        RequestFocus();
    }
    private void ApplySuggestion()
    {
        if (IsDisposed || !HasSuggestion) return;
        if (Schema.PresentationMetadata.SuggestedSource is not null)
            Root.SuggestionReviewRequested?.Invoke(FullPath());
        else
        {
            Form.ApplySuggestion(FullPath());
            RequestFocus();
        }
    }
    private void Supply()
    {
        if (IsDisposed || !CanEdit) return;
        bool supplied = Schema.Type == DefinitionNodeType.Mapping ? Form.SupplyObject(FullPath()) : Form.SupplyList(FullPath());
        if (supplied) RequestFocus();
    }
    private async Task CopyWireKeyAsync()
    {
        if (IsDisposed || !HasCopyableWireToken || SecretClipboard is not { } clipboard) return;
        bool copied = await clipboard.CopyAsync(WireToken);
        if (IsDisposed) return;
        _wireKeyStatus = copied ? Strings.Read("WireKeyCopiedStatus") : string.Empty;
        OnPropertyChanged(nameof(WireKeyStatus));
    }

    private string ReadMetadata(string name) => Schema.Keywords.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
    private static bool HasNonPublicSchema(DefinitionNode schema) =>
        DefinitionSensitivityPolicy.SensitivityOf(schema) != FieldSensitivity.Public ||
        schema.Properties.Values.Any(HasNonPublicSchema) ||
        schema.Items is { } item && HasNonPublicSchema(item) ||
        schema.AdditionalProperties is { } additional && HasNonPublicSchema(additional) ||
        schema.Variants.Any(HasNonPublicSchema);
    internal static string Display(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    public virtual void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        foreach (var child in Descendants) child.Dispose();
        _form = null;
        _input = null;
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
