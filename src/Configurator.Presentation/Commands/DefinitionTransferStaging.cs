namespace Configurator.Presentation.Commands;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

/// <summary>Evaluates one review, preview or application against a single original snapshot and expression budget.</summary>
internal sealed class DefinitionTransferStaging(
    DefinitionFormModel form,
    AnswerSnapshot original,
    DefinitionValidationResult live,
    string? targetOption)
{
    private readonly DefinitionExpressionBudget _budget = new();

    internal string? StageSelection(
        DefinitionTransitionTransferPlan review,
        int[] selected,
        List<DefinitionPath> changed,
        out AnswerSnapshot? accepted)
    {
        accepted = null;
        JsonObject staged = JsonSerializer.SerializeToNode(original.Values)!.AsObject();
        var omitted = original.Omitted.ToHashSet();
        StageTransferSelector(staged, omitted);
        if (targetOption is not null) changed.Add(form.Definition.Presentation!.OutputSelector!.Location);
        var transfers = new List<(DefinitionPath Target, JsonElement Value)>();
        foreach (int id in selected)
        {
            DefinitionPath target = review.Candidates.Single(item => item.Id == id).Target;
            if (!TryTransferValue(target, out JsonElement value, out _)) return "transfer-unavailable";
            // A leaf overwrite may replace that leaf's draft, but cannot discard an ancestor's unrelated edits.
            if (HasTransferDraft(target, includeLeaf: false)) return "transfer-draft-conflict";
            DefinitionDocumentEditing.Set(staged, target, value);
            omitted.RemoveWhere(omission => omission.Overlaps(target));
            transfers.Add((target, value));
            changed.Add(target);
        }

        var snapshot = new AnswerSnapshot(form.InputRevision, DefinitionDocumentEditing.Values(staged), omitted);
        DefinitionValidationResult validation = DefinitionValidator.Validate(form.Definition, snapshot);
        foreach (var transfer in transfers)
            if (!EffectiveValueMatches(validation, transfer.Target, transfer.Value)) return "transfer-inactive";

        accepted = snapshot;
        return null;
    }

    internal bool TryTransferValue(DefinitionPath target, out JsonElement value, out bool masking)
    {
        value = default;
        masking = true;
        if (!TryTransferMetadata(form.Definition, target, out DefinitionNode destination, out FieldSensitivity sensitivity, out bool readOnly)
            || destination.PresentationMetadata.SuggestedSource is not { } suggestion || readOnly
            || form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets && sensitivity == FieldSensitivity.Secret)
            return false;
        // Admission joins all guard, operand and ancestor floors into the target before any private read.
        if (suggestion.EvaluateEligibility(live, original) != true) return false;
        if (!TryEvaluate(suggestion, destination, out JsonElement supplied)) return false;
        masking = sensitivity != FieldSensitivity.Public;
        if (!CanApply(target, supplied)) return false;
        value = supplied;
        return true;
    }

    private bool TryEvaluate(DefinitionSuggestedSource suggestion, DefinitionNode destination, out JsonElement supplied)
    {
        supplied = default;
        var inputs = new Dictionary<DefinitionPath, JsonElement>();
        foreach (var path in suggestion.Expression?.References ?? [suggestion.Location])
        {
            if (!TryReadOperand(path, out JsonElement operand)) return false;
            inputs.Add(path, operand);
        }
        try
        {
            supplied = suggestion.Expression is { } expr
                ? JsonSerializer.SerializeToElement(expr.Evaluate(path => inputs[path], _budget))
                : inputs[suggestion.Location];
        }
        catch (DefinitionException) { return false; }
        return !(supplied.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(supplied.GetString()))
            && DefinitionValidator.ValueValid(destination, supplied);
    }

    private bool TryReadOperand(DefinitionPath path, out JsonElement operand)
    {
        operand = default;
        return TryTransferMetadata(form.Definition, path, out DefinitionNode source, out _, out _)
            && !HasTransferDraft(path)
            && !original.Omitted.Any(omission => omission.IsPrefixOf(path))
            && DefinitionDocumentEditing.TryRead(original.Values, path, out operand)
            && DefinitionValidator.ValueValid(source, operand);
    }

    private bool CanApply(DefinitionPath target, JsonElement supplied)
    {
        try
        {
            JsonObject probe = JsonSerializer.SerializeToNode(original.Values)!.AsObject();
            var omitted = original.Omitted.ToHashSet();
            StageTransferSelector(probe, omitted);
            DefinitionDocumentEditing.Set(probe, target, supplied);
            omitted.RemoveWhere(omission => omission.Overlaps(target));
            var snapshot = new AnswerSnapshot(form.InputRevision, DefinitionDocumentEditing.Values(probe), omitted);
            DefinitionValidationResult validation = DefinitionValidator.Validate(form.Definition, snapshot);
            return EffectiveValueMatches(validation, target, supplied);
        }
        catch (DefinitionException) { return false; }
        catch (InvalidOperationException exception) when (exception.Message == "document-container-conflict") { return false; }
    }

    private static bool EffectiveValueMatches(DefinitionValidationResult validation, DefinitionPath target, JsonElement supplied) =>
        (validation.ConfigurationContext is not { } context || context.RelevantLocations.Contains(target))
        && validation.TryGetEffectiveValue(target, out JsonElement effective)
        && JsonElement.DeepEquals(element1: effective, element2: supplied);

    private void StageTransferSelector(JsonObject values, HashSet<DefinitionPath> omitted)
    {
        if (targetOption is null) return;
        DefinitionPath selector = form.Definition.Presentation!.OutputSelector!.Location;
        DefinitionDocumentEditing.Set(values, selector, JsonSerializer.SerializeToElement(targetOption));
        omitted.RemoveWhere(omission => omission.Overlaps(selector));
    }

    internal bool HasTransferDraft(DefinitionPath path, bool includeLeaf = true)
    {
        int last = includeLeaf ? path.Segments.Count : path.Segments.Count - 1;
        for (int length = 0; length <= last; length++)
            if (form.HasInputError(DefinitionPath.FromSegments(path.Segments.Take(length)))) return true;
        return false;
    }

    internal static bool TryTransferMetadata(PreparationDefinition definition, DefinitionPath path, out DefinitionNode node,
        out FieldSensitivity sensitivity, out bool readOnly)
    {
        node = definition.Configuration;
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
}
