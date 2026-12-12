namespace Configurator.Presentation;

using System.Collections.Frozen;
using System.Text.Json;
using Configurator.Core.Definitions;

internal static class DefinitionWorkspaceChanges
{
    internal static WorkspaceChangeFacts Compare(
        DefinitionAcceptedEditingState baseline,
        IReadOnlyDictionary<string, JsonElement> current,
        IReadOnlySet<DefinitionPath> omissions,
        IReadOnlyList<DefinitionFieldInput> fields,
        Func<int, DefinitionFieldState> currentInput,
        DefinitionFieldState rootInput,
        IReadOnlyList<DefinitionFormSection> sections,
        Func<IReadOnlyList<string>, DefinitionPath> dataPath,
        bool retainedProfileChanged)
    {
        var changed = new HashSet<DefinitionPath>();
        CollectDocumentChanges(baseline, current, omissions, changed);
        CollectInputChanges(baseline, fields, currentInput, dataPath, changed);
        CollectDraftChanges(previous: baseline.RootInput, current: rootInput, DefinitionPath.FromSegments, changed);
        return new(changed.Count > 0 || retainedProfileChanged, AffectedSections(sections, changed));
    }

    private static void CollectDocumentChanges(
        DefinitionAcceptedEditingState baseline,
        IReadOnlyDictionary<string, JsonElement> current,
        IReadOnlySet<DefinitionPath> omissions,
        HashSet<DefinitionPath> changed)
    {
        foreach (string name in baseline.Root.Keys.Concat(current.Keys).Distinct(StringComparer.Ordinal))
        {
            baseline.Root.TryGetValue(name, out JsonElement previous);
            current.TryGetValue(name, out JsonElement next);
            CollectValueChanges(previous: previous, current: next, DefinitionPath.FromSegments([name]), changed);
        }
        foreach (DefinitionPath path in baseline.Omitted)
            if (!omissions.Contains(path)) changed.Add(path);
        foreach (DefinitionPath path in omissions)
            if (!baseline.Omitted.Contains(path)) changed.Add(path);
    }

    private static void CollectInputChanges(
        DefinitionAcceptedEditingState baseline,
        IReadOnlyList<DefinitionFieldInput> fields,
        Func<int, DefinitionFieldState> currentInput,
        Func<IReadOnlyList<string>, DefinitionPath> dataPath,
        HashSet<DefinitionPath> changed)
    {
        for (int index = 0; index < fields.Count; index++)
        {
            DefinitionFieldState previous = baseline.Inputs[index], next = currentInput(index);
            if (previous.InputDiagnosticCode != next.InputDiagnosticCode ||
                (previous.InputDiagnosticCode is not null && previous.Text != next.Text))
                changed.Add(dataPath([fields[index].Definition.Id.ToString()]));
            CollectDraftChanges(previous: previous, current: next, dataPath, changed);
        }
    }

    private static FrozenSet<string> AffectedSections(
        IReadOnlyList<DefinitionFormSection> sections,
        HashSet<DefinitionPath> changed)
    {
        var affectedSections = new List<string>();
        if (changed.Count > 0)
        {
            foreach (DefinitionFormSection section in sections)
                if (section.Paths.Any(path => changed.Any(path.Overlaps)) ||
                    (sections.Count == 1 && section.Paths.Count == 0))
                    affectedSections.Add(section.Id);
        }
        return affectedSections.ToFrozenSet(StringComparer.Ordinal);
    }

    private static void CollectValueChanges(JsonElement previous, JsonElement current, DefinitionPath path,
        HashSet<DefinitionPath> changed)
    {
        if (previous.ValueKind == JsonValueKind.Undefined || current.ValueKind == JsonValueKind.Undefined)
        {
            if (previous.ValueKind != current.ValueKind) changed.Add(path);
            return;
        }
        if (JsonElement.DeepEquals(element1: previous, element2: current)) return;
        if (previous.ValueKind == JsonValueKind.Object && current.ValueKind == JsonValueKind.Object)
        {
            CollectObjectChanges(previous: previous, current: current, path, changed);
            return;
        }
        if (previous.ValueKind == JsonValueKind.Array && current.ValueKind == JsonValueKind.Array)
        {
            CollectArrayChanges(previous: previous, current: current, path, changed);
            return;
        }
        changed.Add(path);
    }

    private static void CollectArrayChanges(JsonElement previous, JsonElement current, DefinitionPath path,
        HashSet<DefinitionPath> changed)
    {
        if (previous.GetArrayLength() != current.GetArrayLength())
        {
            changed.Add(path);
            return;
        }

        for (int index = 0; index < previous.GetArrayLength(); index++)
            CollectValueChanges(previous: previous[index], current: current[index],
                DefinitionPath.FromSegments([.. path.Segments, index.ToString(System.Globalization.CultureInfo.InvariantCulture)]), changed);
    }

    private static void CollectObjectChanges(JsonElement previous, JsonElement current, DefinitionPath path,
        HashSet<DefinitionPath> changed)
    {
        foreach (JsonProperty property in previous.EnumerateObject())
        {
            current.TryGetProperty(property.Name, out JsonElement next);
            CollectValueChanges(previous: property.Value, current: next, DefinitionPath.FromSegments([.. path.Segments, property.Name]), changed);
        }
        foreach (JsonProperty property in current.EnumerateObject())
            if (!previous.TryGetProperty(property.Name, out _))
                changed.Add(DefinitionPath.FromSegments([.. path.Segments, property.Name]));
    }

    private static void CollectDraftChanges(DefinitionFieldState previous, DefinitionFieldState current,
        Func<IReadOnlyList<string>, DefinitionPath> literal, HashSet<DefinitionPath> changed)
    {
        if (DefinitionFieldState.EqualCollections(left: previous, right: current)) return;
        var drafts = new Dictionary<DefinitionPath, (string? Text, bool Invalid)>();
        var nextDrafts = new Dictionary<DefinitionPath, (string? Text, bool Invalid)>();
        AddDrafts(previous, drafts);
        AddDrafts(current, nextDrafts);
        foreach (DefinitionPath path in drafts.Keys.Concat(nextDrafts.Keys))
            if (!drafts.TryGetValue(path, out var before) || !nextDrafts.TryGetValue(path, out var after) || before != after)
                changed.Add(path);

        void AddDrafts(DefinitionFieldState state, Dictionary<DefinitionPath, (string? Text, bool Invalid)> target)
        {
            if (state.HasDraftTexts)
                foreach ((string[] path, string text) in state.DraftTexts)
                    target[literal(path)] = (text, false);
            if (state.HasInvalidPaths)
                foreach (string[] path in state.InvalidPaths)
                {
                    DefinitionPath key = literal(path);
                    target[key] = (target.GetValueOrDefault(key).Text, true);
                }
        }
    }
}
