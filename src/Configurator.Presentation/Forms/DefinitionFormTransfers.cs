namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation.Commands;

public sealed partial class DefinitionFormModel
{
    public DefinitionTransitionTransferPlan ReviewOutputTransition(string targetOption) => _lifetime.TransferCommands.ReviewOutputTransition(targetOption);
    public DefinitionTransitionTransferPlan ReviewSuggestion(DefinitionPath target) => _lifetime.TransferCommands.ReviewSuggestion(target);

    /// <summary>Reads only an unmasked source for the exact current review, without retaining it in the descriptor.</summary>
    public JsonElement? ReadTransferPreview(DefinitionTransitionTransferPlan review, int candidateId) =>
        _lifetime.TransferCommands.ReadTransferPreview(review, candidateId);

    /// <summary>Stages all selected leaves and the selector, then adopts once with one revision and undo entry.</summary>
    public DefinitionTransferResult ApplyTransfer(DefinitionTransitionTransferPlan review, IEnumerable<int> candidateIds) =>
        _lifetime.TransferCommands.ApplyTransfer(review, candidateIds);

    private sealed class TransferCommands(FormLifetime lifetime)
    {
        private readonly object _transferReviewOwner = new();
        private long _transferReviewGeneration;
        private DefinitionTransitionTransferPlan? _transferReview;

        internal DefinitionTransitionTransferPlan ReviewOutputTransition(string targetOption)
        {
            ArgumentNullException.ThrowIfNull(targetOption);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (lifetime.Form.Definition.Presentation?.OutputSelector is not { } selector
                || !selector.Options.Any(option => option.Value == targetOption))
                throw new ArgumentException(message: "transfer-option-invalid", paramName: nameof(targetOption));
            return CaptureTransferReview(targetOption, null);
        }

        internal DefinitionTransitionTransferPlan ReviewSuggestion(DefinitionPath target)
        {
            ArgumentNullException.ThrowIfNull(target);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            return CaptureTransferReview(null, target);
        }

        private DefinitionTransitionTransferPlan CaptureTransferReview(string? targetOption, DefinitionPath? inlineTarget)
        {
            RetireTransferReviews();
            AnswerSnapshot original = lifetime.Form.Snapshot();
            DefinitionValidationResult live = lifetime.Form.Validate();
            var candidates = new List<DefinitionTransferCandidate>();
            var staging = new DefinitionTransferStaging(lifetime.Form, original, live, targetOption);
            var pending = new Stack<(DefinitionNode Node, DefinitionPath Path)>();
            pending.Push((lifetime.Form.Definition.Configuration, DefinitionPath.FromSegments([])));
            while (pending.TryPop(out var current))
            {
                if (current.Node.PresentationMetadata.SuggestedSource is { } suggestion
                    && (inlineTarget is null || inlineTarget == current.Path)
                    && staging.TryTransferValue(current.Path, out _, out bool masking))
                {
                    DefinitionPath? source = suggestion.RetainedLocation;
                    bool provided = DefinitionDocumentEditing.TryRead(original.Values, current.Path, out _)
                        || original.Omitted.Any(omission => omission.IsPrefixOf(current.Path))
                        || staging.HasTransferDraft(current.Path);
                    candidates.Add(new()
                    {
                        Id = candidates.Count,
                        Source = source,
                        Target = current.Path,
                        SourceTitle = source is null
                            ? string.Join(", ", suggestion.Expression!.References.Select(TransferTitle))
                            : TransferTitle(source),
                        TargetTitle = TransferTitle(current.Path),
                        RequiresMasking = masking,
                        DestinationProvided = provided,
                        SelectedByDefault = !provided
                    });
                }
                foreach (string name in current.Node.OrderedPropertyNames.Reverse())
                    pending.Push((current.Node.Properties[name], DefinitionPath.FromSegments([.. current.Path.Segments, name])));
            }
            return _transferReview = new(_transferReviewOwner, generation: _transferReviewGeneration,
                inputRevision: lifetime.Form.InputRevision, targetOption, candidates);
        }

        internal JsonElement? ReadTransferPreview(DefinitionTransitionTransferPlan review, int candidateId)
        {
            ArgumentNullException.ThrowIfNull(review);
            lock (lifetime.Gate)
            {
                if (!TransferReviewIsCurrent(review)) return null;
                DefinitionTransferCandidate? candidate = review.Candidates.FirstOrDefault(item => item.Id == candidateId);
                if (candidate is null || candidate.RequiresMasking) return null;
                var staging = new DefinitionTransferStaging(lifetime.Form, lifetime.Form.Snapshot(), lifetime.Form.Validate(), review.TargetOption);
                return staging.TryTransferValue(candidate.Target, out JsonElement value, out bool masking) && !masking
                    ? value.Clone() : null;
            }
        }

        internal DefinitionTransferResult ApplyTransfer(DefinitionTransitionTransferPlan review, IEnumerable<int> candidateIds)
        {
            ArgumentNullException.ThrowIfNull(review);
            ArgumentNullException.ThrowIfNull(candidateIds);
            bool committed = false;
            long acceptedRevision = review.InputRevision;
            DefinitionAcceptedEditingState? replacement = null;
            try
            {
                using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionTransfer", locale: lifetime.Form.Locale));
                var changed = new List<DefinitionPath>();
                DefinitionTransferResult? failure = PrepareTransfer(review, candidateIds, changed, out AnswerSnapshot? accepted);
                if (failure is not null) return failure;

                replacement = lifetime.Editing.Capture();
                var changedFields = new HashSet<int>();
                if (!TryReplaceTransferInputs(replacement, accepted!, changed, changedFields))
                    return RejectTransfer("answer-budget-exceeded");

                DefinitionFieldState[] retired = changedFields.Select(lifetime.Editing.Input).ToArray();
                acceptedRevision = checked(lifetime.Form.InputRevision + 1);
                RetireTransferReviews();
                lifetime.Editing.Adopt(replacement);
                replacement = null;
                committed = true;
                foreach (DefinitionFieldState previous in retired) previous.Retire();
                lifetime.PublishInput();
                foreach (int position in changedFields) lifetime.Form.Fields[position].NotifyDocumentChanged();
                return new(Succeeded: true, "transfer-applied", acceptedRevision);
            }
            catch (Exception exception) when (committed && Configurator.Core.ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Report observer failure without undoing the already committed transfer revision.
                // Notification failures and reentrant edits cannot roll back the already accepted state.
                return new(Succeeded: true, "transfer-applied", acceptedRevision) { ObserverFailed = true };
            }
            catch (DefinitionException)
            {
                using var mutation = lifetime.Form.BeginMutation();
                if (ReferenceEquals(objA: _transferReview, objB: review)) RetireTransferReviews();
                return new(Succeeded: false, "transfer-invalid-value", lifetime.Form.InputRevision);
            }
            catch (InvalidOperationException exception) when (exception.Message == "document-container-conflict")
            {
                using var mutation = lifetime.Form.BeginMutation();
                if (ReferenceEquals(objA: _transferReview, objB: review)) RetireTransferReviews();
                return new(Succeeded: false, "transfer-container-conflict", lifetime.Form.InputRevision);
            }
            finally { replacement?.Retire(); }
        }

        private DefinitionTransferResult? PrepareTransfer(
            DefinitionTransitionTransferPlan review,
            IEnumerable<int> candidateIds,
            List<DefinitionPath> changed,
            out AnswerSnapshot? accepted)
        {
            accepted = null;
            if (!TransferReviewIsCurrent(review)) return new(Succeeded: false, "transfer-stale", lifetime.Form.InputRevision);
            int[] selected = candidateIds.Take(review.Candidates.Count + 1).ToArray();
            if (selected.Length != selected.Distinct().Count()
                || selected.Any(id => !review.Candidates.Any(candidate => candidate.Id == id)))
                return RejectTransfer("transfer-invalid-selection");
            if (selected.Length == 0 && review.TargetOption is null)
                return new(Succeeded: false, "transfer-no-selection", lifetime.Form.InputRevision);

            var staging = new DefinitionTransferStaging(lifetime.Form, lifetime.Form.Snapshot(), lifetime.Form.Validate(), review.TargetOption);
            string? error = staging.StageSelection(review, selected, changed, out accepted);
            return error is null ? null : RejectTransfer(error);
        }

        private DefinitionTransferResult RejectTransfer(string code)
        {
            RetireTransferReviews();
            return new(Succeeded: false, code, lifetime.Form.InputRevision);
        }

        private bool TryReplaceTransferInputs(
            DefinitionAcceptedEditingState replacement,
            AnswerSnapshot accepted,
            List<DefinitionPath> changed,
            HashSet<int> changedFields)
        {
            replacement.Root.Clear();
            foreach ((string name, JsonElement value) in accepted.Values) replacement.Root.Add(name, value);
            replacement.Omitted.Clear();
            replacement.Omitted.UnionWith(accepted.Omitted);
            foreach (DefinitionPath path in changed)
            {
                if (!lifetime.Form.TryOrdinaryRootPath(path.Segments, out string[] ordinary) ||
                    !lifetime.Index!.TryGetFieldPosition(ordinary[0], out int position))
                    throw new InvalidOperationException("transfer-field-invalid");
                changedFields.Add(position);
                DefinitionFieldState input = replacement.Inputs[position];
                MarkTransferExplicit(input, ordinary);
                if (ordinary.Length == 1)
                {
                    input.InputDiagnosticCode = null;
                    input.Origin = DefinitionAnswerOrigin.Explicit;
                }
                input.Text = input.Value is { } supplied ? DefinitionDocumentEditing.Display(supplied) : string.Empty;
                if (input.Text.Length > 65_536) return false;
                MarkTransferExplicit(replacement.RootInput, path.Segments.ToArray());
            }
            return true;
        }

        private static void MarkTransferExplicit(DefinitionFieldState input, string[] path)
        {
            input.DraftTexts.RemoveAll(draft => Replaced(draft.Path));
            input.InvalidPaths.RemoveAll(Replaced);
            input.Origins.RemoveAll(origin => Replaced(origin.Path));
            input.Origins.Add((path, DefinitionAnswerOrigin.Explicit));

            bool Replaced(string[] candidate) => candidate.Take(path.Length).SequenceEqual(path, StringComparer.Ordinal);
        }

        internal void RetireTransferReviews()
        {
            _transferReview = null;
            _transferReviewGeneration = checked(_transferReviewGeneration + 1);
        }

        private bool TransferReviewIsCurrent(DefinitionTransitionTransferPlan review) =>
            !lifetime.Disposed && ReferenceEquals(objA: review, objB: _transferReview)
            && ReferenceEquals(objA: review.Owner, objB: _transferReviewOwner)
            && review.Generation == _transferReviewGeneration && review.InputRevision == lifetime.Form.InputRevision;

        private string TransferTitle(DefinitionPath path)
        {
            DefinitionTransferStaging.TryTransferMetadata(lifetime.Form.Definition, path, out DefinitionNode node, out _, out _);
            string? title = node.Keywords.TryGetProperty("title", out JsonElement authored) ? authored.GetString() : null;
            string schemaPath = "/configuration" + string.Concat(path.Segments.Select(segment => "/properties/"
                + segment.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal)));
            return lifetime.Localization.Text(locale: lifetime.Form.Locale, schemaPath: schemaPath + "/title",
                baseText: DefinitionDisplayText.Resolve(explicitText: title, identifier: path.Segments[^1]))!;
        }
    }
}
