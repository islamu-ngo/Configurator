namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using System.Text.Json;
using Configurator.Core.Definitions;

public enum DefinitionFieldCorrectionReason { Required, Type, Constraint, Duplicate }
public enum DefinitionFieldBoundKind { Minimum, Maximum, ExclusiveMinimum, ExclusiveMaximum, MinLength, MaxLength, MinItems, MaxItems, MinProperties, MaxProperties }
public sealed record DefinitionFieldBound(DefinitionFieldBoundKind Kind, decimal Value);

/// <summary>Value-free per-field UI stamp used to skip unchanged scalar field re-renders safely.</summary>
public readonly record struct DefinitionScalarFieldStamp
{
    public required bool Exists { get; init; }
    public required bool SupportsSkip { get; init; }
    public required long FieldVersion { get; init; }
    public required long BulkEpoch { get; init; }
    public required string Locale { get; init; }
    public required WorkspaceNamingMode NamingMode { get; init; }
    public required DefinitionSessionPrivacy SessionPrivacy { get; init; }
    public required bool OptionalEditorsExpanded { get; init; }
    public required bool IsVisible { get; init; }
    public required bool HasNodeState { get; init; }
    public required bool NodeActive { get; init; }
    public required bool NodeRequired { get; init; }
    public required bool NodeProvided { get; init; }
    public required bool NodeReady { get; init; }
    public required bool NodeHasError { get; init; }
    public required bool NodeObligation { get; init; }
    public required bool NodeObligationReady { get; init; }
    public required bool NodeMissing { get; init; }
    public required FieldSensitivity NodeSensitivity { get; init; }
    public required DefinitionAnswerOrigin Origin { get; init; }
    public required bool HasInputError { get; init; }
    public required bool IsSecretBlocked { get; init; }
    public required bool ProfileBlocks { get; init; }
    public required bool RequiresMasking { get; init; }
    public required BrowserProfileProjection? BrowserProfile { get; init; }

    public bool ShowsRequiredCorrection { get; internal init; }
    internal int ConstraintFingerprint { get; init; }
}

/// <summary>Value-safe current editor affordances and authored requirements; contains no private coordinates or supplied values.</summary>
public sealed record DefinitionFieldValidation
{
    public required bool CanEdit { get; init; }
    public required bool CanApplySuggestion { get; init; }
    public required bool CanSetNull { get; init; }
    public required bool CanReset { get; init; }
    public required bool CanOmit { get; init; }
    public required bool RequiresMasking { get; init; }
    public required bool HasProtectedDescendants { get; init; }
    public required IReadOnlyList<DefinitionFieldCorrectionReason> Reasons { get; init; }
    public required IReadOnlyList<DefinitionFieldBound> Bounds { get; init; }
    public required IReadOnlyList<JsonElement> AllowedValues { get; init; }

    public IReadOnlyList<DefinitionConstraintNotice> Constraints { get; internal init; } = [];
}

public sealed partial class DefinitionFormModel
{
    public DefinitionFieldValidation GetFieldValidation(IReadOnlyList<string> path) => _lifetime.FieldValidationQueries.GetFieldValidation(path);
    /// <summary>Uses literal configuration coordinates, including the empty root path.</summary>
    public DefinitionFieldValidation GetFieldValidation(DefinitionPath path) => _lifetime.FieldValidationQueries.GetFieldValidation(path);
    internal bool RevealsRequiredCorrection(DefinitionPath path) => _lifetime.FieldValidationQueries.RevealsRequiredCorrection(path);

    private sealed class FieldValidationQueries(FormLifetime lifetime)
    {
        private static readonly (DefinitionFieldBoundKind Kind, string JsonName)[] s_boundKinds =
        [
            (DefinitionFieldBoundKind.Minimum, "minimum"),
            (DefinitionFieldBoundKind.Maximum, "maximum"),
            (DefinitionFieldBoundKind.ExclusiveMinimum, "exclusiveMinimum"),
            (DefinitionFieldBoundKind.ExclusiveMaximum, "exclusiveMaximum"),
            (DefinitionFieldBoundKind.MinLength, "minLength"),
            (DefinitionFieldBoundKind.MaxLength, "maxLength"),
            (DefinitionFieldBoundKind.MinItems, "minItems"),
            (DefinitionFieldBoundKind.MaxItems, "maxItems"),
            (DefinitionFieldBoundKind.MinProperties, "minProperties"),
            (DefinitionFieldBoundKind.MaxProperties, "maxProperties")
        ];

        internal DefinitionFieldValidation GetFieldValidation(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return FieldValidation(path, literal: false);
            }
        }

        internal DefinitionFieldValidation GetFieldValidation(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.TryOrdinaryRootPath(path.Segments, out string[] ordinary)
                    ? FieldValidation(ordinary, literal: false) : FieldValidation(path.Segments, literal: true);
            }
        }

        internal bool CanEditCore(IReadOnlyList<string> path, bool literal)
        {
            bool found = literal
                ? lifetime.Form.TryRootMetadata(path, out DefinitionFormIndex.Node node, out bool inheritedSecret, out _)
                : lifetime.Form.TryMetadataNode(path, out node, out inheritedSecret, out _);
            if (!found) return false;
            DefinitionPath dataPath = literal ? DefinitionPath.FromSegments(path) : lifetime.Form.DataPath(path);
            DefinitionNodeState? state = lifetime.Form.Facts.EditorState(dataPath);
            return ComputeEditAccess(path, literal, node, dataPath, state, inheritedSecret, out _, out _);
        }

        private bool ComputeEditAccess(
            IReadOnlyList<string> path,
            bool literal,
            DefinitionFormIndex.Node node,
            DefinitionPath dataPath,
            DefinitionNodeState? state,
            bool inheritedSecret,
            out bool editable,
            out bool writable)
        {
            bool configurationRoot = literal && path.Count == 0;
            editable = configurationRoot || lifetime.RootEdits.IsEditorActive(dataPath);
            writable = (configurationRoot || state is not null || editable) &&
                (!lifetime.Form.Definition.Configuration.Keywords.TryGetProperty("readOnly", out JsonElement rootReadOnly) ||
                    !rootReadOnly.GetBoolean());
            ApplyAncestorAccess(path, literal, ref editable, ref writable);
            writable &= lifetime.Form.SessionPrivacy != DefinitionSessionPrivacy.BrowserNoSecrets ||
                !DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret);
            writable &= !lifetime.Form.ProfileBlocks(dataPath);
            editable &= writable;
            return editable;
        }

        private void ApplyAncestorAccess(IReadOnlyList<string> path, bool literal, ref bool editable, ref bool writable)
        {
            for (int length = literal ? 0 : 1; length <= path.Count; length++)
            {
                IReadOnlyList<string> prefix = AccessPrefix(path, length, literal);
                bool hasOwner = literal ? lifetime.Form.TryRootMetadata(prefix, out var owner, out _)
                    : lifetime.Form.TryMetadataNode(prefix, out owner, out _);
                if (!hasOwner) { editable = false; continue; }
                writable &= !owner.Metadata.TryGetProperty("readOnly", out JsonElement readOnly) || !readOnly.GetBoolean();
            }
        }

        private IReadOnlyList<string> AccessPrefix(IReadOnlyList<string> path, int length, bool literal)
        {
            if (length == path.Count) return path;
            if (length == 0) return Array.Empty<string>();
            if (length == 1 && !literal) return lifetime.Index!.RootPath(path[0]);
            var slice = new string[length];
            for (int i = 0; i < length; i++) slice[i] = path[i];
            return slice;
        }

        private DefinitionFieldValidation FieldValidation(IReadOnlyList<string> path, bool literal)
        {
            bool found = literal
                ? lifetime.Form.TryRootMetadata(path, out DefinitionFormIndex.Node node, out bool inheritedSecret, out bool inheritedProtected)
                : lifetime.Form.TryMetadataNode(path, out node, out inheritedSecret, out inheritedProtected);
            if (!found)
            {
                return new()
                {
                    CanEdit = false,
                    CanApplySuggestion = false,
                    CanSetNull = false,
                    CanReset = false,
                    CanOmit = false,
                    RequiresMasking = true,
                    HasProtectedDescendants = true,
                    Reasons = [],
                    Bounds = [],
                    AllowedValues = []
                };
            }
            DefinitionPath dataPath = literal ? DefinitionPath.FromSegments(path) : lifetime.Form.DataPath(path);
            DefinitionNodeState? state = lifetime.Form.Facts.EditorState(dataPath);
            // Masking follows declared sensitivity: a non-public declaration on the value or anything above it, or a
            // protected descendant inside the value's own whole representation. Public siblings stay readable.
            bool masking = inheritedProtected || node.IsProtected || state is { Sensitivity: not FieldSensitivity.Public };
            ComputeEditAccess(path, literal, node, dataPath, state, inheritedSecret, out bool editable, out bool writable);
            IReadOnlyList<DefinitionFieldCorrectionReason> reasons = EditorCorrectionReasons(path, literal, dataPath, state);
            return ProjectValidation(node, dataPath, reasons, masking: masking, editable: editable, writable: writable);
        }

        private ReadOnlyCollection<DefinitionFieldCorrectionReason> EditorCorrectionReasons(
            IReadOnlyList<string> path, bool literal, DefinitionPath dataPath, DefinitionNodeState? state)
        {
            var reasons = new List<DefinitionFieldCorrectionReason>();
            bool revealRequired = RevealsRequiredCorrection(dataPath);
            if (revealRequired && state is { IsActive: true, IsRequired: true, IsMissing: true })
                reasons.Add(DefinitionFieldCorrectionReason.Required);
            if (HasEditorTypeError(path, literal) && state is not { IsActive: false })
                reasons.Add(DefinitionFieldCorrectionReason.Type);
            reasons.AddRange(lifetime.Form.Facts.CorrectionReasons(dataPath).Where(reason =>
                revealRequired || reason != DefinitionFieldCorrectionReason.Required));
            if (reasons.Count == 0 && HasUndescribedError(state, revealRequired))
                reasons.Add(DefinitionFieldCorrectionReason.Constraint);
            return reasons.Count == 0 ? [] : Array.AsReadOnly(reasons.Distinct().ToArray());
        }

        private static bool HasUndescribedError(DefinitionNodeState? state, bool revealRequired) =>
            state is { HasError: true } && (revealRequired || !state.IsMissing);

        private bool HasEditorTypeError(IReadOnlyList<string> path, bool literal) =>
            literal ? lifetime.Editing.RootInput.InvalidPaths.Any(invalid => invalid.SequenceEqual(path)) : lifetime.Form.HasInputError(path);

        private static ReadOnlyCollection<DefinitionFieldBound> FieldBounds(DefinitionNode schema)
        {
            var bounds = new List<DefinitionFieldBound>();
            foreach (var (kind, jsonName) in s_boundKinds)
            {
                if (schema.Keywords.TryGetProperty(jsonName, out JsonElement value) && value.TryGetDecimal(out decimal bound))
                    bounds.Add(new(kind, bound));
            }
            return bounds.Count == 0 ? [] : bounds.AsReadOnly();
        }

        private static bool SuggestionAvailable(DefinitionNode schema, bool masking) =>
            // Dynamic eligibility and values are resolved only during explicit review/adoption, never while rendering.
            schema.PresentationMetadata.SuggestedSource is not null
            || !masking && schema.Keywords.TryGetProperty("x-configurator", out var extension)
                && extension.TryGetProperty("suggestedValue", out _);

        private DefinitionFieldValidation ProjectValidation(DefinitionFormIndex.Node node, DefinitionPath dataPath,
            IReadOnlyList<DefinitionFieldCorrectionReason> reasons, bool masking, bool editable, bool writable)
        {
            DefinitionNode schema = node.Schema;
            IReadOnlyList<DefinitionFieldBound> bounds = FieldBounds(schema);
            IReadOnlyList<JsonElement> allowed = !masking && schema.Keywords.TryGetProperty("enum", out var values)
                ? Array.AsReadOnly(values.EnumerateArray().Select(value => value.Clone()).ToArray()) : [];
            // Reset removes an override/omission; it never supplies an inactive value or seeds an absent container.
            bool arrayItem = node.Parent is { Schema.Type: DefinitionNodeType.Sequence };
            return new()
            {
                CanEdit = editable,
                CanApplySuggestion = editable && SuggestionAvailable(schema, masking),
                CanSetNull = editable && schema.IsNullable,
                CanReset = writable && !arrayItem,
                CanOmit = editable && dataPath.Segments.Count > 0 && !arrayItem,
                RequiresMasking = masking,
                HasProtectedDescendants = masking,
                Reasons = reasons,
                Bounds = bounds,
                AllowedValues = allowed,
                Constraints = lifetime.Form.LocalizeConstraints(lifetime.Form.Facts.FieldConstraints(dataPath))
            };
        }

        internal bool RevealsRequiredCorrection(DefinitionPath path) =>
            lifetime.Editing.ExplicitCheck || lifetime.Editing.Touched.Contains(path) || !IsConditionalField(path);

        private bool IsConditionalField(DefinitionPath path)
        {
            for (int count = path.Segments.Count; count > 0; count--)
            {
                if (!lifetime.Form.TryRootMetadata(path.Segments.Take(count).ToArray(), out DefinitionFormIndex.Node node, out _)) continue;
                if (node.Schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
                    && (metadata.TryGetProperty("requiredWhen", out _) || metadata.TryGetProperty("applicableWhen", out _)))
                    return true;
            }
            return false;
        }
    }
}
