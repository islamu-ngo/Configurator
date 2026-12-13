namespace Configurator.Presentation;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Presentation.Commands;

public sealed partial class DefinitionFormModel
{
    private sealed class FieldChanges(FormLifetime lifetime)
    {
        internal bool SelectOutput(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            DefinitionOutputSelector? selector = lifetime.Form.Definition.Presentation?.OutputSelector;
            return selector is not null && selector.Options.Any(option => option.Value == value)
                && lifetime.Form.SetValue(selector.Location, JsonSerializer.SerializeToElement(value));
        }

        internal bool SetValue(IReadOnlyList<string> path, JsonElement? value)
        {
            ArgumentNullException.ThrowIfNull(path);
            return ApplyValue(path, value, clearDrafts: true);
        }

        internal bool SelectChoice(DefinitionPath path, int index)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionSelectOption", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            return lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) &&
                node.Metadata.TryGetProperty("enum", out JsonElement choices) &&
                index >= 0 && index < choices.GetArrayLength() && lifetime.Form.SetValue(path, choices[index]);
        }

        internal bool SetNull(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionEdit", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            return lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) && node.Schema.IsNullable &&
                lifetime.Form.SetValue(path, JsonSerializer.SerializeToElement<object?>(null));
        }

        internal bool SelectVariant(IReadOnlyList<string> path, int index)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionChangeVariant", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (!lifetime.Form.TryMetadataNode(path, out DefinitionFormIndex.Node node, out _) ||
                index < 0 || index >= node.Schema.Variants.Count || node.Schema.Discriminator is not { } discriminator)
                return false;
            JsonElement value = node.Schema.Variants[index].Properties[discriminator].Keywords.GetProperty("const");
            if (lifetime.Form.ReadEffectiveValue(path) is { } current &&
                ReferenceEquals(objA: DefinitionValidator.SelectVariant(node.Schema, current), objB: node.Schema.Variants[index]))
                return SetValue([.. path, discriminator], value);
            return SetValue(path, JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement>
            { [discriminator] = value }));
        }

        internal bool ApplySuggestion(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionEdit", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node linked, out _)
                && linked.Schema.PresentationMetadata.SuggestedSource is not null)
            {
                DefinitionTransitionTransferPlan review = lifetime.Form.ReviewSuggestion(path);
                return review.Candidates.Count == 1 && lifetime.Form.ApplyTransfer(review, [review.Candidates[0].Id]).Succeeded;
            }
            return lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) &&
                node.Metadata.TryGetProperty("x-configurator", out JsonElement metadata) &&
                metadata.TryGetProperty("suggestedValue", out JsonElement suggested) && lifetime.Form.SetValue(path, suggested);
        }

        internal bool ApplyValue(IReadOnlyList<string> path, JsonElement? value, bool clearDrafts)
        {
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: value is null ? "UndoActionOmit" : "UndoActionEdit", locale: lifetime.Form.Locale)))
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.Form.ProfileBlocks(lifetime.Form.DataPath(path))) return false;
                if (lifetime.RootEdits.IsRootLocation(path)) return lifetime.RootEdits.ApplyRootValue(path, value, clearDrafts);
                if (path.Count == 0 || !lifetime.Form.TryMetadata(path, out _, out _) || value is not null && !lifetime.Form.CanMutate(path)) return false;
                DefinitionFieldInput field = lifetime.Form.Fields[lifetime.Index!.FieldPosition(path[0])];
                return path.Count == 1
                    ? ReplaceField(field, path, value, clearDrafts)
                    : EditMember(field, path, value, clearDrafts);
            }
        }

        private bool EditMember(DefinitionFieldInput field, IReadOnlyList<string> path, JsonElement? value, bool clearDrafts)
        {
            JsonElement? existing = lifetime.Form.ReadEffectiveValue([path[0]]);
            bool hasValue = !field.HasInputError([path[0]]) && existing is not null;
            if (!hasValue && value is null)
                return OmitAbsentMember(field, path, clearDrafts);

            JsonNode root = hasValue
                ? JsonNode.Parse(existing!.Value.GetRawText())!
                : field.Definition.Node.Type == DefinitionNodeType.Sequence ? new JsonArray() : new JsonObject();
            ContainerEditResult result = new DefinitionContainerEdit(lifetime.Form, path, EditorCoordinates.Field).Apply(root, value);
            if (result == ContainerEditResult.Rejected) return false;
            if (result == ContainerEditResult.OmittedAbsentMember)
                return OmitAbsentMember(field, path, markTouched: false);
            return CommitMember(field, path, root, value, clearDrafts);
        }

        private bool CommitMember(DefinitionFieldInput field, IReadOnlyList<string> path,
            JsonNode root, JsonElement? value, bool clearDrafts)
        {
            lifetime.EditorStateQueries.RecordMaterializedOrigins([path[0]]);
            if (!field.TrySetValue(JsonSerializer.SerializeToElement(root), recordOrigin: false)) return false;
            RemoveSuppliedOmissions();
            if (clearDrafts)
            {
                field.RecordOrigin(path, value is null ? DefinitionAnswerOrigin.Omitted : DefinitionAnswerOrigin.Explicit);
                MarkTouchedCore(lifetime.Form.DataPath(path));
                field.ClearDrafts(path);
                lifetime.EditorStateQueries.ClearRowIdentities(path);
            }
            return true;
        }

        private bool OmitAbsentMember(DefinitionFieldInput field, IReadOnlyList<string> path, bool markTouched)
        {
            field.RecordOrigin(path, DefinitionAnswerOrigin.Omitted);
            field.ClearDrafts(path);
            if (markTouched) MarkTouchedCore(lifetime.Form.DataPath(path));
            lifetime.PublishInput();
            return true;
        }

        private bool ReplaceField(DefinitionFieldInput field, IReadOnlyList<string> path, JsonElement? value, bool clearDrafts)
        {
            if (!field.TrySetValue(value, clearDrafts)) return false;
            if (clearDrafts)
            {
                field.ClearDrafts(path);
                lifetime.EditorStateQueries.ClearRowIdentities(path);
                MarkTouchedCore(lifetime.Form.DataPath(path));
            }
            RemoveSuppliedOmissions();
            return true;
        }

        internal bool EditValue(IReadOnlyList<string> path, string? text)
        {
            ArgumentNullException.ThrowIfNull(path);
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: text is null ? "UndoActionOmit" : "UndoActionEdit", locale: lifetime.Form.Locale)))
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.RootEdits.IsRootLocation(path)) return lifetime.RootEdits.EditRootValue(path, text);
                if (!lifetime.Form.TryMetadataNode(path, out DefinitionFormIndex.Node node, out _) || !lifetime.Form.CanMutate(path)) return false;
                if (text is not null) PromoteCorrectionPath(path);
                DefinitionFieldInput field = lifetime.Form.Fields[lifetime.Index!.FieldPosition(path[0])];
                long before = lifetime.Form.InputRevision;
                if (text is not null) return EditDraft(field, node, path, text, before);
                bool omitted = SetValue(path, null);
                if (omitted && lifetime.Form.InputRevision == before) lifetime.PublishInput();
                return omitted;
            }
        }

        private void PromoteCorrectionPath(IReadOnlyList<string> path)
        {
            if (!lifetime.Form.Facts.NeedsCorrection(path)) return;
            for (int length = 1; length <= path.Count; length++)
                lifetime.View.PromotedPaths.Add(lifetime.Form.GetEditorIdentity(path.Take(length).ToArray()));
        }

        private bool EditDraft(DefinitionFieldInput field, DefinitionFormIndex.Node node,
            IReadOnlyList<string> path, string text, long before)
        {
            if (path.Count == 1)
            {
                field.Text = text;
                return field.InputDiagnosticCode is null && field.TryValue(out _);
            }
            bool accepted = DefinitionScalarEditing.TryParse(@type: node.Type,
                text: text, node.Metadata, out JsonElement? value) && SetValue(path, value);
            field.SetDraftValidity(path, accepted);
            field.RetainDraft(path, accepted ? null : text);
            if (lifetime.Form.InputRevision == before) lifetime.PublishInput();
            return accepted;
        }

        internal bool AllowsValue(FieldDefinition field, string text, JsonElement? candidate)
        {
            if (lifetime.Form.ProfileBlocks(DefinitionPath.FromSegments([field.Name]))) return false;
            DefinitionFieldInput input = lifetime.Form.Fields[lifetime.Index!.FieldPositions[field.Id]];
            string? rejection = DefinitionFieldValueAdmission.CheckBudget(lifetime.Form.InputRevision, lifetime.Editing.Root, lifetime.Omitted,
                field, text.Length, candidate);
            input.SetInputDiagnostic(rejection);
            return rejection is null && DefinitionFieldValueAdmission.AllowsDraft(lifetime.Form.SessionPrivacy, lifetime.Form.Definition, field, text, candidate);
        }

        private void RemoveSuppliedOmissions() =>
            lifetime.Omitted.RemoveWhere(path => DefinitionSuppliedValue.ContainsField(lifetime.Editing.Root, path));

        internal void MarkFieldTouched(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (path.Segments.Count > 0 && lifetime.Form.CanEdit(path) && MarkTouchedCore(path)) lifetime.InvalidateView();
            }
        }

        internal bool MarkTouchedCore(DefinitionPath path)
        {
            if (path.Segments.Count == 0 || lifetime.Editing.Touched.Count >= 65_536 || !lifetime.Editing.Touched.Add(path)) return false;
            lifetime.Rendering.InvalidatePresentation();
            return true;
        }

        internal void Edit(Func<bool> edit)
        {
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionEdit", locale: lifetime.Form.Locale)))
            {
                if (lifetime.Disposed) return;
                bool hadAdmissionError = lifetime.Form.Fields.Any(input => input.InputDiagnosticCode is not null);
                Dictionary<string, JsonElement>? original = lifetime.Index!.Root.HasVariants ? lifetime.Editing.Root.ToDictionary() : null;
                bool changed = edit();
                if (original is not null)
                    foreach (string identity in lifetime.RootEdits.ChangedBranchIdentities(replacement: lifetime.Editing.Root, original: original))
                        lifetime.Editing.RetireBranch(identity);
                if (changed || hadAdmissionError != lifetime.Form.Fields.Any(input => input.InputDiagnosticCode is not null)) lifetime.PublishInput();
            }
        }
    }
}
