namespace Configurator.Presentation;

using Configurator.Core.Definitions;

/// <summary>Tracks which fields and sections need to render again under the form's mutation gate.</summary>
internal sealed class DefinitionScalarEpochs
{
    private readonly DefinitionFormIndex _index;
    private readonly DefinitionEditingState _editing;
    private readonly DefinitionViewState _view;
    private readonly IReadOnlyList<DefinitionFormSection> _sections;
    private readonly long[] _fieldEpochs;
    private readonly Dictionary<string, long> _sectionEpochs = new(StringComparer.Ordinal);
    private readonly List<string>[] _sectionsByField;
    private readonly long[] _inputVersions;
    private readonly bool[] _sectionApplicable;
    private int[] _diagnostics;
    private int[] _nodes;
    private int[] _nextDiagnostics;
    private int[] _nextNodes;
    private long _sequence = 1;
    private long _revision = -1;
    private bool _presentationChanged = true;
    private IReadOnlyList<FieldState>? _fields;
    private int _globalDiagnostics;
    private int _omittedCount;
    private int _promotedCount;
    private DefinitionSessionPrivacy _privacy;
    private FieldDisclosure? _disclosure;
    private DefinitionConfigurationContext? _context;
    private bool _hasUndecided;
    private ProfileComparisonProjection? _profile;
    private BrowserProfileProjection? _browserProfile;

    internal DefinitionScalarEpochs(DefinitionFormIndex index, DefinitionEditingState editing,
        DefinitionViewState view, IReadOnlyList<DefinitionFormSection> sections)
    {
        _index = index;
        _editing = editing;
        _view = view;
        _sections = sections;
        int count = editing.Fields.Count;
        _fieldEpochs = new long[count];
        _inputVersions = new long[count];
        _sectionApplicable = new bool[sections.Count];
        _diagnostics = new int[count];
        _nodes = new int[count];
        _nextDiagnostics = new int[count];
        _nextNodes = new int[count];
        _sectionsByField = new List<string>[count];
        for (int position = 0; position < count; position++)
            _sectionsByField[position] = [];
        foreach (DefinitionFormSection section in sections)
            foreach (DefinitionFieldId fieldId in section.FieldIds)
                if (index.FieldPositions.TryGetValue(fieldId, out int position))
                    _sectionsByField[position].Add(section.Id);
    }

    internal void InvalidatePresentation() => _presentationChanged = true;

    internal long SectionEpoch(string sectionId) => _sectionEpochs.GetValueOrDefault(sectionId, _sequence);

    internal long RootEpoch(string fieldId) =>
        _index.TryGetFieldPosition(fieldId, out int position) ? _fieldEpochs[position] : _sequence;

    internal void Reconcile(DefinitionFormModel form)
    {
        if (!_presentationChanged && _revision == _editing.InputRevision) return;

        DefinitionValidationResult validation = form.Facts.Validation;
        int globalDiagnostics = IndexDiagnostics(validation.Diagnostics);
        IndexNodes(validation.Nodes);
        ProfileComparisonProjection? profile = form.Profile;
        BrowserProfileProjection? browserProfile = form.BrowserProfile;
        bool invalidateAll = PresentationChanged() ||
            !Equals(objA: _context, objB: validation.ConfigurationContext) ||
            _hasUndecided != validation.HasUndecidedDependencies ||
            _globalDiagnostics != globalDiagnostics ||
            !Equals(objA: _profile, objB: profile) ||
            !Equals(objA: _browserProfile, objB: browserProfile);
        invalidateAll |= UpdateSectionApplicability(validation);
        AdvanceFields(validation, invalidateAll);

        (_diagnostics, _nextDiagnostics) = (_nextDiagnostics, _diagnostics);
        (_nodes, _nextNodes) = (_nextNodes, _nodes);
        _fields = validation.Fields;
        _globalDiagnostics = globalDiagnostics;
        _omittedCount = _editing.Omitted.Count;
        _promotedCount = _view.PromotedPaths.Count;
        _privacy = _editing.Privacy;
        _disclosure = _view.DisclosureOverride;
        _context = validation.ConfigurationContext;
        _hasUndecided = validation.HasUndecidedDependencies;
        _profile = profile;
        _browserProfile = browserProfile;
        _revision = _editing.InputRevision;
        _presentationChanged = false;
    }

    private bool PresentationChanged() =>
        _presentationChanged || _fields is null ||
            _omittedCount != 0 || _editing.Omitted.Count != 0 ||
            _promotedCount != _view.PromotedPaths.Count ||
            _privacy != _editing.Privacy ||
            _disclosure != _view.DisclosureOverride;

    private bool UpdateSectionApplicability(DefinitionValidationResult validation)
    {
        bool invalidateAll = false;
        for (int position = 0; position < _sections.Count; position++)
        {
            DefinitionSection? authored = _index.AuthoredSectionsById.GetValueOrDefault(_sections[position].Id);
            bool applicable = authored?.IsApplicable(validation) ?? true;
            invalidateAll |= applicable != _sectionApplicable[position];
            _sectionApplicable[position] = applicable;
        }

        return invalidateAll;
    }

    private void AdvanceFields(DefinitionValidationResult validation, bool invalidateAll)
    {
        ++_sequence;
        if (invalidateAll)
        {
            Array.Fill(_fieldEpochs, _sequence);
            foreach (DefinitionFormSection section in _sections)
                _sectionEpochs[section.Id] = _sequence;
        }
        for (int position = 0; position < _fieldEpochs.Length; position++)
        {
            long version = _editing.Input(position).Version;
            if (!invalidateAll && (version != _inputVersions[position] ||
                _nextDiagnostics[position] != _diagnostics[position] ||
                _nextNodes[position] != _nodes[position] ||
                !FieldStateUnchanged(left: _fields![position], right: validation.Fields[position])))
            {
                _fieldEpochs[position] = _sequence;
                foreach (string sectionId in _sectionsByField[position])
                    _sectionEpochs[sectionId] = _sequence;
            }
            _inputVersions[position] = version;
        }
    }

    private int IndexDiagnostics(IReadOnlyList<DefinitionDiagnostic> diagnostics)
    {
        Array.Clear(_nextDiagnostics);
        int globalDiagHash = 0;
        for (int index = 0; index < diagnostics.Count; index++)
        {
            DefinitionDiagnostic diagnostic = diagnostics[index];
            int hash = HashCode.Combine(diagnostic.Code, diagnostic.RelativePath.Count);
            if (diagnostic.RelativePath.Count > 0)
            {
                for (int segment = 0; segment < diagnostic.RelativePath.Count; segment++)
                    hash = HashCode.Combine(value1: hash, value2: StringComparer.Ordinal.GetHashCode(diagnostic.RelativePath[segment]));
            }
            if (diagnostic.FieldId.Length > 0 && _index.TryGetFieldPosition(diagnostic.FieldId, out int position))
            {
                _nextDiagnostics[position] = HashCode.Combine(value1: _nextDiagnostics[position], value2: hash);
            }
            else
            {
                globalDiagHash = HashCode.Combine(value1: globalDiagHash, value2: hash);
            }
        }
        return globalDiagHash;
    }

    private void IndexNodes(IReadOnlyList<DefinitionNodeState> nodes)
    {
        Array.Clear(_nextNodes);
        for (int index = 0; index < nodes.Count; index++)
        {
            DefinitionNodeState node = nodes[index];
            if (node.FieldId.Length == 0 || !_index.TryGetFieldPosition(node.FieldId, out int position))
                continue;
            int hash = HashCode.Combine(
                node.RelativePath.Count,
                value2: node.IsActive,
                value3: node.IsRequired,
                value4: node.IsProvided,
                value5: node.IsReady,
                value6: node.IsObligation,
                value7: node.IsObligationReady,
                HashCode.Combine(node.IsMissing, node.Sensitivity));
            _nextNodes[position] = HashCode.Combine(value1: _nextNodes[position], value2: hash);
        }
    }

    private static bool FieldStateUnchanged(FieldState left, FieldState right) =>
        ReferenceEquals(objA: left.Definition, objB: right.Definition) &&
        left.IsActive == right.IsActive &&
        left.IsRequired == right.IsRequired &&
        left.IsProvided == right.IsProvided &&
        left.HasError == right.HasError;
}
