namespace Configurator.Desktop.ViewModels.Fields;

using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Configurator.Core.Definitions;
using Configurator.Desktop.Resources;
using Configurator.Presentation;

/// <summary>Projects localized labels, disclosure policy and validation feedback for each editor.</summary>
internal abstract class FieldMetadataViewModel : ObservableObject
{
    private readonly bool _declaresProtectedChain;
    private readonly bool _requiresMasking;
    private bool _hasError;
    private bool _isVisible = true;
    private bool _isRequired;
    private bool _suppressRequiredPill;
    private readonly string _name;
    private string? _dynamicItemTitle;

    protected FieldMetadataViewModel(FieldProjection projection)
    {
        Schema = projection.Schema;
        _name = projection.Name;
        Id = projection.Name;
        Parent = projection.Parent;
        IsListItem = projection.IsListItem;
        _declaresProtectedChain = projection.EnclosingSensitivity != FieldSensitivity.Public ||
            Parent?._declaresProtectedChain == true || DefinitionSensitivityPolicy.SensitivityOf(Schema) != FieldSensitivity.Public;
        _requiresMasking = _declaresProtectedChain || HasNonPublicSchema(Schema);
        _isRequired = projection.IsRequired;
    }

    protected abstract DefinitionFormModel? AttachedForm { get; }
    internal DefinitionFormModel Form => AttachedForm!;
    protected DefinitionFieldInput? Input { get; set; }
    protected DefinitionEditorPresentation? Presentation { get; set; }
    internal bool IsDisposed { get; private protected set; }
    protected bool FeedbackRequested { get; set; }
    protected bool IsProvided { get; set; }
    protected abstract DefinitionPath FullPath();
    public string Id { get; protected set; }
    public string AutomationId { get; } = "field-" + Guid.NewGuid().ToString("N");
    internal string EditorIdentity { get; set; } = string.Empty;
    public DesktopStrings Strings => new(AttachedForm?.Locale);
    internal DefinitionNode Schema { get; }
    internal FieldViewModel? Parent { get; }
    public bool IsListItem { get; }
    internal DefinitionPath EditorPath => FullPath();
    public string Title
    {
        get
        {
            if (Parent is RootFieldViewModel) return Parent.Title;
            if (Parent is MapFieldViewModel map && !map.Schema.Properties.ContainsKey(Id))
            {
                return BoundedTitle(_name);
            }
            if (IsListItem && !string.IsNullOrWhiteSpace(_dynamicItemTitle)) return _dynamicItemTitle;
            if (IsListItem && ReadMetadata("title").Length == 0) return Strings.Format("ItemTitle", Parent!.Title);
            return ResolveTitle();
        }
    }

    private string ResolveTitle()
    {
        if (Presentation?.Title is { Length: > 0 } localized) return localized;
        if (Parent is null && Input is not null) return Input.Definition.Title;
        if (ReadMetadata("title") is { Length: > 0 } title) return title;
        if (IsListItem) return Strings.Format("ItemTitle", Parent!.Title);
        return BoundedTitle(string.IsNullOrWhiteSpace(_name) ? Strings["Setting"] : _name);
    }

    private static string BoundedTitle(string name)
    {
        string key = string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) ? JsonSerializer.Serialize(name) : name;
        return key.Length <= 256 ? key : key[..256];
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
    private DefinitionFieldValidation? Validation => AttachedForm?.GetFieldValidation(FullPath());
    public bool CanClear => IsListItem && Schema.Type == DefinitionNodeType.Text
        ? CanEdit : Validation?.CanOmit == true;
    public bool CanReset => Validation?.CanReset == true;
    public bool CanEdit => Validation?.CanEdit == true;
    public bool CanSetNull => Validation?.CanSetNull == true;
    public string RemoveLabel => Parent is MapFieldViewModel ? Strings["RemoveEntry"] : Strings["RemoveItem"];
    public string RemoveName => Parent is MapFieldViewModel
        ? $"{Strings["RemoveEntry"].Replace(oldValue: "_", newValue: "", StringComparison.Ordinal)}: {Title}"
        : RemoveItemName;
    public string RemoveItemName => Strings.Format("RemoveItemName", Parent?.Title ?? Title);
    public string Help => Presentation?.Description ?? ReadMetadata("description");
    public string Instructions => Presentation?.Instructions ?? string.Empty;
    public string Units => Presentation?.Units ?? string.Empty;
    public string UnitsDisplay => Units.Length > 0 ? Strings.UnitsText(Units) : string.Empty;
    public string PlaceholderText => Presentation?.Placeholder ?? string.Empty;
    public string IfOmittedDisplay => Presentation?.IfOmittedDisplay ?? string.Empty;
    public bool IsDeprecated => Presentation?.IsDeprecated == true;
    public string DeprecationGuidance => Presentation?.DeprecationGuidance ?? string.Empty;
    public string DeprecationDisplay => DeprecationGuidance.Length > 0
        ? Strings.DeprecatedText(DeprecationGuidance)
        : IsDeprecated ? Strings["DeprecatedBadge"] : string.Empty;
    public bool HasDeprecationBanner => IsDeprecated || DeprecationGuidance.Length > 0;
    public bool IsController => Presentation?.IsController == true;
    public string ControllerImpactSummary => Presentation?.ControllerImpactSummary ?? string.Empty;
    public IReadOnlyList<string> ControllerDependents => !IsDisposed && IsController
        ? Form.GetDeclaredControllerDependents(EditorPath).Select(path => path.ToPointer()).ToArray()
        : [];
    public string WireToken => IsPublic && !RequiresMasking ? (Presentation?.WireToken ?? string.Empty) : string.Empty;
    public bool HasCopyableWireToken => IsPublic && !RequiresMasking &&
        Presentation?.HasCopyableWireToken == true && WireToken.Length > 0;
    public string CopyWireKeyLabel => Strings.CopyWireKeyLabel;
    public string CopyWireKeyName => $"{Strings.CopyWireKeyLabel}: {Title}";
    public string HelpText
    {
        get
        {
            if (Presentation is not { } display) return Help is { Length: > 0 } help ? help : Title;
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
        protected set
        {
            if (SetProperty(ref _hasError, value))
            {
                OnPropertyChanged(nameof(ShowError));
                OnPropertyChanged(nameof(IsModifiedStripe));
                OnPropertyChanged(nameof(IsRequiredStripe));
            }
        }
    }
    public bool ShowError => HasError && FeedbackRequested;
    public bool ShowRequiredPill => IsRequired && !_suppressRequiredPill;
    public bool IsModifiedStripe => !ShowError && IsProvided;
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
    public bool IsVisible { get => _isVisible; protected set => SetProperty(ref _isVisible, value); }
    public bool IsRequired { get => _isRequired; protected set => SetProperty(ref _isRequired, value); }
    public virtual string ErrorText => Validation is { Reasons.Count: > 0 } facts
        ? PresentationStrings.FieldCorrection(facts, Form.Locale)
        : Strings[HasError ? "InvalidValue" : IsRequired ? "Required" : "Optional"];
    public string RelationshipErrors => RelationshipFeedback(DefinitionDiagnosticSeverity.Error);
    public string RelationshipWarnings => RelationshipFeedback(DefinitionDiagnosticSeverity.Warning);

    private string RelationshipFeedback(DefinitionDiagnosticSeverity severity) =>
        string.Join(Environment.NewLine, (Validation?.Constraints ?? [])
            .Where(notice => notice.Severity == severity).Select(notice => notice.Message ?? notice.Title));

    protected void NotifyMetadata()
    {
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
    }

    private string ReadMetadata(string name) => Schema.Keywords.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
    private static bool HasNonPublicSchema(DefinitionNode schema) =>
        DefinitionSensitivityPolicy.SensitivityOf(schema) != FieldSensitivity.Public ||
        schema.Properties.Values.Any(HasNonPublicSchema) ||
        schema.Items is { } item && HasNonPublicSchema(item) ||
        schema.AdditionalProperties is { } additional && HasNonPublicSchema(additional) ||
        schema.Variants.Any(HasNonPublicSchema);

    protected void NotifyActionLabels()
    {
        OnPropertyChanged(nameof(ClearName));
        OnPropertyChanged(nameof(SupplyName));
        OnPropertyChanged(nameof(SuggestionName));
        OnPropertyChanged(nameof(ResetName));
        OnPropertyChanged(nameof(NullName));
        OnPropertyChanged(nameof(RemoveLabel));
        OnPropertyChanged(nameof(RemoveName));
        OnPropertyChanged(nameof(RemoveItemName));
    }
}
