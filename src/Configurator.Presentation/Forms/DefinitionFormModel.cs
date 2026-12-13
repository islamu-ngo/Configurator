namespace Configurator.Presentation;

using System.ComponentModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Configurator.Core.Definitions;
using Configurator.Presentation.Commands;

/// <summary>
/// Keeps field editing independent of a target application and freezes
/// the admitted definition for the lifetime of the form.
/// </summary>
public sealed partial class DefinitionFormModel : ObservableObject, IDisposable
{
    private readonly FormLifetime _lifetime;
    internal DefinitionEditorVisibility Visibility => _lifetime.Rendering.Visibility(_lifetime.Index!);
    internal bool IsRetired => _lifetime.Disposed;

    public DefinitionFormModel(PreparationDefinition definition,
        DefinitionSessionPrivacy sessionPrivacy = DefinitionSessionPrivacy.NativeComplete,
        IReadOnlySet<string>? supportedCapabilities = null,
        DefinitionEditorVisibilityPolicy editorVisibility = DefinitionEditorVisibilityPolicy.Authored)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!Enum.IsDefined(sessionPrivacy)) throw new ArgumentOutOfRangeException(nameof(sessionPrivacy));
        if (!Enum.IsDefined(editorVisibility)) throw new ArgumentOutOfRangeException(nameof(editorVisibility));
        if (supportedCapabilities is not null && definition.RequiredCapabilities.Any(capability => !supportedCapabilities.Contains(capability)))
            throw new ArgumentException(message: "consumer-capability-unsupported", paramName: nameof(supportedCapabilities));
        Definition = definition;
        _lifetime = new(this, sessionPrivacy, editorVisibility);
    }

    internal string ViewIdentity { get; } = Guid.NewGuid().ToString("N");
    public PreparationDefinition Definition { get; }
    public IReadOnlyList<DefinitionFormExperience> Experiences => _lifetime.Display.Experiences;
    public IReadOnlyList<DefinitionFormSection> Sections => _lifetime.Display.Sections;
    public string SelectedExperienceId => _lifetime.View.SelectedExperienceId;
    public DefinitionEditorVisibilityPolicy EditorVisibility => _lifetime.View.EditorVisibility;
    public string Locale => _lifetime.View.Locale;
    public string Direction => _lifetime.Localization.Direction(Locale);
    public bool OptionalEditorsExpanded => _lifetime.View.OptionalEditorsExpanded;
    public FieldDisclosure? DisclosureOverride => _lifetime.View.DisclosureOverride;
    public event EventHandler? ViewChanged;
    private FieldDisclosure EffectiveDisclosure =>
        DisclosureOverride ?? Experiences.Single(item => item.Id == SelectedExperienceId).InitialDisclosure;
    public IReadOnlyList<DefinitionFormSection> DisplaySections => _lifetime.ViewCommands.DisplaySections;
    public IReadOnlyList<DefinitionFormExperience> DisplayExperiences => _lifetime.ViewCommands.DisplayExperiences;
    /// <summary>Changes public display metadata without changing answers or retiring prepared output.</summary>
    public bool SelectLocale(string locale) => _lifetime.ViewCommands.SelectLocale(locale);
    public string? LocalizedText(DefinitionPath location, string? baseText) => _lifetime.ViewCommands.LocalizedText(location, baseText);
    /// <summary>Selects optional detail independently of the authored experience without editing answers.</summary>
    public void SetDisclosureOverride(FieldDisclosure? disclosure) => _lifetime.ViewCommands.SetDisclosureOverride(disclosure);
    public bool SelectExperience(string id) => _lifetime.ViewCommands.SelectExperience(id);

    public WorkspacePresentationOptions PresentationOptions { get { lock (_lifetime.Gate) return _lifetime.View.PresentationOptions; } }
    public WorkspaceDensity WorkspaceDensity => PresentationOptions.Density;
    public WorkspaceNamingMode WorkspaceNamingMode => PresentationOptions.NamingMode;
    public ConfigureLayoutMode ConfigureLayoutMode => PresentationOptions.LayoutMode;
    public WorkspaceStage WorkspaceStage => PresentationOptions.Stage;
    public string? CurrentSectionId { get { lock (_lifetime.Gate) return _lifetime.View.CurrentSectionId; } }

    public void SetWorkspaceDensity(WorkspaceDensity density) => _lifetime.ViewCommands.SetWorkspaceDensity(density);
    public void SetWorkspaceNamingMode(WorkspaceNamingMode mode) => _lifetime.ViewCommands.SetWorkspaceNamingMode(mode);
    public void SetWorkspaceStage(WorkspaceStage stage) => _lifetime.ViewCommands.SetWorkspaceStage(stage);
    public void SetConfigureLayoutMode(ConfigureLayoutMode mode, DefinitionEditorVisibilityPolicy? editorVisibility = null) =>
        _lifetime.ViewCommands.SetConfigureLayoutMode(mode, editorVisibility);

    public void SetAllSectionsExpanded(bool expanded) => _lifetime.ViewCommands.SetAllSectionsExpanded(expanded);
    public bool SetSectionExpanded(string sectionId, bool expanded) => _lifetime.ViewCommands.SetSectionExpanded(sectionId, expanded);
    public bool RecordSectionOpened(string sectionId, bool acknowledgeNewlyRelevant = false) =>
        _lifetime.ViewCommands.RecordSectionOpened(sectionId, acknowledgeNewlyRelevant);
    public bool SetSectionReviewed(string sectionId, bool reviewed = true) => _lifetime.ViewCommands.SetSectionReviewed(sectionId, reviewed);
    public bool SetGroupExpanded(string sectionId, string groupId, bool expanded) =>
        _lifetime.ViewCommands.SetGroupExpanded(sectionId: sectionId, groupId: groupId, expanded);
    internal bool? TryGetSectionExpansion(string sectionId) =>
        _lifetime.View.SectionExpansion.TryGetValue(sectionId, out bool expanded) ? expanded : null;
    internal bool? TryGetGroupExpansion(string sectionId, string groupId) =>
        _lifetime.View.GroupExpansion.TryGetValue((sectionId, groupId), out bool expanded) ? expanded : null;

    internal DefinitionFormFacts Facts => _lifetime.Facts ??= new DefinitionFormFacts(this, _lifetime.Index!,
        DefinitionValidator.Validate(Definition, Snapshot()));
    internal IReadOnlyList<DefinitionFormSection> OrderedSections => _lifetime.Display.OrderedSections(_lifetime.Index!, _lifetime.View);
    internal Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> OrderedEntries =>
        _lifetime.Display.OrderedEntries(Facts, _lifetime.Index!, _lifetime.View);
    internal Lazy<DefinitionDiscoverySnapshot> CurrentDiscovery =>
        _lifetime.Display.Discovery(Facts, _lifetime.Index!, _lifetime.View);
    internal Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> CurrentRelevantEntries =>
        _lifetime.Display.RelevantEntries(Facts, _lifetime.Index!, _lifetime.View);

    public DefinitionDiscoverySelection DiscoverySelection => _lifetime.View.DiscoverySelection;
    public string DiscoveryQuery => DiscoverySelection.Query;
    public void SetDiscovery(string query) => _lifetime.ViewCommands.SetDiscovery(query);
    public void SetDiscoverySelection(DefinitionDiscoverySelection selection) => _lifetime.ViewCommands.SetDiscoverySelection(selection);
    public void ClearDiscoveryFilters() => SetDiscoverySelection(new(DiscoveryQuery));
    public void ClearDiscoveryQuery() => SetDiscovery(string.Empty);
    public void ResetDiscovery() => SetDiscoverySelection(new());

    public long ScalarStampEpoch => _lifetime.Rendering.StampEpoch;
    internal void BumpScalarStampEpoch() => _lifetime.Rendering.AdvanceStamp();
    /// <summary>Render version for scalar inputs in one section.</summary>
    public long GetSectionScalarEpoch(string sectionId) => _lifetime.WorkspaceReview.GetSectionScalarEpoch(sectionId);
    /// <summary>Render version for a single root field.</summary>
    public long GetRootScalarEpoch(string fieldId) => _lifetime.WorkspaceReview.GetRootScalarEpoch(fieldId);
    /// <summary>Returns a value-free render stamp for a single field slice so sibling fields can skip unchanged UI updates.</summary>
    public DefinitionScalarFieldStamp GetScalarFieldRenderStamp(IReadOnlyList<string> path, bool inheritedSecret) =>
        _lifetime.EditorQueries.GetScalarFieldRenderStamp(path, inheritedSecret);

    internal bool HasField(DefinitionFieldId fieldId) => _lifetime.Index!.FieldPositions.ContainsKey(fieldId);
    internal DefinitionSection? FindAuthoredSection(string sectionId) =>
        _lifetime.Index!.AuthoredSectionsById.GetValueOrDefault(sectionId);
    public IReadOnlyList<DefinitionFieldInput> Fields => _lifetime.Editing.Fields;
    public long InputRevision => _lifetime.Editing.InputRevision;
    public bool HasAnswerBudgetError => Fields.Any(input => input.HasAnswerBudgetError);
    public bool IsEditorVisible(IReadOnlyList<string> path) => IsEditorVisible(DataPath(path));
    public bool IsEditorVisible(DefinitionPath path) => _lifetime.EditorQueries.IsEditorVisible(path);
    internal bool IsContinuousActivePathVisible(DefinitionPath path, bool sectionExpanded) =>
        _lifetime.EditorQueries.IsContinuousActivePathVisible(path, sectionExpanded);
    internal DefinitionAnswerOrigin RootFieldAnswerOrigin(
        DefinitionFieldId fieldId,
        DefinitionPath literalPath,
        bool inputError,
        DefinitionValidationResult validation) =>
        _lifetime.EditorQueries.RootFieldAnswerOrigin(fieldId, literalPath, inputError, validation);
    /// <summary>Returns the cached root path segment list for a top-level field.</summary>
    public IReadOnlyList<string> GetRootFieldPath(string fieldId) => _lifetime.EditorQueries.GetRootFieldPath(fieldId);
    /// <summary>Returns the declared artifact IDs and binding keys for an editor path.</summary>
    public (IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys) GetEditorBindings(IReadOnlyList<string> path) =>
        _lifetime.EditorQueries.GetEditorBindings(path);

    public bool CanEdit(IReadOnlyList<string> path) => _lifetime.EditorQueries.CanEdit(path);
    public bool CanEdit(DefinitionPath path) => _lifetime.EditorQueries.CanEdit(path);
    // Mutation custody remains independent of the current display affordance.
    internal bool CanMutate(IReadOnlyList<string> path) => _lifetime.EditorQueries.CanMutate(path);
    public DefinitionNode? GetEditorSchema(IReadOnlyList<string> path) => _lifetime.EditorQueries.GetEditorSchema(path);
    public DefinitionNodeState? GetEditorState(IReadOnlyList<string> path) => _lifetime.EditorQueries.GetEditorState(path);
    public string? GetVariantTitle(IReadOnlyList<string> path, int index) => GetVariantTitle(DataPath(path), index);
    public string? GetVariantTitle(DefinitionPath path, int index) => _lifetime.EditorQueries.GetVariantTitle(path, index);
    public DefinitionEditorPresentation? GetEditorPresentation(IReadOnlyList<string> path) =>
        GetEditorPresentation(DataPath(path));
    public DefinitionEditorPresentation? GetEditorPresentation(DefinitionPath path) => _lifetime.EditorQueries.GetEditorPresentation(path);

    private DefinitionEditorMetadata EditorMetadata => new(this, _lifetime.Index!, _lifetime.Editing);
    internal JsonElement? ReadEffectiveValue(IReadOnlyList<string> path, DefinitionValidationResult? validation = null) =>
        _lifetime.EditorQueries.ReadEffectiveValue(path, validation);
    internal DefinitionPath DataPath(IReadOnlyList<string> path) => _lifetime.EditorQueries.DataPath(path);
    internal bool TryMetadata(IReadOnlyList<string> path, out JsonElement metadata, out bool inheritedSecret) =>
        _lifetime.EditorQueries.TryMetadata(path, out metadata, out inheritedSecret);
    internal bool TryMetadataNode(IReadOnlyList<string> path, out DefinitionFormIndex.Node node,
        out bool inheritedSecret, DefinitionValidationResult? validation = null) =>
        _lifetime.EditorQueries.TryMetadataNode(path, out node, out inheritedSecret, validation);
    /// <summary>
    /// Also reports whether the configuration, an ancestor or a selected branch above the resolved node declares a
    /// non-public sensitivity. The node's own declaration and descendants are read from the node itself.
    /// </summary>
    internal bool TryMetadataNode(IReadOnlyList<string> path, out DefinitionFormIndex.Node node,
        out bool inheritedSecret, out bool inheritedProtected, DefinitionValidationResult? validation = null) =>
        _lifetime.EditorQueries.TryMetadataNode(path, out node, out inheritedSecret, out inheritedProtected, validation);

    /// <summary>Returns the owned root editor and its immutable admitted schema by literal field identity.</summary>
    public (DefinitionFieldInput Input, DefinitionNode Schema) GetFieldEditor(string fieldId) => _lifetime.EditorQueries.GetFieldEditor(fieldId);
    /// <summary>
    /// Returns admitted list-item metadata without serializing row answers.
    /// Row titles, required state and inherited sensitivity remain the renderer's responsibility.
    /// </summary>
    public DefinitionNode GetListItemMetadata(IReadOnlyList<string> path) => GetListItemMetadata(DataPath(path));
    public DefinitionNode GetListItemMetadata(DefinitionPath path) => _lifetime.EditorQueries.GetListItemMetadata(path);
    public IReadOnlyList<long> GetListRowIdentities(IReadOnlyList<string> path) => GetListRowIdentities(DataPath(path));
    public IReadOnlyList<long> GetListRowIdentities(DefinitionPath path) => _lifetime.EditorQueries.GetListRowIdentities(path);

    /// <summary>Edits only a declared output choice; absent or unrelated entry metadata never overrides initialization.</summary>
    public bool SelectOutput(string value) => _lifetime.FieldChanges.SelectOutput(value);
    public bool SetValue(IReadOnlyList<string> path, JsonElement? value) => _lifetime.FieldChanges.SetValue(path, value);
    /// <summary>Chooses an admitted typed enum member by ordinal, never by its display label.</summary>
    public bool SelectChoice(IReadOnlyList<string> path, int index) => SelectChoice(DataPath(path), index);
    public bool SelectChoice(DefinitionPath path, int index) => _lifetime.FieldChanges.SelectChoice(path, index);
    public bool SetNull(IReadOnlyList<string> path) => SetNull(DataPath(path));
    public bool SetNull(DefinitionPath path) => _lifetime.FieldChanges.SetNull(path);
    /// <summary>Explicitly replaces a branch with its discriminator only; Core resolves declared initialization.</summary>
    public bool SelectVariant(IReadOnlyList<string> path, int index) => _lifetime.FieldChanges.SelectVariant(path, index);
    /// <summary>Adopts a suggestion only through an explicit current-workspace edit.</summary>
    public bool ApplySuggestion(IReadOnlyList<string> path) => ApplySuggestion(DataPath(path));
    public bool ApplySuggestion(DefinitionPath path) => _lifetime.FieldChanges.ApplySuggestion(path);
    /// <summary>Records one deliberate draft edit or omission (null), including rejected or unchanged input, before notifying observers.</summary>
    public bool EditValue(IReadOnlyList<string> path, string? text) => _lifetime.FieldChanges.EditValue(path, text);
    /// <summary>Records interaction with an active editor without changing its answer.</summary>
    public void MarkFieldTouched(DefinitionPath path) => _lifetime.FieldChanges.MarkFieldTouched(path);

    public DefinitionSessionPrivacy SessionPrivacy => _lifetime.Editing.Privacy;
    /// <summary>
    /// Removes every declared non-public value, plus drafts at masked locations, while public siblings remain.
    /// Returns whether one invalidating revision was published, even if nothing protected was supplied.
    /// </summary>
    public bool ClearPrivateState() => _lifetime.AnswerSession.ClearPrivateState();
    /// <summary>Unresolved locations fail closed; a public value is masked when its whole value can hold a protected one.</summary>
    internal bool RequiresMaskingAt(IReadOnlyList<string> path, bool literal) => _lifetime.AnswerSession.RequiresMaskingAt(path, literal);

    public void SetSecretEntryEnabled(bool enabled) => _lifetime.AnswerSession.SetSecretEntryEnabled(enabled);

    public Task<DefinitionImportResult> ImportAsync(string artifactId,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>>> read,
        CancellationToken cancellationToken = default) =>
        _lifetime.AnswerSession.ImportAsync(artifactId, read, cancellationToken);

    public DefinitionFormProjection Projection => _lifetime.WorkspaceReview.Projection;
    public IReadOnlyList<DefinitionDiagnostic> InputDiagnostics => _lifetime.WorkspaceReview.InputDiagnostics;
    public IReadOnlyList<DefinitionFieldInput> VisibleFields => _lifetime.WorkspaceReview.VisibleFields;
    public bool HasInputErrors => _lifetime.WorkspaceReview.HasInputErrors;
    /// <summary>Projects current draft validity for one editor path without exposing draft values.</summary>
    public bool HasInputError(IReadOnlyList<string> path) => _lifetime.WorkspaceReview.HasInputError(path);
    /// <summary>Whether the current editing state differs from the adopted workspace, including inactive drafts.</summary>
    public bool HasWorkspaceChanges => _lifetime.WorkspaceReview.HasWorkspaceChanges;
    internal WorkspaceChangeFacts WorkspaceChanges => _lifetime.WorkspaceReview.WorkspaceChanges;
    public AnswerSnapshot Snapshot() => _lifetime.WorkspaceReview.Snapshot();
    public DefinitionValidationResult Validate() => _lifetime.WorkspaceReview.Validate();
    /// <summary>Reveals inline required corrections without changing answers or readiness.</summary>
    public DefinitionValidationResult CheckConfiguration() => _lifetime.WorkspaceReview.CheckConfiguration();

    public DefinitionDiagnostic? GetNextActionableDiagnostic(string? preferredSectionId = null) =>
        _lifetime.WorkspaceReview.GetNextActionableDiagnostic(preferredSectionId);
    public WorkspaceActionableTarget? ResolveNextActionableTarget(string? preferredSectionId = null) =>
        _lifetime.WorkspaceReview.ResolveNextActionableTarget(preferredSectionId);
    public WorkspaceActionableTarget? ResolveNextErrorTarget(string? preferredSectionId = null) =>
        _lifetime.WorkspaceReview.ResolveNextErrorTarget(preferredSectionId);
    /// <summary>Prioritizes missing required values, falling back to other corrections when none are missing.</summary>
    public WorkspaceActionableTarget? ResolveNextRequiredTarget(string? preferredSectionId = null) =>
        _lifetime.WorkspaceReview.ResolveNextRequiredTarget(preferredSectionId);
    /// <summary>Returns definition-declared dependent paths without reading answers or dynamic keys.</summary>
    public IReadOnlyList<DefinitionPath> GetDeclaredControllerDependents(DefinitionPath controller) =>
        _lifetime.WorkspaceReview.GetDeclaredControllerDependents(controller);
    public WorkspaceActionableTarget? ResolveActionableTarget(DefinitionDiagnostic diagnostic) =>
        _lifetime.WorkspaceReview.ResolveActionableTarget(diagnostic);

    public DiscoveryZeroMatchSummary? GetDiscoveryZeroMatchSummary() => _lifetime.WorkspaceReview.GetDiscoveryZeroMatchSummary();
    /// <summary>Returns localized metadata and output bindings for one configuration path without reading answers.</summary>
    public DefinitionDiscoveryEntry? GetFieldMetadata(DefinitionPath dataPath) => _lifetime.WorkspaceReview.GetFieldMetadata(dataPath);
    public IReadOnlyList<WorkspaceCommandDescriptor> GetAvailableCommands(string? query = null) => _lifetime.WorkspaceReview.GetAvailableCommands(query);
    internal SectionReviewCoverage GetSectionCoverage(string sectionId, out bool hasNewlyRelevantSettings) =>
        _lifetime.View.GetSectionCoverage(sectionId, out hasNewlyRelevantSettings);

    public bool CanUndo { get { lock (_lifetime.Gate) return !_lifetime.Disposed && _lifetime.UndoHistory.CanUndo; } }
    public bool CanRedo { get { lock (_lifetime.Gate) return !_lifetime.Disposed && _lifetime.UndoHistory.CanRedo; } }
    public string? LastUndoLabel { get { lock (_lifetime.Gate) return _lifetime.Disposed ? null : _lifetime.UndoHistory.LastUndoLabel; } }
    public string? LastRedoLabel { get { lock (_lifetime.Gate) return _lifetime.Disposed ? null : _lifetime.UndoHistory.LastRedoLabel; } }
    public bool Undo() => _lifetime.HistoryCommands.Undo();
    public bool Redo() => _lifetime.HistoryCommands.Redo();

    public event EventHandler? InputChanged;
    protected override void OnPropertyChanged(PropertyChangedEventArgs e) =>
        _lifetime.Mutations.Notify(() => base.OnPropertyChanged(e));
    protected override void OnPropertyChanging(PropertyChangingEventArgs e) =>
        _lifetime.Mutations.Notify(() => base.OnPropertyChanging(e));
    internal DefinitionFormMutationGate.Scope BeginMutation(string? undoLabel = null) => _lifetime.Mutations.Enter(undoLabel);

    public void Dispose() => _lifetime.Dispose();
}
