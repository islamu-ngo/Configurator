namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;

/// <summary>Accumulates revision progress without retaining the form or its input-error lookup.</summary>
internal sealed class DefinitionFormProgressTracker
{
    private readonly DefinitionFormIndex _index;
    private readonly IReadOnlyList<DefinitionFormSection> _sections;
    private readonly ProgressAccumulator _total = new();
    private readonly Dictionary<string, ProgressAccumulator>? _buckets;
    private readonly Dictionary<string, HashSet<DefinitionPath>> _activePaths;
    private readonly Dictionary<string, (int ActiveCount, int SuppliedOptionalCount)> _activity;
    private Dictionary<string, List<(DefinitionDiagnostic Diagnostic, string? SectionId)>>? _inputByField;

    internal DefinitionFormProgressTracker(DefinitionFormIndex index, IReadOnlyList<DefinitionFormSection> sections)
    {
        _index = index;
        _sections = sections;
        if (sections.Count == 1 && index.SectionsByPath.Count <= 1)
            SingleSection = sections[0];
        else
            _buckets = new(sections.Count, StringComparer.Ordinal);

        _activePaths = new(sections.Count, StringComparer.Ordinal);
        _activity = new(sections.Count, StringComparer.Ordinal);
        foreach (DefinitionFormSection section in sections)
        {
            _activePaths[section.Id] = [];
            _activity.Add(section.Id, default);
            if (_buckets is not null) _buckets[section.Id] = new();
        }
    }

    internal DefinitionFormSection? SingleSection { get; }
    internal int OptionalMissingCount { get; private set; }
    internal DefinitionFormProgress Progress => _total.ToProgress();
    internal IEnumerable<DefinitionPath> InvalidPaths => _total.InvalidPaths;
    internal IReadOnlyDictionary<string, HashSet<DefinitionPath>> ActivePaths => _activePaths;
    internal IReadOnlyDictionary<string, (int ActiveCount, int SuppliedOptionalCount)> Activity => _activity;

    internal IReadOnlyDictionary<string, DefinitionFormProgress> SectionProgress(DefinitionFormProgress total)
    {
        var result = new Dictionary<string, DefinitionFormProgress>(_sections.Count, StringComparer.Ordinal);
        foreach (DefinitionFormSection section in _sections)
            result[section.Id] = _buckets is null ? total : _buckets[section.Id].ToProgress();
        return new ReadOnlyDictionary<string, DefinitionFormProgress>(result);
    }

    internal void AddInput(DefinitionDiagnostic diagnostic, DefinitionPath path)
    {
        string? sectionId = AddInvalidPath(path);
        _inputByField ??= new(StringComparer.Ordinal);
        if (!_inputByField.TryGetValue(diagnostic.FieldId, out var bucket))
            _inputByField.Add(diagnostic.FieldId, bucket = []);
        bucket.Add((diagnostic, sectionId));
    }

    internal string? AddInvalidPath(DefinitionPath path)
    {
        string? sectionId = (SingleSection ?? _index.ResolveSection(path))?.Id;
        _total.AddInvalidPath(path);
        if (sectionId is not null) AddSectionInvalidPath(sectionId, path);
        return sectionId;
    }

    internal void AddTotalInvalidPath(DefinitionPath path) => _total.AddInvalidPath(path);

    internal void AddSectionInvalidPath(string sectionId, DefinitionPath path)
    {
        if (_buckets is not null && _buckets.TryGetValue(sectionId, out var bucket))
            bucket.AddInvalidPath(path);
    }

    internal void AddResolvedNode(DefinitionNodeState node, DefinitionPath literal, string sectionId,
        DefinitionAnswerOrigin origin, bool isSelector, bool deferred)
    {
        if (node.IsActive && !isSelector)
            AddActivity(node, literal, sectionId, origin);
        if (node.IsActive && !node.IsRequired && !node.IsProvided)
            OptionalMissingCount++;
        if (node.IsObligation)
            AddObligation(node, sectionId, inputError: HasExactInputError(node, sectionId), deferred: deferred);
    }

    private void AddActivity(DefinitionNodeState node, DefinitionPath literal, string sectionId, DefinitionAnswerOrigin origin)
    {
        _activePaths[sectionId].Add(literal);
        var counts = _activity[sectionId];
        counts.ActiveCount++;
        if (!node.IsObligation && (node.IsProvided ||
            origin is DefinitionAnswerOrigin.Explicit or DefinitionAnswerOrigin.Imported or DefinitionAnswerOrigin.Generated))
            counts.SuppliedOptionalCount++;
        _activity[sectionId] = counts;
    }

    internal void AddUnresolvedObligation(DefinitionFormModel form, DefinitionValidationResult validation,
        DefinitionNodeState node, DefinitionPath path)
    {
        string? sectionId = (SingleSection ?? _index.ResolveSection(path))?.Id;
        bool inputError = HasExactInputError(node, sectionId);
        bool deferred = !inputError && node.IsMissing && node.Sensitivity == FieldSensitivity.Secret &&
            form.TryRootMetadata(path.Segments, out DefinitionFormIndex.Node meta, out _, validation) &&
            meta.Schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
        AddObligation(node, sectionId, inputError: inputError, deferred: deferred);
    }

    private void AddObligation(DefinitionNodeState node, string? sectionId, bool inputError, bool deferred)
    {
        ObligationState state = inputError ? ObligationState.InputError :
            deferred ? ObligationState.Deferred : ObligationState.Active;
        _total.AddObligation(node, state);
        if (sectionId is not null && _buckets is not null && _buckets.TryGetValue(sectionId, out var bucket))
            bucket.AddObligation(node, state);
    }

    internal bool HasPrefixInputError(DefinitionNodeState node)
    {
        if (_inputByField is null || !_inputByField.TryGetValue(node.FieldId, out var list)) return false;
        foreach (var (diagnostic, _) in list)
            if (MatchesPrefix(path: diagnostic.RelativePath, prefix: node.RelativePath)) return true;
        return false;
    }

    private bool HasExactInputError(DefinitionNodeState node, string? expectedSectionId)
    {
        if (_inputByField is null || !_inputByField.TryGetValue(node.FieldId, out var list)) return false;
        foreach (var (diagnostic, sectionId) in list)
        {
            if (SingleSection is null && !string.Equals(a: sectionId, b: expectedSectionId, StringComparison.Ordinal)) continue;
            if (diagnostic.RelativePath.Count == node.RelativePath.Count &&
                MatchesPrefix(path: diagnostic.RelativePath, prefix: node.RelativePath)) return true;
        }
        return false;
    }

    private static bool MatchesPrefix(IReadOnlyList<string> path, IReadOnlyList<string> prefix)
    {
        if (path.Count < prefix.Count) return false;
        for (int i = 0; i < prefix.Count; i++)
            if (!string.Equals(a: path[i], b: prefix[i], StringComparison.Ordinal)) return false;
        return true;
    }

    private enum ObligationState { Active, InputError, Deferred }

    private sealed class ProgressAccumulator
    {
        private int _ready;
        private int _required;
        private int _missing;
        private int _deferred;
        private HashSet<DefinitionPath>? _invalidPaths;

        public void AddObligation(DefinitionNodeState node, ObligationState state)
        {
            _required++;
            if (state == ObligationState.InputError) return;
            if (node.IsObligationReady) _ready++;
            if (node.IsMissing) _missing++;
            if (state == ObligationState.Deferred) _deferred++;
        }

        public void AddInvalidPath(DefinitionPath path) => (_invalidPaths ??= []).Add(path);

        public IEnumerable<DefinitionPath> InvalidPaths => _invalidPaths ?? Enumerable.Empty<DefinitionPath>();

        public DefinitionFormProgress ToProgress() => new()
        {
            Ready = _ready,
            Required = _required,
            Missing = _missing,
            Invalid = _invalidPaths?.Count ?? 0,
            Deferred = _deferred
        };
    }
}
