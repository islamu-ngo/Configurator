namespace Configurator.Presentation;

using Configurator.Core.Definitions;
using Configurator.Presentation.Queries;

/// <summary>Coordinates projection reuse, correction disclosure and scalar rendering under the form gate.</summary>
internal sealed class DefinitionFormRendering(DefinitionFormModel form, DefinitionEditingState editing, DefinitionViewState view)
{
    private DefinitionScalarEpochs? _epochs;
    private DefinitionEditorVisibility? _visibility;
    private bool _promotionPending;
    private long _bulkStateEpoch;
    private long _stampEpoch;

    internal long StampEpoch => Volatile.Read(ref _stampEpoch);
    internal void AdvanceStamp() => Interlocked.Increment(ref _stampEpoch);
    internal void InvalidateBulkState() => ++_bulkStateEpoch;

    internal DefinitionEditorVisibility Visibility(DefinitionFormIndex index) => _visibility ??= new(form, index, view);

    internal DefinitionScalarEpochs Epochs(DefinitionFormIndex index)
    {
        _epochs ??= new(index, editing, view, form.Sections);
        _epochs.Reconcile(form);
        return _epochs;
    }

    internal void InvalidatePresentation()
    {
        _epochs?.InvalidatePresentation();
        AdvanceStamp();
    }

    internal DefinitionFormProjection? Current { get; private set; }

    internal DefinitionFormProjection Projection()
    {
        if (Current is not null) return Current;
        view.ReconcileReviews(form.Facts);
        return Current = DefinitionProjectionQueries.Create(form);
    }

    internal void Invalidate(DefinitionFormProjection? replacement = null)
    {
        Current = replacement;
        _promotionPending = true;
    }

    internal void Reconcile()
    {
        if (!_promotionPending) return;
        _promotionPending = false;
        DefinitionFormFacts facts = form.Facts;
        foreach (DefinitionPath path in facts.PromotionPaths)
            if (form.TryEditorMetadata(path, out _, out _)) view.PromotedPaths.Add(form.GetEditorIdentity(path));
        if (view.ReconcileReviews(facts)) Current = null;
    }

    internal void Retire()
    {
        _epochs = null;
        _visibility = null;
        Current = null;
        _promotionPending = false;
    }

    internal DefinitionScalarFieldStamp Capture(DefinitionFormIndex index, IReadOnlyList<string> path, bool inheritedSecret)
    {
        if (path.Count == 0 || !index.TryGetFieldPosition(path[0], out int position))
            return default;
        if (!form.TryMetadataNode(path, out DefinitionFormIndex.Node node, out bool inheritedMetaSecret, out bool inheritedProtected))
            return default;
        DefinitionFormFacts facts = form.Facts;
        DefinitionPath dataPath = form.DataPath(path);
        DefinitionFieldInput fieldInput = editing.Fields[position];
        DefinitionNodeState? nodeState = facts.EditorState(dataPath);
        bool isSecret = DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret || inheritedMetaSecret);
        bool masking = inheritedProtected || node.IsProtected || nodeState is { Sensitivity: not FieldSensitivity.Public };
        return ScalarStamp(path, dataPath, node, nodeState, fieldInput, isSecret: isSecret, masking: masking);
    }

    private DefinitionScalarFieldStamp ScalarStamp(IReadOnlyList<string> path, DefinitionPath dataPath,
        DefinitionFormIndex.Node node, DefinitionNodeState? nodeState, DefinitionFieldInput fieldInput,
        bool isSecret, bool masking)
    {
        DefinitionFormFacts facts = form.Facts;
        return new DefinitionScalarFieldStamp
        {
            Exists = true,
            SupportsSkip = !node.HasVariants && facts.Validation.ConfigurationContext is null &&
                node.Schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence),
            FieldVersion = fieldInput.Version,
            BulkEpoch = _bulkStateEpoch,
            Locale = form.Locale,
            NamingMode = form.WorkspaceNamingMode,
            SessionPrivacy = form.SessionPrivacy,
            OptionalEditorsExpanded = form.OptionalEditorsExpanded,
            IsVisible = form.IsEditorVisible(dataPath),
            HasNodeState = nodeState is not null,
            NodeActive = nodeState is { IsActive: true },
            NodeRequired = nodeState is { IsRequired: true },
            NodeProvided = nodeState is { IsProvided: true },
            NodeReady = nodeState is { IsReady: true },
            NodeHasError = nodeState is { HasError: true },
            NodeObligation = nodeState is { IsObligation: true },
            NodeObligationReady = nodeState is { IsObligationReady: true },
            NodeMissing = nodeState is { IsMissing: true },
            NodeSensitivity = nodeState?.Sensitivity ?? FieldSensitivity.Public,
            Origin = form.AnswerOrigin(path, facts.Validation),
            HasInputError = form.HasInputError(path),
            IsSecretBlocked = form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets && isSecret,
            ProfileBlocks = form.ProfileBlocks(dataPath),
            RequiresMasking = masking,
            BrowserProfile = form.BrowserProfile,
            ShowsRequiredCorrection = nodeState is { IsActive: true, IsRequired: true, IsMissing: true }
                && form.RevealsRequiredCorrection(dataPath),
            ConstraintFingerprint = facts.ConstraintFingerprint(dataPath)
        };
    }
}
