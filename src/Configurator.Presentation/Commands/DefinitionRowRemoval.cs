namespace Configurator.Presentation.Commands;

using System.Globalization;
using Configurator.Core.Definitions;

/// <summary>Retires the removed row's private state and shifts the paths of all later rows.</summary>
internal sealed class DefinitionRowRemoval(IReadOnlyList<string> path, int index)
{
    internal void RemoveDrafts(DefinitionFieldState state)
    {
        if (state.HasDraftTexts) state.DraftTexts.RemoveAll(existing => IsRemoved(existing.Path));
        if (state.HasOrigins) state.Origins.RemoveAll(existing => IsRemoved(existing.Path));
        if (state.HasDraftTexts)
            foreach ((string[] existing, _) in state.DraftTexts) Shift(existing);
        if (state.HasOrigins)
            foreach ((string[] existing, _) in state.Origins) Shift(existing);
        if (!state.HasInvalidPaths) return;
        state.InvalidPaths.RemoveAll(IsRemoved);
        foreach (string[] existing in state.InvalidPaths) Shift(existing);
    }

    private bool IsChild(string[] candidate) =>
        candidate.Length > path.Count && candidate.Take(path.Count).SequenceEqual(path);

    private bool IsRemoved(string[] candidate) =>
        IsChild(candidate) && candidate[path.Count] == index.ToString(CultureInfo.InvariantCulture);

    private void Shift(string[] candidate)
    {
        if (IsChild(candidate) && int.TryParse(candidate[path.Count], out int row) && row > index)
            candidate[path.Count] = (row - 1).ToString(CultureInfo.InvariantCulture);
    }

    internal List<DefinitionPath> RetainedOmissions(IEnumerable<DefinitionPath> omittedPaths)
    {
        var omissions = new List<DefinitionPath>();
        foreach (DefinitionPath omitted in omittedPaths)
        {
            if (omitted.Segments.Count <= path.Count || !omitted.Segments.Take(path.Count).SequenceEqual(path) ||
                !omitted.TryGetArrayIndex(path.Count, out int row))
            {
                omissions.Add(omitted);
                continue;
            }
            if (row == index) continue;
            omissions.Add(row > index ? DefinitionPath.FromSegments([
                .. omitted.Segments.Take(path.Count),
                (row - 1).ToString(CultureInfo.InvariantCulture),
                .. omitted.Segments.Skip(path.Count + 1)]) : omitted);
        }
        return omissions;
    }
}
