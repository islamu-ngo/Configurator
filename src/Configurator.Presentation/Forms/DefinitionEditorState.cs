namespace Configurator.Presentation;

using System.Globalization;
using Configurator.Core.Definitions;
using Configurator.Presentation.Commands;

public enum DefinitionAnswerOrigin { Omitted, Defaulted, Imported, Explicit, Generated }

/// <summary>Controls ordinary disclosure only; activation, selected experience and edit authority remain authoritative.</summary>
public enum DefinitionEditorVisibilityPolicy { Authored, Direct, Continuous }

public sealed partial class DefinitionFormModel
{
    public bool SetEditorExpanded(IReadOnlyList<string> path, bool expanded) => SetEditorExpanded(DataPath(path), expanded);
    public bool SetEditorExpanded(DefinitionPath path, bool expanded) => _lifetime.EditorStateQueries.SetEditorExpanded(path, expanded);
    public bool IsEditorExpanded(IReadOnlyList<string> path) => IsEditorExpanded(DataPath(path));
    public bool IsEditorExpanded(DefinitionPath path) => _lifetime.EditorStateQueries.IsEditorExpanded(path);

    /// <summary>Reads transient invalid editor text only through the current workspace custody fence.</summary>
    public string? ReadDraftText(IReadOnlyList<string> path) => _lifetime.EditorStateQueries.ReadDraftText(path);
    public string? ReadDraftText(DefinitionPath path) => _lifetime.EditorStateQueries.ReadDraftText(path);
    public bool HasInputError(DefinitionPath path) => _lifetime.EditorStateQueries.HasInputError(path);
    public DefinitionAnswerOrigin AnswerOrigin(IReadOnlyList<string> path) => _lifetime.EditorStateQueries.AnswerOrigin(path);
    internal DefinitionAnswerOrigin AnswerOrigin(IReadOnlyList<string> path, DefinitionValidationResult validation) =>
        _lifetime.EditorStateQueries.AnswerOrigin(path, validation);

    /// <summary>Removes the supplied override and suppression so Core may initialize this location again.</summary>
    public bool ResetValue(IReadOnlyList<string> path) => _lifetime.EditorStateQueries.ResetValue(path);
    /// <summary>Identifies a logical editor without incorporating answers; surviving rows retain their token.</summary>
    public string GetEditorIdentity(IReadOnlyList<string> path) => _lifetime.EditorStateQueries.GetEditorIdentity(path);

    private DefinitionCorrectionCoordinates CorrectionCoordinates => new(this, _lifetime.Index, _lifetime.Editing);
    private DefinitionDiagnostic SafeInputDiagnostic(DefinitionDiagnostic diagnostic) => CorrectionCoordinates.ForField(diagnostic);
    internal bool TryCorrectionPath(string fieldId, DefinitionCorrectionLocation location,
        DefinitionValidationResult validation, out IReadOnlyList<string> path) =>
        CorrectionCoordinates.TryResolve(fieldId, location, validation, out path);
    public bool FocusCorrection(string fieldId, DefinitionCorrectionLocation location, bool preserveDiscovery = false) =>
        _lifetime.EditorStateQueries.FocusCorrection(fieldId, location, preserveDiscovery);

    /// <summary>Explicitly resolves current private workspace coordinates for a local renderer, never for diagnostics or transport.</summary>
    public bool TryResolveCorrection(string fieldId, DefinitionCorrectionLocation location, out IReadOnlyList<string> path) =>
        _lifetime.EditorStateQueries.TryResolveCorrection(fieldId, location, out path);
    /// <summary>Resolves current safe correction coordinates to a literal private editor path.</summary>
    public bool TryResolveCorrectionPath(string fieldId, DefinitionCorrectionLocation location, out DefinitionPath path) =>
        _lifetime.EditorStateQueries.TryResolveCorrectionPath(fieldId, location, out path);
    /// <summary>Opens exact literal ancestors for correction without changing answers or granting consent.</summary>
    public bool FocusEditor(IReadOnlyList<string> path, bool preserveDiscovery = false) => FocusEditor(DataPath(path), preserveDiscovery);
    public bool FocusEditor(DefinitionPath path, bool preserveDiscovery = false) => _lifetime.EditorStateQueries.FocusEditor(path, preserveDiscovery);

    private sealed class EditorStateQueries(FormLifetime lifetime)
    {
        internal bool SetEditorExpanded(DefinitionPath path, bool expanded)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (!lifetime.Form.TryEditorMetadata(path, out _, out _)) return false;
            string identity = lifetime.Form.GetEditorIdentity(path);
            lifetime.View.ClearEditorExpansion(identity, includeSelf: false);
            lifetime.View.EditorExpansion[identity] = expanded;
            if (!expanded)
                lifetime.View.ClearPromotions(identity);
            lifetime.InvalidateView();
            return true;
        }

        internal bool IsEditorExpanded(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryEditorMetadata(path, out _, out _)) return false;
                if (lifetime.Form.Visibility.TryLocalExpansion(path, out bool expanded)) return expanded;
                DefinitionFormSection? section = path.Segments.Count > 0 ? lifetime.Index!.ResolveSection(path) : null;
                return lifetime.View.IsSectionExpanded(section) ||
                    (lifetime.View.EditorVisibility != DefinitionEditorVisibilityPolicy.Continuous &&
                        lifetime.Form.EffectiveDisclosure == FieldDisclosure.Advanced);
            }
        }

        internal string? ReadDraftText(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryMetadata(path, out _, out _) || !lifetime.Form.CanMutate(path)) return null;
                if (lifetime.RootEdits.IsRootLocation(path))
                    return lifetime.Editing.RootInput.DraftTexts.FirstOrDefault(draft => draft.Path.SequenceEqual(path)).Text;
                return lifetime.Form.Fields[lifetime.Index!.FieldPosition(path[0])].DraftText(path);
            }
        }

        internal string? ReadDraftText(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.Form.TryOrdinaryRootPath(path.Segments, out string[] ordinary)) return ReadDraftText(ordinary);
                if (!lifetime.Form.TryRootMetadata(path.Segments, out DefinitionFormIndex.Node node, out bool inheritedSecret) ||
                    lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets &&
                        DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret)) return null;
                return lifetime.Editing.RootInput.DraftTexts.FirstOrDefault(draft => draft.Path.SequenceEqual(path.Segments)).Text;
            }
        }

        internal bool HasInputError(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.TryOrdinaryRootPath(path.Segments, out string[] ordinary) ? lifetime.Form.HasInputError(ordinary)
                    : lifetime.Editing.RootInput.InvalidPaths.Any(existing => existing.SequenceEqual(path.Segments));
            }
        }

        internal DefinitionAnswerOrigin AnswerOrigin(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return AnswerOrigin(path, lifetime.Form.Facts.Validation);
            }
        }

        internal DefinitionAnswerOrigin AnswerOrigin(IReadOnlyList<string> path, DefinitionValidationResult validation)
        {
            if (!lifetime.Form.TryMetadataNode(path, out _, out _, validation) || lifetime.Form.ReadEffectiveValue(path, validation) is null)
                return DefinitionAnswerOrigin.Omitted;
            if (lifetime.RootEdits.IsRootLocation(path))
                return lifetime.Form.RootAnswerOrigin(path, validation);
            DefinitionFieldInput input = lifetime.Form.Fields[lifetime.Index!.FieldPosition(path[0])];
            if (!DefinitionSuppliedValue.Contains(input.Value, path.Skip(1))) return DefinitionAnswerOrigin.Defaulted;
            DefinitionAnswerOrigin origin = input.OriginAt(path);
            return origin == DefinitionAnswerOrigin.Omitted ? DefinitionAnswerOrigin.Defaulted : origin;
        }

        internal void RecordOverride(IReadOnlyList<string> path, bool omitted)
        {
            path = lifetime.Form.DataPath(path).Segments;
            if (omitted && lifetime.Omitted.Any(existing =>
                path.Take(existing.Segments.Count).SequenceEqual(existing.Segments))) return;
            lifetime.Omitted.RemoveWhere(existing => existing.Segments.Take(path.Count).SequenceEqual(path) ||
                path.Take(existing.Segments.Count).SequenceEqual(existing.Segments));
            if (omitted) lifetime.Omitted.Add(DefinitionPath.FromSegments(path));
        }

        internal bool ResetValue(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionReset", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (!lifetime.Form.TryMetadataNode(path, out _, out _) || !lifetime.Form.CanMutate(path)) return false;
            if (lifetime.RootEdits.IsRootLocation(path))
                return lifetime.RootEdits.ResetRootValue(path);
            DefinitionFieldInput input = lifetime.Form.Fields[lifetime.Index!.FieldPosition(path[0])];
            if (!DefinitionContainerEdit.TryResetField(input, path, out var replacement)) return false;
            long before = lifetime.Form.InputRevision;
            if (!input.TrySetValue(replacement, recordOrigin: false)) return false;
            IReadOnlyList<string> dataPath = lifetime.Form.DataPath(path).Segments;
            lifetime.Omitted.RemoveWhere(existing => existing.Segments.Take(dataPath.Count).SequenceEqual(dataPath));
            input.ForgetOrigin(path);
            input.ClearDrafts(path);
            ClearRowIdentities(path);
            if (lifetime.Form.InputRevision == before) lifetime.PublishInput();
            return true;
        }

        internal string GetEditorIdentity(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryMetadata(path, out _, out _)) throw new ArgumentException(message: "editor-path-invalid", paramName: nameof(path));
                bool root = lifetime.RootEdits.IsRootLocation(path);
                string identity = root ? "root-" + lifetime.Form.ViewIdentity : lifetime.Index!.RootIdentity(path[0]);
                return new DefinitionEditorIdentity(lifetime.Form, lifetime.Editing).Resolve(identity, path, root, EditorCoordinates.Field);
            }
        }

        internal void ClearRowIdentities(IReadOnlyList<string> path)
        {
            string identity = GetEditorIdentity(path);
            lifetime.Editing.ClearRows(identity);
        }

        internal void RetainRowOrigins(DefinitionPath path, DefinitionAnswerOrigin[] origins)
        {
            if (lifetime.Form.TryOrdinaryRootPath(path.Segments, out string[] ordinary))
            {
                RetainRowOrigins(ordinary, origins);
                return;
            }
            for (int index = 0; index < origins.Length; index++)
                lifetime.RootEdits.RecordRootOrigin([.. path.Segments, index.ToString(CultureInfo.InvariantCulture)],
                    origins[index], clearDescendants: false);
            lifetime.RootEdits.RecordRootOrigin(path.Segments, DefinitionAnswerOrigin.Explicit, clearDescendants: false);
        }

        private void RetainRowOrigins(string[] path, DefinitionAnswerOrigin[] origins)
        {
            DefinitionFieldInput input = lifetime.Form.Fields.Single(item => item.Definition.Id.ToString() == path[0]);
            for (int index = 0; index < origins.Length; index++)
                input.RecordOrigin([.. path, index.ToString(CultureInfo.InvariantCulture)], origins[index], clearDescendants: false);
            input.RecordOrigin(path, DefinitionAnswerOrigin.Explicit, clearDescendants: false);
        }

        internal void RecordMaterializedOrigins(string[] path)
        {
            DefinitionValidationResult validation = lifetime.Form.Facts.Validation;
            DefinitionFieldInput input = lifetime.Form.Fields[lifetime.Index!.FieldPosition(path[0])];
            foreach (DefinitionNodeState node in validation.Nodes.Where(node => node.FieldId == path[0] && node.IsProvided))
            {
                string[] location = [node.FieldId, .. node.RelativePath];
                if (location.Take(path.Length).SequenceEqual(path) &&
                    AnswerOrigin(location, validation) == DefinitionAnswerOrigin.Defaulted)
                    input.RecordOrigin(location, DefinitionAnswerOrigin.Defaulted, clearDescendants: false);
            }
        }

        internal void RecordMaterializedOrigins(DefinitionPath path)
        {
            if (lifetime.Form.TryOrdinaryRootPath(path.Segments, out string[] ordinary))
            {
                RecordMaterializedOrigins(ordinary);
                return;
            }
            DefinitionValidationResult validation = lifetime.Form.Facts.Validation;
            foreach (DefinitionNodeState node in validation.Nodes)
                if (node.IsProvided && lifetime.Form.TryCorrectionPath(node.FieldId, node.Location, validation, out var resolved))
                {
                    DefinitionPath location = node.FieldId.Length == 0 ? DefinitionPath.FromSegments(resolved) : lifetime.Form.DataPath(resolved);
                    if (location.Segments.Take(path.Segments.Count).SequenceEqual(path.Segments) &&
                        lifetime.Form.RootAnswerOrigin(location.Segments, validation) == DefinitionAnswerOrigin.Defaulted)
                        lifetime.RootEdits.RecordRootOrigin(location.Segments, DefinitionAnswerOrigin.Defaulted, clearDescendants: false);
                }
        }

        internal bool FocusCorrection(string fieldId, DefinitionCorrectionLocation location, bool preserveDiscovery)
        {
            ArgumentNullException.ThrowIfNull(location);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            return TryResolveCorrectionPath(fieldId, location, out DefinitionPath path) &&
                FocusEditor(path, preserveDiscovery);
        }

        internal bool TryResolveCorrection(string fieldId, DefinitionCorrectionLocation location, out IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(fieldId);
            ArgumentNullException.ThrowIfNull(location);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                path = Array.Empty<string>();
                return location.InputRevision == lifetime.Form.InputRevision &&
                    lifetime.Form.TryCorrectionPath(fieldId, location, lifetime.Form.Facts.Validation, out path);
            }
        }

        internal bool TryResolveCorrectionPath(string fieldId, DefinitionCorrectionLocation location, out DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(fieldId);
            ArgumentNullException.ThrowIfNull(location);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                path = DefinitionPath.FromSegments([]);
                if (location.InputRevision != lifetime.Form.InputRevision ||
                    !lifetime.Form.TryCorrectionPath(fieldId, location, lifetime.Form.Facts.Validation, out IReadOnlyList<string> resolved)) return false;
                path = fieldId.Length == 0 ? DefinitionPath.FromSegments(resolved) : lifetime.Form.DataPath(resolved);
                return true;
            }
        }

        internal bool FocusEditor(DefinitionPath path, bool preserveDiscovery)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (!lifetime.Form.TryEditorMetadata(path, out _, out _) || !lifetime.RootEdits.IsEditorActive(path)) return false;
            DefinitionFormSection? section = path.Segments.Count > 0 ? lifetime.Index!.ResolveSection(path) : null;
            SelectCorrectionExperience(section);
            if (!preserveDiscovery)
            {
                lifetime.View.DiscoverySelection = new();
                lifetime.Display.InvalidateSearch();
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.DiscoveryQuery));
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.DiscoverySelection));
            }
            if (section is not null && path.Segments.Count > 0)
            {
                string rootFieldId = DefinitionProfile.FieldId(path.Segments[0]).ToString();
                foreach (DefinitionFormSectionGroup group in section.Groups)
                    if (group.Fields.Contains(rootFieldId, StringComparer.Ordinal))
                        lifetime.View.GroupExpansion[(section.Id, group.Id)] = true;
            }
            for (int length = 0; length <= path.Segments.Count; length++)
                lifetime.View.PromotedPaths.Add(lifetime.Form.GetEditorIdentity(DefinitionPath.FromSegments(path.Segments.Take(length))));
            lifetime.InvalidateView();
            return true;
        }

        private void SelectCorrectionExperience(DefinitionFormSection? section)
        {
            if (lifetime.View.EditorVisibility != DefinitionEditorVisibilityPolicy.Continuous &&
                section is not null && !lifetime.Form.Experiences.Single(item => item.Id == lifetime.Form.SelectedExperienceId).Sections.Contains(section.Id) &&
                lifetime.Form.Experiences.FirstOrDefault(item => item.Sections.Contains(section.Id)) is { } experience)
                lifetime.Form.SelectExperience(experience.Id);
        }
    }
}
