namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationConstraints(DefinitionValidationState state)
{
    private readonly List<(DefinitionNode Schema, string FieldId, DefinitionPath Path,
        DefinitionCorrectionLocation Correction)> _constraints = [];

    private readonly record struct ConstraintCandidate
    {
        internal required DefinitionConstraint Constraint { get; init; }
        internal required string FieldId { get; init; }
        internal required DefinitionPath Path { get; init; }
        internal required DefinitionCorrectionLocation Correction { get; init; }
        internal required JsonElement? Item { get; init; }
        internal required DefinitionPath? ItemPath { get; init; }
    }

    internal void Track(DefinitionNode schema, string fieldId, string[] location, DefinitionLocationSegment[] correction)
    {
        if (schema.Constraints.Count != 0)
            _constraints.Add((schema, fieldId, DefinitionPath.FromSegments(location),
                new(state.Answers.InputRevision, correction)));
    }

    internal void Check()
    {
        if (_constraints.Count == 0) return;
        var (unknown, undecided) = SnapshotUncertainty();
        using var candidates = ScanCandidates();
        while (candidates.MoveNext())
        {
            ConstraintCandidate candidate = candidates.Current;
            DefinitionConstraint constraint = candidate.Constraint;
            state.Work?.Validation();
            if (constraint.When is { } guard && EvaluateSettled(guard, candidate) != true) continue;
            if (EvaluateSettled(constraint.Assertion, candidate) != false) continue;
            state.Emit(CreateDiagnostic(candidate));
            MarkFieldError(candidate);
        }

        bool? EvaluateSettled(JsonElement predicate, ConstraintCandidate candidate) =>
            EvaluateCondition(predicate, state.Effective, unknown, candidate.Item, itemLocation: candidate.ItemPath,
                invalidLocations: state.InvalidLocations, unresolvedLocations: undecided,
                deferredLocations: state.DeferredLocations, budget: state.Budget, observations: state.Observations, work: state.Work);
    }

    internal async ValueTask CheckAsync()
    {
        if (_constraints.Count == 0) return;
        var (unknown, undecided) = SnapshotUncertainty();
        using var candidates = ScanCandidates();
        while (candidates.MoveNext())
        {
            ConstraintCandidate candidate = candidates.Current;
            DefinitionConstraint constraint = candidate.Constraint;
            if (state.Work is not null) await state.Work.ValidationAsync().ConfigureAwait(continueOnCapturedContext: false);
            if (state.YieldGate is not null) await state.YieldGate.StepAsync().ConfigureAwait(continueOnCapturedContext: false);
            if (constraint.When is { } guard && await EvaluateSettled(guard, candidate).ConfigureAwait(continueOnCapturedContext: false) != true) continue;
            if (await EvaluateSettled(constraint.Assertion, candidate).ConfigureAwait(continueOnCapturedContext: false) != false) continue;
            await state.EmitAsync(CreateDiagnostic(candidate)).ConfigureAwait(continueOnCapturedContext: false);
            MarkFieldError(candidate);
        }

        ValueTask<bool?> EvaluateSettled(JsonElement predicate, ConstraintCandidate candidate) =>
            EvaluateConditionAsync(predicate, state.Effective, unknown, candidate.Item, itemLocation: candidate.ItemPath,
                observations: state.Observations, work: state.Work, invalidLocations: state.InvalidLocations,
                unresolvedLocations: undecided, deferredLocations: state.DeferredLocations, budget: state.Budget);
    }

    private (HashSet<string> Unknown, HashSet<DefinitionPath> Undecided) SnapshotUncertainty() =>
        (state.CreateUnknownSet(), state.UnresolvedLocations.Concat(state.NestedDeferred).Concat(state.UncertainLocations).ToHashSet());

    private IEnumerator<ConstraintCandidate> ScanCandidates()
    {
        foreach (var (schema, fieldId, path, correction) in _constraints)
        {
            if (path.Segments.Count > 0 && (!TryRead(path, out JsonElement container)
                || container.ValueKind != JsonValueKind.Object)) continue;
            DefinitionPath? itemPath = LastItemPath(path, correction);
            JsonElement? item = itemPath is not null && TryRead(itemPath, out var itemValue) ? itemValue : null;
            foreach (DefinitionConstraint constraint in schema.Constraints)
            {
                state.CancellationToken.ThrowIfCancellationRequested();
                state.Budget.Node(1);
                yield return new ConstraintCandidate
                {
                    Constraint = constraint,
                    FieldId = fieldId,
                    Path = path,
                    Correction = correction,
                    Item = item,
                    ItemPath = itemPath
                };
            }
        }
    }

    private static DefinitionPath? LastItemPath(DefinitionPath path, DefinitionCorrectionLocation correction)
    {
        for (int index = correction.Segments.Count - 1; index >= 0; index--)
            if (correction.Segments[index].Kind is DefinitionLocationSegmentKind.ArrayRow or DefinitionLocationSegmentKind.MapEntry)
                return DefinitionPath.FromSegments(path.Segments.Take(index + 1));
        return null;
    }

    private DefinitionDiagnostic CreateDiagnostic(ConstraintCandidate candidate)
    {
        DefinitionConstraint constraint = candidate.Constraint;
        var targets = new List<DefinitionCorrectionLocation>(constraint.Targets.Count);
        foreach (DefinitionPath target in constraint.Targets)
        {
            DefinitionNode current = state.RootSchema;
            var segments = new List<DefinitionLocationSegment>(target.Segments.Count);
            foreach (string segment in target.Segments)
            {
                if (current.Properties.TryGetValue(segment, out DefinitionNode? child))
                {
                    current = child;
                    segments.Add(DefinitionLocationSegment.Property(segment));
                }
                else if (current.Items is { } row && int.TryParse(segment, NumberStyles.None,
                    CultureInfo.InvariantCulture, out int index) && index < CompositionLimits.DefaultSequenceEntries)
                {
                    current = row;
                    segments.Add(DefinitionLocationSegment.ArrayRow(index));
                }
                else break;
            }
            if (segments.Count == target.Segments.Count) targets.Add(new(state.Answers.InputRevision, segments));
        }
        return new DefinitionDiagnostic(code: DefinitionDiagnosticCodes.ConstraintFailed, fieldId: candidate.FieldId, candidate.Correction)
        {
            ConstraintId = constraint.Id,
            Severity = constraint.Severity,
            Targets = targets.AsReadOnly()
        };
    }

    private void MarkFieldError(ConstraintCandidate candidate)
    {
        if (candidate.Constraint.Severity == DefinitionDiagnosticSeverity.Error && candidate.Path.Segments.Count > 0
            && state.States.TryGetValue(candidate.Path.Segments[0], out FieldState? rootState))
            state.States[candidate.Path.Segments[0]] = new(rootState.Definition, active: rootState.IsActive,
                @required: rootState.IsRequired, provided: rootState.IsProvided, error: true);
    }

    private bool TryRead(DefinitionPath path, out JsonElement value)
    {
        if (!state.Effective.TryGetValue(path.Segments[0], out value)) return false;
        for (int i = 1; i < path.Segments.Count; i++)
        {
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(path.Segments[i], out value)) continue;
            if (value.ValueKind == JsonValueKind.Array && path.TryGetArrayIndex(i, out int index)
                && index < value.GetArrayLength()) { value = value[index]; continue; }
            return false;
        }
        return true;
    }
}
