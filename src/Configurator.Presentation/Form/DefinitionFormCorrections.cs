namespace Configurator.Presentation;

using Configurator.Core.Definitions;

/// <summary>Indexes corrections by literal path, including promoted ancestors and cross-section constraints.</summary>
internal sealed class DefinitionFormCorrections
{
    private static readonly DefinitionPath s_emptyPath = DefinitionPath.FromSegments([]);
    private static readonly IReadOnlyList<DefinitionFieldCorrectionReason> s_requiredReason = [DefinitionFieldCorrectionReason.Required];
    private static readonly IReadOnlyList<DefinitionFieldCorrectionReason> s_typeReason = [DefinitionFieldCorrectionReason.Type];
    private static readonly IReadOnlyList<DefinitionFieldCorrectionReason> s_duplicateReason = [DefinitionFieldCorrectionReason.Duplicate];
    private static readonly IReadOnlyList<DefinitionFieldCorrectionReason> s_constraintReason = [DefinitionFieldCorrectionReason.Constraint];
    private readonly HashSet<DefinitionPath> _correctionPaths = [];
    private readonly HashSet<DefinitionPath> _promotionPaths = [];
    private readonly HashSet<DefinitionPath> _requiredPaths = [];
    private readonly Dictionary<DefinitionPath, IReadOnlyList<DefinitionFieldCorrectionReason>> _correctionReasonsBuilder = [];
    private readonly Dictionary<DefinitionPath, List<DefinitionConstraintNotice>> _fieldConstraints = [];
    private readonly Dictionary<string, List<DefinitionConstraintNotice>> _sectionConstraints = new(StringComparer.Ordinal);

    internal IEnumerable<DefinitionPath> CorrectionPaths => _correctionPaths;
    internal IEnumerable<DefinitionPath> PromotionPaths => _promotionPaths;
    internal IReadOnlyList<DefinitionFieldCorrectionReason> CorrectionReasons(DefinitionPath path) =>
        _correctionReasonsBuilder.TryGetValue(path, out IReadOnlyList<DefinitionFieldCorrectionReason>? list) ? list : [];
    internal bool NeedsCorrection(DefinitionPath path) => _correctionPaths.Contains(path);
    internal bool HasRequiredDescendant(DefinitionPath path) => _requiredPaths.Contains(path);

    internal IReadOnlyList<DefinitionConstraintNotice> FieldConstraints(DefinitionPath path) =>
        _fieldConstraints.TryGetValue(path, out var notices) ? notices.AsReadOnly() : [];

    internal IReadOnlyList<DefinitionConstraintNotice> SectionConstraints(string id) =>
        _sectionConstraints.TryGetValue(id, out var notices) ? notices.AsReadOnly() : [];

    internal int ConstraintFingerprint(DefinitionPath path)
    {
        if (!_fieldConstraints.TryGetValue(path, out var notices)) return 0;
        var hash = new HashCode();
        foreach (DefinitionConstraintNotice notice in notices)
        {
            hash.Add(notice.Id, StringComparer.Ordinal);
            hash.Add(notice.SchemaPath, StringComparer.Ordinal);
            hash.Add(notice.Severity);
        }
        return hash.ToHashCode();
    }

    internal void AddNode(DefinitionNodeState node, DefinitionPath literal)
    {
        if (node.IsActive && (node.HasError || node.IsObligation && node.IsMissing))
            AddPrefixes(literal, PrefixPurpose.Correction);
        if (node.IsActive && node.IsRequired)
            AddPrefixes(literal, PrefixPurpose.Required);
    }

    internal DefinitionPath AddInput(DefinitionFormModel form, DefinitionValidationResult validation, DefinitionDiagnostic diagnostic)
    {
        DefinitionPath literal = ResolveLocation(form, validation, diagnostic) ?? FallbackPath(form, diagnostic);
        AddPrefixes(literal, PrefixPurpose.PromotedCorrection);
        AddCorrectionReason(literal, diagnostic);
        return literal;
    }

    internal void AddDiagnostic(DefinitionFormModel form, DefinitionFormIndex index,
        DefinitionValidationResult validation, DefinitionDiagnostic diagnostic, DefinitionFormProgressTracker progress)
    {
        if (diagnostic.ConstraintId is not null)
        {
            AddConstraint(form, index, validation, diagnostic, progress);
            return;
        }

        DefinitionPath? literal = ResolveDiagnostic(form, index, validation, diagnostic);
        if (literal is not null)
        {
            if (diagnostic.Code != "value-required") AddPrefixes(literal, PrefixPurpose.PromotedCorrection);
            AddCorrectionReason(literal, diagnostic);
        }
        else if (diagnostic.Location is null && diagnostic.FieldId.Length == 0 && diagnostic.RelativePath.Count == 0)
            AddCorrectionReason(s_emptyPath, diagnostic);

        if (diagnostic.Code != "value-required")
            progress.AddInvalidPath(literal ?? FallbackPath(form, diagnostic));
    }

    private static DefinitionPath? ResolveDiagnostic(DefinitionFormModel form, DefinitionFormIndex index,
        DefinitionValidationResult validation, DefinitionDiagnostic diagnostic)
    {
        if (diagnostic.Location is { Segments.Count: 0 } && index.FindFieldId(diagnostic.FieldId) is { } id &&
            index.TryGetRootDataPath(id, out DefinitionPath? root))
            return root;
        return ResolveLocation(form, validation, diagnostic);
    }

    private static DefinitionPath? ResolveLocation(DefinitionFormModel form, DefinitionValidationResult validation,
        DefinitionDiagnostic diagnostic)
    {
        if (diagnostic.Location is { } location &&
            form.TryCorrectionPath(diagnostic.FieldId, location, validation, out IReadOnlyList<string> resolved))
            return diagnostic.FieldId.Length == 0 ? DefinitionPath.FromSegments(resolved) : form.DataPath(resolved);
        return null;
    }

    private static DefinitionPath FallbackPath(DefinitionFormModel form, DefinitionDiagnostic diagnostic) =>
        form.DataPath([diagnostic.FieldId, .. diagnostic.RelativePath]);

    private void AddConstraint(DefinitionFormModel form, DefinitionFormIndex index,
        DefinitionValidationResult validation, DefinitionDiagnostic diagnostic, DefinitionFormProgressTracker progress)
    {
        DefinitionConstraintNotice notice = form.DescribeConstraint(diagnostic, validation);
        var targets = ConstraintTargets(form, validation, diagnostic);
        var sections = new HashSet<string>(StringComparer.Ordinal);
        bool blocks = diagnostic.Severity == DefinitionDiagnosticSeverity.Error;

        // A blocking constraint counts once overall and once in each affected section.
        if (blocks) progress.AddTotalInvalidPath(targets.First());
        foreach (DefinitionPath target in targets)
        {
            AddFieldConstraint(target, notice, diagnostic, blocks);
            string? sectionId = index.ResolveSection(target)?.Id ?? (form.Sections.Count > 0 ? form.Sections[0].Id : null);
            if (sectionId is null || !sections.Add(sectionId)) continue;
            if (!_sectionConstraints.TryGetValue(sectionId, out var sectionNotices))
                _sectionConstraints.Add(sectionId, sectionNotices = []);
            sectionNotices.Add(notice);
            if (blocks) progress.AddSectionInvalidPath(sectionId, target);
        }
    }

    private static HashSet<DefinitionPath> ConstraintTargets(DefinitionFormModel form,
        DefinitionValidationResult validation, DefinitionDiagnostic diagnostic)
    {
        var targets = new HashSet<DefinitionPath>();
        foreach (DefinitionCorrectionLocation target in diagnostic.Targets)
            if (form.TryCorrectionPath("", target, validation, out IReadOnlyList<string> path))
                targets.Add(DefinitionPath.FromSegments(path));
        if (targets.Count == 0) targets.Add(ResolveLocation(form, validation, diagnostic) ?? s_emptyPath);
        return targets;
    }

    private void AddFieldConstraint(DefinitionPath target, DefinitionConstraintNotice notice,
        DefinitionDiagnostic diagnostic, bool blocks)
    {
        if (!_fieldConstraints.TryGetValue(target, out var notices))
            _fieldConstraints.Add(target, notices = []);
        notices.Add(notice);
        if (!blocks) return;
        AddPrefixes(target, PrefixPurpose.PromotedCorrection);
        AddCorrectionReason(target, diagnostic);
    }

    private static DefinitionFieldCorrectionReason Reason(DefinitionDiagnostic diagnostic) =>
        diagnostic.Code switch
        {
            "value-required" => DefinitionFieldCorrectionReason.Required,
            "input-type-invalid" or "value-type-invalid" => DefinitionFieldCorrectionReason.Type,
            "value-duplicate" => DefinitionFieldCorrectionReason.Duplicate,
            _ => DefinitionFieldCorrectionReason.Constraint
        };

    private void AddCorrectionReason(DefinitionPath path, DefinitionDiagnostic diagnostic)
    {
        DefinitionFieldCorrectionReason reason = Reason(diagnostic);
        if (!_correctionReasonsBuilder.TryGetValue(path, out IReadOnlyList<DefinitionFieldCorrectionReason>? existing))
        {
            _correctionReasonsBuilder.Add(path, reason switch
            {
                DefinitionFieldCorrectionReason.Required => s_requiredReason,
                DefinitionFieldCorrectionReason.Type => s_typeReason,
                DefinitionFieldCorrectionReason.Duplicate => s_duplicateReason,
                _ => s_constraintReason
            });
            return;
        }
        if (existing is List<DefinitionFieldCorrectionReason> mutable)
        {
            if (!mutable.Contains(reason)) mutable.Add(reason);
            return;
        }
        if (existing[0] == reason) return;
        _correctionReasonsBuilder[path] = new List<DefinitionFieldCorrectionReason>(2) { existing[0], reason };
    }

    private enum PrefixPurpose { Required, Correction, PromotedCorrection }

    private void AddPrefixes(DefinitionPath path, PrefixPurpose purpose)
    {
        for (int length = 0; length <= path.Segments.Count; length++)
        {
            DefinitionPath key;
            if (length == path.Segments.Count)
                key = path;
            else if (length == 0)
                key = s_emptyPath;
            else
            {
                var slice = new string[length];
                for (int i = 0; i < length; i++) slice[i] = path.Segments[i];
                key = DefinitionPath.FromSegments(slice);
            }
            if (purpose == PrefixPurpose.Required) _requiredPaths.Add(key);
            else _correctionPaths.Add(key);
            if (purpose == PrefixPurpose.PromotedCorrection) _promotionPaths.Add(key);
        }
    }
}
