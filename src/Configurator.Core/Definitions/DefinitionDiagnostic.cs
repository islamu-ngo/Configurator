namespace Configurator.Core.Definitions;

public enum DefinitionDiagnosticSeverity { Error, Warning }

public sealed record DefinitionDiagnostic(string Code, string FieldId)
{
    public DefinitionDiagnostic(string code, string fieldId, DefinitionCorrectionLocation location)
        : this(code, fieldId)
    {
        ArgumentNullException.ThrowIfNull(location);
        RelativePath = Array.AsReadOnly(location.Segments.SelectMany(segment =>
            segment.Kind == DefinitionLocationSegmentKind.MapEntry
                ? new[] { "@entry", segment.Index!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                : new[] { segment.PropertyName
                    ?? segment.Index!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) }).ToArray());
        Location = location;
    }

    public DefinitionDiagnostic(string code, string fieldId, IReadOnlyList<string> relativePath)
        : this(code, fieldId)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        RelativePath = Array.AsReadOnly(relativePath.ToArray());
    }

    public IReadOnlyList<string> RelativePath { get; } = Array.Empty<string>();
    public DefinitionCorrectionLocation? Location { get; }
    public DefinitionDiagnosticSeverity Severity { get; init; }
    public string? ConstraintId { get; init; }
    public IReadOnlyList<DefinitionCorrectionLocation> Targets { get; internal init; } = [];
    public bool Equals(DefinitionDiagnostic? other) => other is not null &&
        Code == other.Code && FieldId == other.FieldId && RelativePath.SequenceEqual(other.RelativePath)
        && Equals(objA: Location, objB: other.Location) && Severity == other.Severity && ConstraintId == other.ConstraintId
        && Targets.SequenceEqual(other.Targets);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Code, StringComparer.Ordinal);
        hash.Add(FieldId, StringComparer.Ordinal);
        foreach (string segment in RelativePath) hash.Add(segment, StringComparer.Ordinal);
        hash.Add(Location);
        hash.Add(Severity);
        hash.Add(ConstraintId, StringComparer.Ordinal);
        foreach (DefinitionCorrectionLocation target in Targets) hash.Add(target);
        return hash.ToHashCode();
    }
    public override string ToString() => $"{Code}:{FieldId}";
}
