namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;

public sealed partial class DefinitionFormModel
{
    private sealed class EditorQueries(FormLifetime lifetime, DefinitionEditorDisplay display)
    {
        internal bool IsEditorVisible(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node indexed, out _)) return false;
                if (lifetime.Form.Visibility.IsSelector(path) || !lifetime.RootEdits.IsEditorActive(path)) return false;
                return lifetime.Form.Visibility.IsActivePathVisible(path, indexed, lifetime.Form.Facts);
            }
        }

        internal bool IsContinuousActivePathVisible(DefinitionPath path, bool sectionExpanded) =>
            lifetime.Form.TryEditorMetadata(path, out _, out _) && !lifetime.Form.Visibility.IsSelector(path) &&
            lifetime.Form.Visibility.IsContinuousVisible(path, lifetime.Form.Facts, sectionExpanded);

        internal DefinitionAnswerOrigin RootFieldAnswerOrigin(
            DefinitionFieldId fieldId,
            DefinitionPath literalPath,
            bool inputError,
            DefinitionValidationResult validation)
        {
            if (inputError || !lifetime.Index!.Roots.ContainsKey(fieldId))
                return DefinitionAnswerOrigin.Omitted;
            DefinitionFieldInput input = lifetime.Form.Fields[lifetime.Index.FieldPositions[fieldId]];
            if (input.HasRootInputError() || !validation.TryGetEffectiveValue(literalPath, out _))
                return DefinitionAnswerOrigin.Omitted;
            if (input.Value is null)
                return DefinitionAnswerOrigin.Defaulted;
            DefinitionAnswerOrigin origin = input.OriginAtRoot();
            return origin == DefinitionAnswerOrigin.Omitted ? DefinitionAnswerOrigin.Defaulted : origin;
        }

        internal IReadOnlyList<string> GetRootFieldPath(string fieldId)
        {
            ArgumentNullException.ThrowIfNull(fieldId);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Index!.RootPath(fieldId);
            }
        }

        internal (IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys) GetEditorBindings(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (path.Count == 0 || !TryMetadataNode(path, out _, out _)) return ([], []);
                var binding = lifetime.Index!.OutputReach.GetBindings(DataPath(path));
                return (binding.ArtifactIds, binding.BindingKeys);
            }
        }

        internal DefinitionScalarFieldStamp GetScalarFieldRenderStamp(IReadOnlyList<string> path, bool inheritedSecret)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Rendering.Capture(lifetime.Index!, path, inheritedSecret);
            }
        }

        internal bool CanEdit(IReadOnlyList<string> path)
        {
            lock (lifetime.Gate)
            {
                if (lifetime.Disposed) return false;
                return lifetime.FieldValidationQueries.CanEditCore(path, literal: false);
            }
        }

        internal bool CanEdit(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                if (lifetime.Disposed) return false;
                return lifetime.Form.TryOrdinaryRootPath(path.Segments, out string[] ordinary)
                    ? lifetime.FieldValidationQueries.CanEditCore(ordinary, literal: false)
                    : lifetime.FieldValidationQueries.CanEditCore(path.Segments, literal: true);
            }
        }

        internal bool CanMutate(IReadOnlyList<string> path) =>
            !lifetime.Form.ProfileBlocks(DataPath(path)) && (lifetime.Form.SessionPrivacy != DefinitionSessionPrivacy.BrowserNoSecrets ||
            TryMetadataNode(path, out DefinitionFormIndex.Node node, out bool inheritedSecret) &&
                !DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret));

        internal DefinitionNode? GetEditorSchema(IReadOnlyList<string> path)
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return TryMetadataNode(path, out DefinitionFormIndex.Node node, out _) ? node.Schema : null;
            }
        }

        internal DefinitionNodeState? GetEditorState(IReadOnlyList<string> path)
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.Facts.EditorState(path);
            }
        }

        internal string? GetVariantTitle(DefinitionPath path, int index)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _)
                    ? display.VariantTitle(node, index, lifetime.Form.Locale) : null;
            }
        }

        internal DefinitionEditorPresentation? GetEditorPresentation(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _)) return null;
                return display.Create(node, path, lifetime.Index!, lifetime.Form.Locale, lifetime.View.PresentationOptions.NamingMode,
                    lifetime.Form.RequiresMaskingAt(path.Segments, literal: true));
            }
        }

        internal JsonElement? ReadEffectiveValue(IReadOnlyList<string> path, DefinitionValidationResult? validation = null)
        {
            if (lifetime.RootEdits.IsRootLocation(path))
            {
                DefinitionValidationResult resolved = validation ?? DefinitionValidator.Validate(lifetime.Form.Definition, lifetime.Form.Snapshot());
                return resolved.TryGetEffectiveValue(DataPath(path), out JsonElement effective) ? effective : null;
            }
            if (path.Count == 0 || !lifetime.Index!.TryGetFieldPosition(path[0], out int position) ||
                lifetime.Form.Fields[position].HasInputError([path[0]])) return null;
            return (validation ?? lifetime.Form.Facts.Validation).TryGetEffectiveValue(DataPath(path), out JsonElement value)
                ? value : null;
        }

        internal DefinitionPath DataPath(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                // Retirement clears field origins before releasing the immutable index.
                ObjectDisposedException.ThrowIf(lifetime.Index is null, lifetime.Form);
                return lifetime.Index!.DataPath(path);
            }
        }

        internal bool TryMetadata(IReadOnlyList<string> path, out JsonElement metadata, out bool inheritedSecret)
        {
            bool found = TryMetadataNode(path, out DefinitionFormIndex.Node node, out inheritedSecret);
            metadata = found ? node.Metadata : default;
            return found;
        }

        internal bool TryMetadataNode(IReadOnlyList<string> path, out DefinitionFormIndex.Node node,
            out bool inheritedSecret, DefinitionValidationResult? validation = null) =>
            TryMetadataNode(path, out node, out inheritedSecret, out _, validation);

        internal bool TryMetadataNode(IReadOnlyList<string> path, out DefinitionFormIndex.Node node,
            out bool inheritedSecret, out bool inheritedProtected, DefinitionValidationResult? validation = null) =>
            lifetime.Form.EditorMetadata.TryResolve(path, lifetime.RootEdits.IsRootLocation(path) ? EditorCoordinates.Literal : EditorCoordinates.Field,
                validation, out node, out inheritedSecret, out inheritedProtected);

        internal (DefinitionFieldInput Input, DefinitionNode Schema) GetFieldEditor(string fieldId)
        {
            ArgumentNullException.ThrowIfNull(fieldId);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.Index!.FindFieldId(fieldId) is not { } id)
                    throw new ArgumentException(message: "field-invalid", paramName: nameof(fieldId));
                return (lifetime.Form.Fields[lifetime.Index.FieldPositions[id]], lifetime.Index.Roots[id].Schema);
            }
        }

        internal DefinitionNode GetListItemMetadata(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) || node.Item is null)
                    throw new ArgumentException(message: "field-invalid", paramName: nameof(path));
                return node.Item.Schema;
            }
        }

        internal IReadOnlyList<long> GetListRowIdentities(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) ||
                    node.Schema.Type != DefinitionNodeType.Sequence)
                    return Array.Empty<long>();
                if (lifetime.RootEdits.ReadEditorValue(path) is not { ValueKind: JsonValueKind.Array } array)
                    return Array.Empty<long>();
                int count = array.GetArrayLength();
                if (count == 0) return Array.Empty<long>();
                string identity = lifetime.Form.GetEditorIdentity(path);
                var ids = new long[count];
                for (int index = 0; index < count; index++)
                    ids[index] = lifetime.Editing.RowIdentity(identity, count: count, index: index);
                return Array.AsReadOnly(ids);
            }
        }
    }
}
