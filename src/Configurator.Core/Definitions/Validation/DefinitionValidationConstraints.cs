namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationConstraints(DefinitionValidationState state)
{
    private readonly List<(DefinitionNode Schema, string FieldId, DefinitionPath Path,
        DefinitionCorrectionLocation Correction)> _constraints = [];

    internal void Track(DefinitionNode schema, string fieldId, string[] location, DefinitionLocationSegment[] correction)
    {
        if (schema.Constraints.Count != 0)
            _constraints.Add((schema, fieldId, DefinitionPath.FromSegments(location),
                new(state.Answers.InputRevision, correction)));
    }

    internal async ValueTask CheckAsync()
    {
        if (_constraints.Count == 0) return;
        IReadOnlySet<string> unknown = state.CreateUnknownSet();
        IReadOnlySet<DefinitionPath> undecided = state.UnresolvedLocations.Concat(state.NestedDeferred).Concat(state.UncertainLocations).ToHashSet();
        foreach (var (schema, fieldId, path, correction) in _constraints)
        {
            if (path.Segments.Count > 0 && (!TryRead(path, out JsonElement container)
                || container.ValueKind != JsonValueKind.Object)) continue;
            int itemDepth = -1;
            for (int i = 0; i < correction.Segments.Count; i++)
                if (correction.Segments[i].Kind is DefinitionLocationSegmentKind.ArrayRow or DefinitionLocationSegmentKind.MapEntry)
                    itemDepth = i + 1;
            DefinitionPath? itemPath = itemDepth < 0 ? null : DefinitionPath.FromSegments(path.Segments.Take(itemDepth));
            JsonElement? item = itemPath is not null && TryRead(itemPath, out var itemValue) ? itemValue : null;
            foreach (DefinitionConstraint constraint in schema.Constraints)
            {
                state.CancellationToken.ThrowIfCancellationRequested();
                state.Budget.Node(1);
                if (state.Work is not null) await state.Work.ValidationAsync();
                if (state.YieldGate is not null) await state.YieldGate.StepAsync();
                if (constraint.When is { } guard && await EvaluateSettled(guard) != true) continue;
                if (await EvaluateSettled(constraint.Assertion) != false) continue;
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
                await state.EmitAsync(new DefinitionDiagnostic(code: DefinitionDiagnosticCodes.ConstraintFailed, fieldId: fieldId, correction)
                {
                    ConstraintId = constraint.Id,
                    Severity = constraint.Severity,
                    Targets = targets.AsReadOnly()
                });
                if (constraint.Severity == DefinitionDiagnosticSeverity.Error && path.Segments.Count > 0
                    && state.States.TryGetValue(path.Segments[0], out FieldState? rootState))
                    state.States[path.Segments[0]] = new(rootState.Definition, active: rootState.IsActive, @required: rootState.IsRequired, provided: rootState.IsProvided, error: true);
            }

            ValueTask<bool?> EvaluateSettled(JsonElement predicate) =>
                EvaluateConditionAsync(predicate, state.Effective, unknown, item, itemLocation: itemPath,
                    observations: state.Observations, work: state.Work, invalidLocations: state.InvalidLocations,
                    unresolvedLocations: undecided, deferredLocations: state.DeferredLocations, budget: state.Budget);
        }

        bool TryRead(DefinitionPath path, out JsonElement value)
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
}
