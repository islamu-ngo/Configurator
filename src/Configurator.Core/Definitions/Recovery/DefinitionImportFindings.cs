namespace Configurator.Core.Definitions;

using Configurator.Core.Composition;

internal sealed class DefinitionImportFindings(PreparationDefinition definition, string artifactId, DefinitionImportWork work)
{
    private readonly HashSet<DefinitionDiagnostic> _reported = [];
    private readonly Dictionary<string, FieldDefinition> _fields = definition.Fields.ToDictionary(field => field.Id.ToString(), StringComparer.Ordinal);
    private readonly string _artifact = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId)?.Id ?? "";

    internal List<DefinitionImportFinding> Findings { get; } = [];
    internal DefinitionImportEvidence? Evidence { get; set; }
    internal bool Inventory { get; set; } = true;
    internal bool Coverage { get; set; } = true;
    internal bool Autofill { get; set; }
    internal bool Retained { get; set; }
    internal string? Refusal { get; set; }

    internal void Record(DefinitionImportFinding finding)
    {
        work.Visit();
        Add(finding);
    }

    internal async ValueTask RecordAsync(DefinitionImportFinding finding)
    {
        await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        Add(finding);
    }

    private void Add(DefinitionImportFinding finding)
    {
        if (Findings.Count == CompositionLimits.DefaultSequenceEntries)
            throw new DefinitionException(DefinitionDiagnosticCodes.AssessmentLimit);
        Findings.Add(finding);
    }

    internal DiagnosticFinding? Describe(DefinitionDiagnostic diagnostic)
    {
        if (!_reported.Add(diagnostic)) return null;
        var kind = Classify(diagnostic);
        if (kind == DefinitionImportFindingKind.Unassessed) Coverage = false;
        if (diagnostic.Code == "validation-limit") Inventory = false;
        _fields.TryGetValue(diagnostic.FieldId, out FieldDefinition? field);
        IReadOnlyList<DefinitionLocationSegment> segments = diagnostic.Location?.Segments ?? [];
        var safe = new List<string>();
        foreach (DefinitionLocationSegment segment in segments)
        {
            if (segment.Kind != DefinitionLocationSegmentKind.Property) break;
            safe.Add(segment.PropertyName!);
        }
        return new()
        {
            Kind = kind,
            Code = diagnostic.Code,
            Root = DefinitionPath.FromSegments(field is null ? [] : [field.Name]),
            Segments = segments,
            Schema = field is null ? null : new(field.Id, safe)
        };
    }

    private static DefinitionImportFindingKind Classify(DefinitionDiagnostic diagnostic) =>
        diagnostic.Severity == DefinitionDiagnosticSeverity.Warning
            ? DefinitionImportFindingKind.Advisory : diagnostic.Code switch
            {
                "value-required" => DefinitionImportFindingKind.MissingRequired,
                "value-unobserved" or "condition-unobserved" or "value-partially-observed" or "validation-limit" =>
                    DefinitionImportFindingKind.Unassessed,
                _ => DefinitionImportFindingKind.InvalidSuppliedValue
            };

    internal void Exhaust()
    {
        Inventory = false;
        Coverage = false;
        Refusal = DefinitionDiagnosticCodes.AssessmentLimit;
    }

    internal DefinitionImportInspection.Result Terminal(string code, DefinitionImportCompatibility compatibility) =>
        new(artifactId: _artifact, code: code, compatibility, completed: false, coverage: false, inventory: true,
            autofill: false, [], work, null, code);

    internal DefinitionImportInspection.Result Complete()
    {
        bool changes = Findings.Any(item => item.Kind is DefinitionImportFindingKind.MissingRequired
            or DefinitionImportFindingKind.InvalidSuppliedValue or DefinitionImportFindingKind.UnrecognizedInput
            or DefinitionImportFindingKind.StructuralOutputChange);
        DefinitionImportCompatibility compatibility = changes ? DefinitionImportCompatibility.ChangesRequired
            : !Coverage || !Inventory ? DefinitionImportCompatibility.Incomplete : DefinitionImportCompatibility.Compatible;
        string code = compatibility switch
        {
            DefinitionImportCompatibility.ChangesRequired => "changes-required",
            DefinitionImportCompatibility.Incomplete => "assessment-incomplete",
            _ => "compatible"
        };
        return new(artifactId: _artifact, code: code, compatibility, completed: true, coverage: Coverage && Inventory,
            inventory: Inventory, autofill: Autofill && Inventory, Findings, work, Evidence, Refusal);
    }

    internal sealed record DiagnosticFinding
    {
        internal required DefinitionImportFindingKind Kind { get; init; }
        internal required string Code { get; init; }
        internal required DefinitionPath Root { get; init; }
        internal required IReadOnlyList<DefinitionLocationSegment> Segments { get; init; }
        internal required DefinitionImportSchemaLocation? Schema { get; init; }

        internal DefinitionImportFinding At(DefinitionImportSourceLocation? source) => new(Kind, Code, source, Schema);
    }
}
