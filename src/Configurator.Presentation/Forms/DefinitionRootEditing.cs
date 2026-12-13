namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation.Commands;

public sealed partial class DefinitionFormModel
{

    /// <summary>Edits literal configuration coordinates, independently of ordinary field identifiers.</summary>
    public bool EditValue(DefinitionPath path, string? text) => _lifetime.RootEdits.EditValue(path, text);
    /// <summary>Supplies a typed value at literal configuration coordinates. Null explicitly omits it.</summary>
    public bool SetValue(DefinitionPath path, JsonElement? value) => _lifetime.RootEdits.SetValue(path, value);
    /// <summary>Removes the override and omission at literal configuration coordinates.</summary>
    public bool ResetValue(DefinitionPath path) => _lifetime.RootEdits.ResetValue(path);
    /// <summary>Selects the declared branch at literal configuration coordinates through Core's discriminator.</summary>
    public bool SelectVariant(DefinitionPath path, int index) => _lifetime.RootEdits.SelectVariant(path, index);
    /// <summary>Returns admitted metadata for literal configuration coordinates.</summary>
    public DefinitionNode? GetEditorSchema(DefinitionPath path) => _lifetime.RootEdits.GetEditorSchema(path);
    /// <summary>Reads current Core facts by literal configuration coordinates.</summary>
    public DefinitionNodeState? GetEditorState(DefinitionPath path) => _lifetime.RootEdits.GetEditorState(path);
    /// <summary>Reads answer provenance at literal configuration coordinates.</summary>
    public DefinitionAnswerOrigin AnswerOrigin(DefinitionPath path) => _lifetime.RootEdits.AnswerOrigin(path);
    /// <summary>Identifies the logical node at literal configuration coordinates.</summary>
    public string GetEditorIdentity(DefinitionPath path) => _lifetime.RootEdits.GetEditorIdentity(path);
    /// <summary>Explicit private coordinates for the current root's property and typed-map children.</summary>
    public IReadOnlyList<DefinitionPath> GetRootChildren() => _lifetime.RootEdits.GetRootChildren();

    internal DefinitionAnswerOrigin RootAnswerOrigin(IReadOnlyList<string> path, DefinitionValidationResult validation) =>
        _lifetime.RootEdits.RootAnswerOrigin(path, validation);
    internal bool TryOrdinaryRootPath(IReadOnlyList<string> path, out string[] ordinary) => _lifetime.RootEdits.TryOrdinaryRootPath(path, out ordinary);
    internal JsonElement? ReadRootValue(IReadOnlyList<string> path, DefinitionValidationResult? validation = null) =>
        _lifetime.RootEdits.ReadRootValue(path, validation);
    internal bool TryEditorMetadata(DefinitionPath path, out DefinitionFormIndex.Node node, out bool inheritedSecret) =>
        _lifetime.RootEdits.TryEditorMetadata(path, out node, out inheritedSecret);
    internal string RootEditorIdentity(IReadOnlyList<string> path) => _lifetime.RootEdits.RootEditorIdentity(path);
    internal bool TryRootMetadata(IReadOnlyList<string> path, out DefinitionFormIndex.Node node,
        out bool inheritedSecret, DefinitionValidationResult? validation = null) =>
        _lifetime.RootEdits.TryRootMetadata(path, out node, out inheritedSecret, validation);
    /// <summary>Also reports whether an ancestor or selected branch above the resolved node declares a non-public sensitivity.</summary>
    internal bool TryRootMetadata(IReadOnlyList<string> path, out DefinitionFormIndex.Node node,
        out bool inheritedSecret, out bool inheritedProtected, DefinitionValidationResult? validation = null) =>
        _lifetime.RootEdits.TryRootMetadata(path, out node, out inheritedSecret, out inheritedProtected, validation);
    internal IEnumerable<DefinitionDiagnostic> RootInputDiagnostics() => _lifetime.RootEdits.RootInputDiagnostics();

    private sealed class RootEdits(FormLifetime lifetime)
    {
        internal bool EditValue(DefinitionPath path, string? text)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: text is null ? "UndoActionOmit" : "UndoActionEdit", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            return TryOrdinaryRootPath(path.Segments, out string[] ordinary)
                ? lifetime.Form.EditValue(ordinary, text) : EditRootValue(path.Segments, text);
        }

        internal bool SetValue(DefinitionPath path, JsonElement? value)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: value is null ? "UndoActionOmit" : "UndoActionEdit", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            bool accepted = ApplyEditorValue(path, value, clearDrafts: true);
            if (accepted)
            {
                if (path.Segments.Count == 0) lifetime.Editing.ResetCorrectionTiming();
                else lifetime.FieldChanges.MarkTouchedCore(path);
            }
            return accepted;
        }

        internal bool ResetValue(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionReset", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            return TryOrdinaryRootPath(path.Segments, out string[] ordinary)
                ? lifetime.Form.ResetValue(ordinary) : ResetRootValue(path.Segments);
        }

        internal bool ResetRootValue(IReadOnlyList<string> path)
        {
            if (!TryRootMetadata(path, out DefinitionFormIndex.Node node, out bool inheritedSecret) ||
                lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets &&
                    DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret)) return false;
            bool accepted = path.Count == 0
                ? ApplyRootValue(path, JsonSerializer.SerializeToElement(new Dictionary<string, object>()), clearDrafts: true)
                : ApplyRootValue(path, null, clearDrafts: true);
            if (!accepted) return false;
            lifetime.Omitted.RemoveWhere(existing => existing.Segments.Take(path.Count).SequenceEqual(path));
            lifetime.Editing.RootInput.Origins.RemoveAll(existing => existing.Path.Take(path.Count).SequenceEqual(path));
            lifetime.Facts = null;
            return true;
        }

        internal bool SelectVariant(DefinitionPath path, int index)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionChangeVariant", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (TryOrdinaryRootPath(path.Segments, out string[] ordinary)) return lifetime.Form.SelectVariant(ordinary, index);
            if (!TryRootMetadata(path.Segments, out DefinitionFormIndex.Node node, out _) ||
                index < 0 || index >= node.Variants.Count || node.Schema.Discriminator is not { } discriminator) return false;
            JsonElement value = node.Variants[index].Schema.Properties[discriminator].Keywords.GetProperty("const");
            if (ReadRootValue(path.Segments) is { } current &&
                ReferenceEquals(objA: DefinitionValidator.SelectVariant(node.Schema, current), objB: node.Variants[index].Schema))
                return SetValue(DefinitionPath.FromSegments([.. path.Segments, discriminator]), value);
            return SetValue(path, JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement> { [discriminator] = value }));
        }

        internal DefinitionNode? GetEditorSchema(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) ? node.Schema : null;
            }
        }

        internal DefinitionNodeState? GetEditorState(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.Facts.EditorState(path);
            }
        }

        internal DefinitionAnswerOrigin AnswerOrigin(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return TryOrdinaryRootPath(path.Segments, out string[] ordinary)
                    ? lifetime.Form.AnswerOrigin(ordinary, lifetime.Form.Facts.Validation) : RootAnswerOrigin(path.Segments, lifetime.Form.Facts.Validation);
            }
        }

        internal DefinitionAnswerOrigin RootAnswerOrigin(IReadOnlyList<string> path, DefinitionValidationResult validation)
        {
            if (!TryRootMetadata(path, out _, out _, validation) || ReadRootValue(path, validation) is null)
                return DefinitionAnswerOrigin.Omitted;
            if (!DefinitionSuppliedValue.Contains(JsonSerializer.SerializeToElement(lifetime.Editing.Root), path))
                return DefinitionAnswerOrigin.Defaulted;
            return lifetime.Editing.RootInput.Origins.Where(item => path.Take(item.Path.Length).SequenceEqual(item.Path))
                .OrderByDescending(item => item.Path.Length).Select(item => item.Origin)
                .FirstOrDefault(DefinitionAnswerOrigin.Explicit);
        }

        internal string GetEditorIdentity(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return RootEditorIdentity(path.Segments);
            }
        }

        internal bool TryOrdinaryRootPath(IReadOnlyList<string> path, out string[] ordinary)
        {
            DefinitionFieldId? fieldId = path.Count == 0 ? null : lifetime.Index!.FieldIdsByName.GetValueOrDefault(path[0]);
            ordinary = fieldId is null ? [] : [fieldId.ToString(), .. path.Skip(1)];
            return fieldId is not null;
        }

        internal JsonElement? ReadRootValue(IReadOnlyList<string> path, DefinitionValidationResult? validation = null) =>
            (validation ?? lifetime.Facts?.Validation ?? DefinitionValidator.Validate(lifetime.Form.Definition, lifetime.Form.Snapshot()))
                .TryGetEffectiveValue(DefinitionPath.FromSegments(path), out JsonElement value) ? value : null;

        internal JsonElement? ReadEditorValue(DefinitionPath path, DefinitionValidationResult? validation = null) =>
            TryOrdinaryRootPath(path.Segments, out string[] ordinary)
                ? lifetime.Form.ReadEffectiveValue(ordinary, validation) : ReadRootValue(path.Segments, validation);

        internal bool TryEditorMetadata(DefinitionPath path, out DefinitionFormIndex.Node node, out bool inheritedSecret) =>
            TryOrdinaryRootPath(path.Segments, out string[] ordinary)
                ? lifetime.Form.TryMetadataNode(ordinary, out node, out inheritedSecret)
                : TryRootMetadata(path.Segments, out node, out inheritedSecret);

        internal bool IsEditorActive(DefinitionPath path)
        {
            DefinitionFormFacts facts = lifetime.Form.Facts;
            if (!IsRelevant(path, facts.Validation)) return false;
            // Core marks descendants inactive while their container is absent. Its active owner permits supply.
            for (int length = 1; length <= path.Segments.Count; length++)
            {
                DefinitionPath prefix = length == path.Segments.Count
                    ? path
                    : DefinitionPath.FromSegments(path.Segments.Take(length));
                if (facts.EditorState(prefix) is not { } state) continue;
                if (!state.IsActive) return false;
                if (!state.IsProvided && IsContainer(prefix, facts.Validation)) return true;
            }
            return true;
        }

        private static bool IsRelevant(DefinitionPath path, DefinitionValidationResult validation) =>
            path.Segments.Count == 0 || validation.ConfigurationContext is not { } context ||
            context.RelevantLocations.Contains(path);

        private bool IsContainer(DefinitionPath prefix, DefinitionValidationResult validation) =>
            TryRootMetadata(prefix.Segments, out DefinitionFormIndex.Node owner, out _, validation) &&
            owner.Schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence;

        internal bool ApplyEditorValue(DefinitionPath path, JsonElement? value, bool clearDrafts,
            IReadOnlyCollection<DefinitionPath>? replacementOmissions = null) =>
            TryOrdinaryRootPath(path.Segments, out string[] ordinary)
                ? lifetime.FieldChanges.ApplyValue(ordinary, value, clearDrafts) : ApplyRootValue(path.Segments, value, clearDrafts, replacementOmissions);

        internal string RootEditorIdentity(IReadOnlyList<string> path)
        {
            if (TryOrdinaryRootPath(path, out string[] ordinary)) return lifetime.Form.GetEditorIdentity(ordinary);
            if (!TryRootMetadata(path, out _, out _)) throw new ArgumentException(message: "editor-path-invalid", paramName: nameof(path));
            return new DefinitionEditorIdentity(lifetime.Form, lifetime.Editing).Resolve("root-" + lifetime.Form.ViewIdentity, path, root: true, EditorCoordinates.Literal);
        }

        internal bool IsRootLocation(IReadOnlyList<string> path) =>
            path.Count == 0 || lifetime.Index!.FindFieldId(path[0]) is null;

        internal List<string> ChangedBranchIdentities(IReadOnlyDictionary<string, JsonElement> replacement,
            IReadOnlyDictionary<string, JsonElement>? original = null) =>
            new DefinitionBranchChanges(lifetime.Form).Retired(original: original ?? lifetime.Editing.Root, replacement: replacement);

        internal ReadOnlyCollection<DefinitionPath> GetRootChildren()
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                DefinitionNode schema = lifetime.Form.Definition.Configuration;
                if (schema.Variants.Count > 0)
                {
                    if (DefinitionValidator.SelectVariant(schema, JsonSerializer.SerializeToElement(lifetime.Editing.Root)) is not { } branch)
                        return [];
                    schema = branch;
                }
                return Array.AsReadOnly(schema.Properties.Keys.Concat(schema.AdditionalProperties is null ? [] :
                    lifetime.Editing.Root.Keys.Where(name => !schema.Properties.ContainsKey(name)))
                    .Select(name => DefinitionPath.FromSegments([name])).ToArray());
            }
        }

        internal bool TryRootMetadata(IReadOnlyList<string> path, out DefinitionFormIndex.Node node,
            out bool inheritedSecret, DefinitionValidationResult? validation = null) =>
            TryRootMetadata(path, out node, out inheritedSecret, out _, validation);

        internal bool TryRootMetadata(IReadOnlyList<string> path, out DefinitionFormIndex.Node node,
            out bool inheritedSecret, out bool inheritedProtected, DefinitionValidationResult? validation = null) =>
            lifetime.Form.EditorMetadata.TryResolve(path, EditorCoordinates.Literal, validation, out node, out inheritedSecret, out inheritedProtected);

        internal bool ApplyRootValue(IReadOnlyList<string> path, JsonElement? value, bool clearDrafts,
            IReadOnlyCollection<DefinitionPath>? replacementOmissions = null)
        {
            DefinitionPath location = DefinitionPath.FromSegments(path);
            var edit = new DefinitionRootEdit(lifetime.Form, location, value);
            if (edit.Propose(lifetime.Editing, clearDrafts, replacementOmissions ?? lifetime.Omitted) is not { } proposal) return false;
            var (values, omissions) = proposal;
            string identity = RootEditorIdentity(path);
            IReadOnlyList<string> retiredBranches = ChangedBranchIdentities(values);
            lifetime.Editing.Root.Clear();
            foreach ((string name, JsonElement element) in values) lifetime.Editing.Root.Add(name, element);
            foreach (string retired in retiredBranches) lifetime.Editing.RetireBranch(retired);
            if (clearDrafts) RetireRootDrafts(location, identity, value is not null);
            lifetime.Omitted.Clear();
            lifetime.Omitted.UnionWith(omissions);
            if (value is null && !lifetime.Omitted.Any(omitted => omitted.IsPrefixOf(location))) lifetime.Omitted.Add(location);
            lifetime.PublishInput();
            return true;
        }

        private void RetireRootDrafts(DefinitionPath location, string identity, bool supplied)
        {
            IReadOnlyList<string> path = location.Segments;
            if (supplied)
                foreach (DefinitionPath ancestor in lifetime.Omitted.Where(omitted => omitted.IsPrefixOf(location)).ToArray())
                    RecordRootOrigin(ancestor.Segments, DefinitionAnswerOrigin.Explicit, clearDescendants: false);
            lifetime.Editing.RootInput.InvalidPaths.RemoveAll(existing => existing.Take(path.Count).SequenceEqual(path));
            lifetime.Editing.RootInput.DraftTexts.RemoveAll(existing => existing.Path.Take(path.Count).SequenceEqual(path));
            RecordRootOrigin(path, supplied ? DefinitionAnswerOrigin.Explicit : DefinitionAnswerOrigin.Omitted);
            lifetime.Editing.ClearRows(identity);
        }

        internal bool EditRootValue(IReadOnlyList<string> path, string? text)
        {
            if (lifetime.Form.ProfileBlocks(DefinitionPath.FromSegments(path))) return false;
            if (!TryRootMetadata(path, out DefinitionFormIndex.Node node, out bool inheritedSecret) ||
                lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets &&
                    DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret)) return false;
            if (text is null) return ApplyRootValue(path, null, clearDrafts: true);
            if (DefinitionScalarEditing.TryParse(@type: node.Type, text: text, node.Metadata, out JsonElement? value) &&
                ApplyRootValue(path, value, clearDrafts: true)) return true;
            DefinitionFieldState input = lifetime.Editing.RootInput;
            input.InvalidPaths.RemoveAll(existing => existing.SequenceEqual(path));
            input.InvalidPaths.Add(path.ToArray());
            input.DraftTexts.RemoveAll(existing => existing.Path.SequenceEqual(path));
            if (text.Length <= 65_536 && input.DraftTexts.Sum(draft => draft.Text.Length) + text.Length <= 65_536)
                input.DraftTexts.Add((path.ToArray(), text));
            lifetime.PublishInput();
            return false;
        }

        internal void RecordRootOrigin(IReadOnlyList<string> path, DefinitionAnswerOrigin origin, bool clearDescendants = true)
        {
            lifetime.Editing.RootInput.Origins.RemoveAll(existing => existing.Path.SequenceEqual(path) ||
                clearDescendants && existing.Path.Take(path.Count).SequenceEqual(path));
            lifetime.Editing.RootInput.Origins.Add((path.ToArray(), origin));
        }

        internal IEnumerable<DefinitionDiagnostic> RootInputDiagnostics()
        {
            foreach (string[] path in lifetime.Editing.RootInput.InvalidPaths) yield return lifetime.Form.CorrectionCoordinates.ForRoot(path);
        }
    }
}
