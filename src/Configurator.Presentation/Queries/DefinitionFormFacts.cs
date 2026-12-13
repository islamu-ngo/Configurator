namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;

internal enum CorrectionPriority { ErrorsThenRequired, ErrorsOnly, RequiredFirst }

/// <summary>One current input revision's private derived facts, without another answer tree.</summary>
internal sealed class DefinitionFormFacts
{
    private readonly Dictionary<DefinitionPath, DefinitionNodeState> _nodes;
    private readonly DefinitionFormIndex _index;
    private readonly DefinitionFormCorrections _corrections = new();

    internal DefinitionFormFacts(DefinitionFormModel form, DefinitionFormIndex index,
        DefinitionValidationResult validation)
    {
        _index = index;
        Validation = validation;
        _nodes = new Dictionary<DefinitionPath, DefinitionNodeState>(validation.Nodes.Count);
        (FieldStatesById, InputDiagnostics, var activeFields) = CollectInputs(form, index, validation);
        HasInputErrors = InputDiagnostics.Count > 0;
        var progress = new DefinitionFormProgressTracker(index, form.Sections);
        foreach (DefinitionDiagnostic diagnostic in InputDiagnostics)
            progress.AddInput(diagnostic, _corrections.AddInput(form, validation, diagnostic));

        var entries = new DefinitionFactEntries(form, index, validation, progress, _corrections);
        foreach (DefinitionNodeState node in validation.Nodes)
            entries.Add(node, _nodes);
        foreach (DefinitionDiagnostic diagnostic in validation.Diagnostics)
            _corrections.AddDiagnostic(form, index, validation, diagnostic, progress);

        Progress = progress.Progress;
        OptionalInvalidCount = CountOptionalInvalidPaths(progress.InvalidPaths);
        OptionalMissingCount = progress.OptionalMissingCount;
        SectionProgress = progress.SectionProgress(Progress);
        SectionActivePaths = progress.ActivePaths;
        SectionActivity = progress.Activity;
        (Entries, EntryLiteralPaths, RelevantPaths) = entries.Capture(activeFields);
    }

    private static (IReadOnlyDictionary<string, FieldState> Fields,
        IReadOnlyList<DefinitionDiagnostic> Diagnostics, IReadOnlySet<DefinitionFieldId> ActiveFields)
        CollectInputs(DefinitionFormModel form, DefinitionFormIndex index, DefinitionValidationResult validation)
    {
        var activeFields = new HashSet<DefinitionFieldId>(validation.Fields.Count);
        var fieldStatesById = new Dictionary<string, FieldState>(validation.Fields.Count, StringComparer.Ordinal);
        List<DefinitionDiagnostic>? activeDiagnostics = null;
        foreach (FieldState fieldState in validation.Fields)
        {
            DefinitionFieldId id = fieldState.Id;
            fieldStatesById[id.ToString()] = fieldState;
            if (!fieldState.IsActive) continue;
            activeFields.Add(id);
            if (index.FieldPositions.TryGetValue(id, out int position))
            {
                foreach (DefinitionDiagnostic diag in form.Fields[position].InputDiagnostics)
                    (activeDiagnostics ??= []).Add(diag);
            }
        }
        return (new ReadOnlyDictionary<string, FieldState>(fieldStatesById),
            MergeDiagnostics(form, index, validation, activeDiagnostics), activeFields);
    }

    private static ReadOnlyCollection<DefinitionDiagnostic> MergeDiagnostics(DefinitionFormModel form,
        DefinitionFormIndex index, DefinitionValidationResult validation, List<DefinitionDiagnostic>? activeDiagnostics)
    {
        IEnumerable<DefinitionDiagnostic> inputDiagnostics = activeDiagnostics ?? Enumerable.Empty<DefinitionDiagnostic>();
        if (validation.ConfigurationContext is { } context && activeDiagnostics is not null)
        {
            var relevant = context.RelevantLocations.ToHashSet();
            inputDiagnostics = inputDiagnostics.Where(diagnostic => relevant.Contains(DefinitionPath.FromSegments([
                form.Fields[index.FieldPosition(diagnostic.FieldId)].Definition.Name, .. diagnostic.RelativePath])));
        }
        List<DefinitionDiagnostic>? merged = null;
        foreach (DefinitionDiagnostic diag in inputDiagnostics)
            (merged ??= []).Add(diag);
        foreach (DefinitionDiagnostic diag in form.RootInputDiagnostics())
            (merged ??= []).Add(diag);
        return merged is null ? [] : Array.AsReadOnly(merged.ToArray());
    }

    private int CountOptionalInvalidPaths(IEnumerable<DefinitionPath> invalidPaths)
    {
        int count = 0;
        foreach (DefinitionPath path in invalidPaths)
        {
            if (IsOptionalInvalidPath(path))
                count++;
        }
        return count;
    }

    private bool IsOptionalInvalidPath(DefinitionPath path)
    {
        if (_nodes.TryGetValue(path, out DefinitionNodeState? state))
            return !state.IsObligation && !state.IsRequired;
        for (int length = path.Segments.Count - 1; length >= 1; length--)
        {
            var slice = new string[length];
            for (int i = 0; i < length; i++) slice[i] = path.Segments[i];
            if (_nodes.TryGetValue(DefinitionPath.FromSegments(slice), out DefinitionNodeState? ancestor))
                return !ancestor.IsObligation && !ancestor.IsRequired;
        }
        return false;
    }

    internal static string SafePathKey(string fieldId, IReadOnlyList<string> relativePath)
    {
        if (relativePath.Count == 0) return fieldId;
        var parts = new string[relativePath.Count + 1];
        parts[0] = fieldId;
        for (int i = 0; i < relativePath.Count; i++) parts[i + 1] = relativePath[i];
        return string.Join('\0', parts);
    }

    internal DefinitionValidationResult Validation { get; }
    internal IReadOnlyDictionary<string, FieldState> FieldStatesById { get; }
    internal IReadOnlyList<DefinitionDiagnostic> InputDiagnostics { get; }
    internal bool HasInputErrors { get; }
    internal DefinitionFormProgress Progress { get; }
    internal int OptionalInvalidCount { get; }
    internal int OptionalMissingCount { get; }
    internal IReadOnlyDictionary<string, DefinitionFormProgress> SectionProgress { get; }
    internal Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> Entries { get; }
    internal Lazy<IReadOnlyDictionary<string, DefinitionPath>> EntryLiteralPaths { get; }
    internal Lazy<IReadOnlySet<DefinitionPath>> RelevantPaths { get; }
    internal IReadOnlyDictionary<string, HashSet<DefinitionPath>> SectionActivePaths { get; }

    internal bool HasUndecidedControllers(DefinitionFormSection section)
    {
        if (!Validation.HasUndecidedDependencies) return false;
        foreach (DefinitionFieldId fieldId in section.FieldIds)
            if (_index.Roots.TryGetValue(fieldId, out var root) && HasUndecidedController(root))
                return true;
        return false;

        bool HasUndecidedController(DefinitionFormIndex.Node node) =>
            node.ControllerPaths.Any(Validation.IsPathUndecided) || node.Properties.Values.Any(HasUndecidedController);
    }

    internal IReadOnlyDictionary<string, (int ActiveCount, int SuppliedOptionalCount)> SectionActivity { get; }
    internal IEnumerable<DefinitionPath> CorrectionPaths => _corrections.CorrectionPaths;
    internal IEnumerable<DefinitionPath> PromotionPaths => _corrections.PromotionPaths;
    internal DefinitionDiagnostic? GetNextActionableDiagnostic(DefinitionFormModel form, string? preferredSectionId = null) =>
        SelectNextDiagnostic(form, preferredSectionId, includeRequired: true);

    internal WorkspaceActionableTarget? ResolveNextActionableTarget(
        DefinitionFormModel form,
        string? preferredSectionId,
        CorrectionPriority priority)
    {
        if (priority == CorrectionPriority.RequiredFirst)
        {
            WorkspaceActionableTarget? first = null;
            foreach (DefinitionDiagnostic missing in Validation.Diagnostics)
            {
                if (missing.Code != "value-required") continue;
                var target = ResolveActionableTarget(form, missing);
                if (target.SectionId == preferredSectionId) return target;
                first ??= target;
            }
            if (first is not null) return first;
        }
        DefinitionDiagnostic? diagnostic = SelectNextDiagnostic(form, preferredSectionId, priority != CorrectionPriority.ErrorsOnly);
        return diagnostic is null ? null : ResolveActionableTarget(form, diagnostic);
    }

    internal WorkspaceActionableTarget ResolveActionableTarget(DefinitionFormModel form, DefinitionDiagnostic diagnostic)
    {
        DefinitionPath literalPath = DiagnosticLiteralPath(form, diagnostic);
        string sectionId = _index.ResolveSection(literalPath)?.Id ?? (form.Sections.Count > 0 ? form.Sections[0].Id : string.Empty);
        string fieldId = literalPath.Segments.Count > 0 && _index.FieldIdsByName.TryGetValue(literalPath.Segments[0], out DefinitionFieldId? mappedFieldId)
                ? mappedFieldId.ToString()
                : diagnostic.FieldId;
        bool isBlockingError = diagnostic.Severity == DefinitionDiagnosticSeverity.Error
            && (diagnostic.Code != "value-required" || InputDiagnostics.Contains(diagnostic));
        bool canEdit = form.CanEdit(literalPath);
        return new WorkspaceActionableTarget
        {
            SectionId = sectionId,
            DefinitionPath = literalPath,
            FieldId = fieldId,
            Diagnostic = diagnostic,
            IsBlockingError = isBlockingError,
            CanEdit = canEdit
        };
    }

    private DefinitionPath DiagnosticLiteralPath(DefinitionFormModel form, DefinitionDiagnostic diagnostic)
    {
        if (FirstTarget(form, diagnostic) is { } target) return target;
        if (diagnostic.Location is { } location && form.TryCorrectionPath(diagnostic.FieldId, location, Validation, out IReadOnlyList<string> path))
            return diagnostic.FieldId.Length == 0 ? DefinitionPath.FromSegments(path) : form.DataPath(path);
        if (diagnostic.FieldId.Length == 0)
            return DefinitionPath.FromSegments(diagnostic.RelativePath);
        if (diagnostic.RelativePath.Count == 0 && _index.FindFieldId(diagnostic.FieldId) is { } id)
            return form.DataPath(_index.RootPaths[id]);
        return form.DataPath([diagnostic.FieldId, .. diagnostic.RelativePath]);
    }

    private DefinitionPath? FirstTarget(DefinitionFormModel form, DefinitionDiagnostic diagnostic)
    {
        DefinitionPath? firstTarget = null;
        foreach (DefinitionCorrectionLocation target in diagnostic.Targets)
        {
            if (target.InputRevision != form.InputRevision) continue;
            if (!form.TryCorrectionPath("", target, Validation, out IReadOnlyList<string> targetPath)) continue;
            DefinitionPath literal = DefinitionPath.FromSegments(targetPath);
            if (form.CanEdit(literal)) return literal;
            firstTarget ??= literal;
        }
        return firstTarget;
    }

    private DefinitionDiagnostic? SelectNextDiagnostic(DefinitionFormModel form, string? preferredSectionId, bool includeRequired)
    {
        DefinitionDiagnostic? first = InputDiagnostics.Count > 0 ? InputDiagnostics[0] : null;
        if (string.IsNullOrEmpty(preferredSectionId))
            return first ?? FirstValidationDiagnostic(includeRequired);

        foreach (DefinitionDiagnostic diagnostic in InputDiagnostics)
            if (SectionOf(form, diagnostic) == preferredSectionId) return diagnostic;

        return SelectPreferredValidation(form, preferredSectionId, includeRequired, first);
    }

    private DefinitionDiagnostic? SelectPreferredValidation(DefinitionFormModel form,
        string preferredSectionId, bool includeRequired, DefinitionDiagnostic? first)
    {
        DefinitionDiagnostic? firstRequired = null;
        foreach (DefinitionDiagnostic diagnostic in Validation.Diagnostics)
        {
            if (diagnostic.Severity == DefinitionDiagnosticSeverity.Warning) continue;
            if (diagnostic.Code == "value-required")
            {
                if (includeRequired) firstRequired ??= diagnostic;
                continue;
            }
            first ??= diagnostic;
            if (SectionOf(form, diagnostic) == preferredSectionId) return diagnostic;
        }
        if (firstRequired is null) return first;
        return RequiredInSection(form, preferredSectionId) ?? first ?? firstRequired;
    }

    private DefinitionDiagnostic? RequiredInSection(DefinitionFormModel form, string preferredSectionId)
    {
        foreach (DefinitionDiagnostic diagnostic in Validation.Diagnostics)
            if (diagnostic.Code == "value-required" && SectionOf(form, diagnostic) == preferredSectionId)
                return diagnostic;
        return null;
    }

    private string? SectionOf(DefinitionFormModel form, DefinitionDiagnostic diagnostic) =>
        _index.ResolveSection(DiagnosticLiteralPath(form, diagnostic))?.Id ?? (form.Sections.Count > 0 ? form.Sections[0].Id : null);

    private DefinitionDiagnostic? FirstValidationDiagnostic(bool includeRequired)
    {
        DefinitionDiagnostic? firstRequired = null;
        foreach (DefinitionDiagnostic diagnostic in Validation.Diagnostics)
        {
            if (diagnostic.Severity == DefinitionDiagnosticSeverity.Warning) continue;
            if (diagnostic.Code != "value-required") return diagnostic;
            if (includeRequired) firstRequired ??= diagnostic;
        }
        return firstRequired;
    }

    internal IReadOnlyList<DefinitionConstraintNotice> FieldConstraints(DefinitionPath path) =>
        _corrections.FieldConstraints(path);

    internal IReadOnlyList<DefinitionConstraintNotice> SectionConstraints(string id) =>
        _corrections.SectionConstraints(id);

    internal int ConstraintFingerprint(DefinitionPath path) => _corrections.ConstraintFingerprint(path);

    internal DefinitionNodeState? EditorState(IReadOnlyList<string> path) => _nodes.GetValueOrDefault(_index.DataPath(path));
    internal DefinitionNodeState? EditorState(DefinitionPath path) => _nodes.GetValueOrDefault(path);
    internal IReadOnlyList<DefinitionFieldCorrectionReason> CorrectionReasons(DefinitionPath path) =>
        _corrections.CorrectionReasons(path);
    internal bool NeedsCorrection(IReadOnlyList<string> path) =>
        NeedsCorrection(_index.DataPath(path));
    internal bool NeedsCorrection(DefinitionPath path) => _corrections.NeedsCorrection(path);
    internal bool HasRequiredDescendant(IReadOnlyList<string> path) =>
        HasRequiredDescendant(_index.DataPath(path));
    internal bool HasRequiredDescendant(DefinitionPath path) => _corrections.HasRequiredDescendant(path);
}
