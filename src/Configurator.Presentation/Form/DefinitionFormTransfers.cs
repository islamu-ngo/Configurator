namespace Configurator.Presentation;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

public sealed partial class DefinitionFormModel
{
    private readonly object _transferReviewOwner = new();
    private long _transferReviewGeneration;
    private DefinitionTransitionTransferPlan? _transferReview;

    public DefinitionTransitionTransferPlan ReviewOutputTransition(string targetOption)
    {
        ArgumentNullException.ThrowIfNull(targetOption);
        using var mutation = BeginMutation();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Definition.Presentation?.OutputSelector is not { } selector
            || !selector.Options.Any(option => option.Value == targetOption))
            throw new ArgumentException(message: "transfer-option-invalid", paramName: nameof(targetOption));
        return CaptureTransferReview(targetOption, null);
    }

    public DefinitionTransitionTransferPlan ReviewSuggestion(DefinitionPath target)
    {
        ArgumentNullException.ThrowIfNull(target);
        using var mutation = BeginMutation();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return CaptureTransferReview(null, target);
    }

    private DefinitionTransitionTransferPlan CaptureTransferReview(string? targetOption, DefinitionPath? inlineTarget)
    {
        RetireTransferReviews();
        AnswerSnapshot original = Snapshot();
        DefinitionValidationResult live = Validate();
        var candidates = new List<DefinitionTransferCandidate>();
        var budget = new DefinitionExpressionBudget();
        var pending = new Stack<(DefinitionNode Node, DefinitionPath Path)>();
        pending.Push((Definition.Configuration, DefinitionPath.FromSegments([])));
        while (pending.TryPop(out var current))
        {
            if (current.Node.PresentationMetadata.SuggestedSource is { } suggestion
                && (inlineTarget is null || inlineTarget == current.Path)
                && TryTransferValue(current.Path, targetOption, original, live, budget, out _, out bool masking))
            {
                DefinitionPath? source = suggestion.RetainedLocation;
                bool provided = DefinitionDocumentEditing.TryRead(original.Values, current.Path, out _)
                    || original.Omitted.Any(omission => DefinitionDocumentEditing.Prefix(prefix: omission, path: current.Path))
                    || HasTransferDraft(current.Path);
                candidates.Add(new(candidates.Count, Source: source, Target: current.Path,
                    SourceTitle: source is null ? string.Join(", ", suggestion.Expression!.References.Select(TransferTitle)) : TransferTitle(source),
                    TargetTitle: TransferTitle(current.Path), RequiresMasking: masking, DestinationProvided: provided, SelectedByDefault: !provided));
            }
            foreach (string name in current.Node.OrderedPropertyNames.Reverse())
                pending.Push((current.Node.Properties[name], DefinitionPath.FromSegments([.. current.Path.Segments, name])));
        }
        return _transferReview = new(_transferReviewOwner, generation: _transferReviewGeneration,
            inputRevision: InputRevision, targetOption, candidates);
    }

    /// <summary>Reads only an unmasked source for the exact current review, without retaining it in the descriptor.</summary>
    public JsonElement? ReadTransferPreview(DefinitionTransitionTransferPlan review, int candidateId)
    {
        ArgumentNullException.ThrowIfNull(review);
        lock (_gate)
        {
            if (!TransferReviewIsCurrent(review)) return null;
            DefinitionTransferCandidate? candidate = review.Candidates.FirstOrDefault(item => item.Id == candidateId);
            if (candidate is null || candidate.RequiresMasking) return null;
            return TryTransferValue(candidate.Target, review.TargetOption, Snapshot(), Validate(), new(),
                out JsonElement value, out bool masking) && !masking ? value.Clone() : null;
        }
    }

    /// <summary>Stages all selected leaves and the selector, then adopts once with one revision and undo entry.</summary>
    public DefinitionTransferResult ApplyTransfer(DefinitionTransitionTransferPlan review, IEnumerable<int> candidateIds)
    {
        ArgumentNullException.ThrowIfNull(review);
        ArgumentNullException.ThrowIfNull(candidateIds);
        bool committed = false;
        long acceptedRevision = review.InputRevision;
        DefinitionAcceptedEditingState? replacement = null;
        try
        {
            using var mutation = BeginMutation(PresentationStrings.Get(key: "UndoActionTransfer", locale: Locale));
            if (!TransferReviewIsCurrent(review)) return new(Succeeded: false, "transfer-stale", InputRevision);
            int[] selected = candidateIds.Take(review.Candidates.Count + 1).ToArray();
            if (selected.Length != selected.Distinct().Count()
                || selected.Any(id => !review.Candidates.Any(candidate => candidate.Id == id)))
            {
                RetireTransferReviews();
                return new(Succeeded: false, "transfer-invalid-selection", InputRevision);
            }
            if (selected.Length == 0 && review.TargetOption is null)
                return new(Succeeded: false, "transfer-no-selection", InputRevision);

            AnswerSnapshot original = Snapshot();
            DefinitionValidationResult live = Validate();
            JsonObject staged = JsonSerializer.SerializeToNode(original.Values)!.AsObject();
            var omitted = original.Omitted.ToHashSet();
            StageTransferSelector(staged, omitted, review.TargetOption);
            var changed = new List<DefinitionPath>();
            if (review.TargetOption is not null) changed.Add(Definition.Presentation!.OutputSelector!.Location);
            var transfers = new List<(DefinitionTransferCandidate Candidate, JsonElement Value)>();
            var budget = new DefinitionExpressionBudget();
            foreach (int id in selected)
            {
                DefinitionTransferCandidate candidate = review.Candidates.Single(item => item.Id == id);
                if (!TryTransferValue(candidate.Target, review.TargetOption, original, live, budget, out JsonElement value, out _))
                {
                    RetireTransferReviews();
                    return new(Succeeded: false, "transfer-unavailable", InputRevision);
                }
                // A leaf overwrite may replace that leaf's draft, but cannot discard an ancestor's unrelated edits.
                for (int length = 0; length < candidate.Target.Segments.Count; length++)
                    if (HasInputError(DefinitionPath.FromSegments(candidate.Target.Segments.Take(length))))
                    {
                        RetireTransferReviews();
                        return new(Succeeded: false, "transfer-draft-conflict", InputRevision);
                    }
                DefinitionDocumentEditing.Set(staged, candidate.Target, value);
                omitted.RemoveWhere(omission => DefinitionDocumentEditing.Overlaps(left: omission, right: candidate.Target));
                transfers.Add((candidate, value));
                changed.Add(candidate.Target);
            }
            var accepted = new AnswerSnapshot(InputRevision, DefinitionDocumentEditing.Values(staged), omitted);
            DefinitionValidationResult validation = DefinitionValidator.Validate(Definition, accepted);
            foreach (var transfer in transfers)
                if (validation.ConfigurationContext is { } context && !context.RelevantLocations.Contains(transfer.Candidate.Target)
                    || !validation.TryGetEffectiveValue(transfer.Candidate.Target, out JsonElement effective)
                    || !JsonElement.DeepEquals(element1: effective, element2: transfer.Value))
                {
                    RetireTransferReviews();
                    return new(Succeeded: false, "transfer-inactive", InputRevision);
                }

            replacement = _editing.Capture();
            replacement.Root.Clear();
            foreach ((string name, JsonElement value) in accepted.Values) replacement.Root.Add(name, value);
            replacement.Omitted.Clear();
            replacement.Omitted.UnionWith(accepted.Omitted);
            var changedFields = new HashSet<int>();
            foreach (DefinitionPath path in changed)
            {
                int position = Fields.ToList().FindIndex(field => field.Definition.Name == path.Segments[0]);
                if (position < 0) throw new InvalidOperationException("transfer-field-invalid");
                changedFields.Add(position);
                DefinitionFieldState input = replacement.Inputs[position];
                string[] ordinary = [Fields[position].Definition.Id, .. path.Segments.Skip(1)];
                input.DraftTexts.RemoveAll(draft => HasPrefix(prefix: ordinary, path: draft.Path));
                input.InvalidPaths.RemoveAll(invalid => HasPrefix(prefix: ordinary, path: invalid));
                input.Origins.RemoveAll(origin => HasPrefix(prefix: ordinary, path: origin.Path));
                input.Origins.Add((ordinary, DefinitionAnswerOrigin.Explicit));
                if (ordinary.Length == 1)
                {
                    input.InputDiagnosticCode = null;
                    input.Origin = DefinitionAnswerOrigin.Explicit;
                }
                input.Text = input.Value is { } supplied ? DefinitionDocumentEditing.Display(supplied) : string.Empty;
                if (input.Text.Length > 65_536)
                {
                    RetireTransferReviews();
                    return new(Succeeded: false, "answer-budget-exceeded", InputRevision);
                }
                replacement.RootInput.DraftTexts.RemoveAll(draft => HasPrefix(prefix: path.Segments, path: draft.Path));
                replacement.RootInput.InvalidPaths.RemoveAll(invalid => HasPrefix(prefix: path.Segments, path: invalid));
                replacement.RootInput.Origins.RemoveAll(origin => HasPrefix(prefix: path.Segments, path: origin.Path));
                replacement.RootInput.Origins.Add((path.Segments.ToArray(), DefinitionAnswerOrigin.Explicit));
            }
            DefinitionFieldState[] retired = changedFields.Select(_editing.Input).ToArray();
            acceptedRevision = checked(InputRevision + 1);
            RetireTransferReviews();
            _editing.Adopt(replacement);
            replacement = null;
            committed = true;
            foreach (DefinitionFieldState previous in retired) previous.Retire();
            OnInputChanged();
            foreach (int position in changedFields) Fields[position].NotifyDocumentChanged();
            return new(Succeeded: true, "transfer-applied", acceptedRevision);
        }
        catch (Exception) when (committed)
        {
            // Containment reason: Report observer failure without undoing the already committed transfer revision.
            // Notification failures and reentrant edits cannot roll back the already accepted state.
            return new(Succeeded: true, "transfer-applied", acceptedRevision) { ObserverFailed = true };
        }
        catch (DefinitionException)
        {
            using var mutation = BeginMutation();
            if (ReferenceEquals(objA: _transferReview, objB: review)) RetireTransferReviews();
            return new(Succeeded: false, "transfer-invalid-value", InputRevision);
        }
        catch (InvalidOperationException exception) when (exception.Message == "document-container-conflict")
        {
            using var mutation = BeginMutation();
            if (ReferenceEquals(objA: _transferReview, objB: review)) RetireTransferReviews();
            return new(Succeeded: false, "transfer-container-conflict", InputRevision);
        }
        finally { replacement?.Retire(); }

        static bool HasPrefix(IReadOnlyList<string> prefix, IReadOnlyList<string> path) =>
            path.Take(prefix.Count).SequenceEqual(prefix, StringComparer.Ordinal);
    }

    private void RetireTransferReviews()
    {
        _transferReview = null;
        _transferReviewGeneration = checked(_transferReviewGeneration + 1);
    }

    private bool TransferReviewIsCurrent(DefinitionTransitionTransferPlan review) =>
        !_disposed && ReferenceEquals(objA: review, objB: _transferReview)
        && ReferenceEquals(objA: review.Owner, objB: _transferReviewOwner)
        && review.Generation == _transferReviewGeneration && review.InputRevision == InputRevision;

    private bool TryTransferValue(DefinitionPath target, string? targetOption, AnswerSnapshot original,
        DefinitionValidationResult live, DefinitionExpressionBudget budget, out JsonElement value, out bool masking)
    {
        value = default;
        masking = true;
        if (!TryTransferMetadata(target, out DefinitionNode destination, out FieldSensitivity destinationSensitivity, out bool readOnly)
            || destination.PresentationMetadata.SuggestedSource is not { } suggestion || readOnly
            || SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets && destinationSensitivity == FieldSensitivity.Secret)
            return false;
        // Admission joins all guard, operand and ancestor floors into the target before any private read.
        if (suggestion.EvaluateEligibility(live, original) != true) return false;
        var inputs = new Dictionary<DefinitionPath, JsonElement>();
        foreach (var path in suggestion.Expression?.References ?? [suggestion.Location])
        {
            if (!TryTransferMetadata(path, out DefinitionNode source, out _, out _) || HasTransferDraft(path)
                || original.Omitted.Any(omission => DefinitionDocumentEditing.Prefix(prefix: omission, path: path))
                || !DefinitionDocumentEditing.TryRead(original.Values, path, out JsonElement operand)
                || !DefinitionValidator.ValueValid(source, operand)) return false;
            inputs.Add(path, operand);
        }
        JsonElement supplied;
        try
        {
            supplied = suggestion.Expression is { } expr
                ? JsonSerializer.SerializeToElement(expr.Evaluate(path => inputs[path], budget))
                : inputs[suggestion.Location];
        }
        catch (DefinitionException) { return false; }
        if (supplied.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(supplied.GetString())
            || !DefinitionValidator.ValueValid(destination, supplied))
            return false;
        masking = destinationSensitivity != FieldSensitivity.Public;
        try
        {
            JsonObject probe = JsonSerializer.SerializeToNode(original.Values)!.AsObject();
            var omitted = original.Omitted.ToHashSet();
            StageTransferSelector(probe, omitted, targetOption);
            DefinitionDocumentEditing.Set(probe, target, supplied);
            omitted.RemoveWhere(omission => DefinitionDocumentEditing.Overlaps(left: omission, right: target));
            var snapshot = new AnswerSnapshot(InputRevision, DefinitionDocumentEditing.Values(probe), omitted);
            DefinitionValidationResult validation = DefinitionValidator.Validate(Definition, snapshot);
            if (validation.ConfigurationContext is { } context && !context.RelevantLocations.Contains(target)
                || !validation.TryGetEffectiveValue(target, out JsonElement effective) || !JsonElement.DeepEquals(element1: effective, element2: supplied))
                return false;
        }
        catch (DefinitionException) { return false; }
        catch (InvalidOperationException exception) when (exception.Message == "document-container-conflict") { return false; }
        value = supplied;
        return true;
    }

    private void StageTransferSelector(JsonObject values, HashSet<DefinitionPath> omitted, string? targetOption)
    {
        if (targetOption is null) return;
        DefinitionPath selector = Definition.Presentation!.OutputSelector!.Location;
        DefinitionDocumentEditing.Set(values, selector, JsonSerializer.SerializeToElement(targetOption));
        omitted.RemoveWhere(omission => DefinitionDocumentEditing.Overlaps(left: omission, right: selector));
    }

    private bool HasTransferDraft(DefinitionPath path)
    {
        for (int length = 0; length <= path.Segments.Count; length++)
            if (HasInputError(DefinitionPath.FromSegments(path.Segments.Take(length)))) return true;
        return false;
    }

    private bool TryTransferMetadata(DefinitionPath path, out DefinitionNode node,
        out FieldSensitivity sensitivity, out bool readOnly)
    {
        node = Definition.Configuration;
        sensitivity = DefinitionSensitivityPolicy.SensitivityOf(node);
        readOnly = node.Keywords.TryGetProperty("readOnly", out JsonElement rootReadOnly) && rootReadOnly.GetBoolean();
        foreach (string segment in path.Segments)
        {
            if (node.Type != DefinitionNodeType.Mapping || node.Variants.Count != 0
                || !node.Properties.TryGetValue(segment, out DefinitionNode? child)) return false;
            node = child;
            sensitivity = (FieldSensitivity)Math.Max(val1: (int)sensitivity, val2: (int)DefinitionSensitivityPolicy.SensitivityOf(node));
            readOnly |= node.Keywords.TryGetProperty("readOnly", out JsonElement flag) && flag.GetBoolean();
        }
        return node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
    }

    private string TransferTitle(DefinitionPath path)
    {
        TryTransferMetadata(path, out DefinitionNode node, out _, out _);
        string? title = node.Keywords.TryGetProperty("title", out JsonElement authored) ? authored.GetString() : null;
        string schemaPath = "/configuration" + string.Concat(path.Segments.Select(segment => "/properties/"
            + segment.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal)));
        return _localization.Text(locale: Locale, schemaPath: schemaPath + "/title",
            baseText: DefinitionDisplayText.Resolve(explicitText: title, identifier: path.Segments[^1]))!;
    }
}
