namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Definitions;

/// <summary>Compares rendered coordinates and visible diagnostics independently of the form's input revision.</summary>
internal static class ConfigurationFieldRenderComparison
{
    internal static bool PathChangedFrom(string[] previous, IReadOnlyList<string> current)
    {
        if (previous.Length != current.Count) return true;
        for (int i = 0; i < previous.Length; i++)
            if (!string.Equals(a: previous[i], b: current[i], StringComparison.Ordinal)) return true;
        return false;
    }

    internal static bool SameDiagnosticsForField(string fieldId, DefinitionValidationResult? previous, DefinitionValidationResult? current)
    {
        IReadOnlyList<DefinitionDiagnostic> a = previous?.DiagnosticsForField(fieldId) ?? [];
        IReadOnlyList<DefinitionDiagnostic> b = current?.DiagnosticsForField(fieldId) ?? [];
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!SameDiagnostic(left: a[i], right: b[i])) return false;
        return true;
    }

    private static bool SameDiagnostic(DefinitionDiagnostic left, DefinitionDiagnostic right) =>
        string.Equals(a: left.Code, b: right.Code, StringComparison.Ordinal) &&
        string.Equals(a: left.FieldId, b: right.FieldId, StringComparison.Ordinal) &&
        SameStringList(left: left.RelativePath, right: right.RelativePath) &&
        SameLocationSegments(left: left.Location, right: right.Location);

    private static bool SameStringList(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (ReferenceEquals(objA: left, objB: right)) return true;
        if (left.Count != right.Count) return false;
        for (int i = 0; i < left.Count; i++)
        {
            if (!string.Equals(a: left[i], b: right[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static bool SameLocationSegments(DefinitionCorrectionLocation? left, DefinitionCorrectionLocation? right)
    {
        if (ReferenceEquals(objA: left, objB: right)) return true;
        if (left is null || right is null) return false;
        IReadOnlyList<DefinitionLocationSegment> a = left.Segments;
        IReadOnlyList<DefinitionLocationSegment> b = right.Segments;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!a[i].Equals(b[i]))
                return false;
        }
        return true;
    }
}
