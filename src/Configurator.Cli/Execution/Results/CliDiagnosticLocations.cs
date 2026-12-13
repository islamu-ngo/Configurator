namespace Configurator.Cli.Execution.Results;

internal static class CliDiagnosticLocations
{
    internal static CliMachineSourceLocation? Source(CliMachineSourceLocation? source)
    {
        if (source is null) return null;
        if (source.DocumentIndex is < 0 or > 4095 || source.StartLine < 1 || source.StartColumn < 1
            || source.EndLine < source.StartLine || source.EndColumn < 1
            || source.EndLine == source.StartLine && source.EndColumn < source.StartColumn) return null;
        return source with { SchemaPath = SchemaPath(source.SchemaPath) };
    }

    private static string SchemaPath(string path)
    {
        string root = path.Length == 0 ? "" : path[0] != '/' ? "invalid" : path.Split('/', 3)[1];
        bool knownRoot = root is "" or "$schema" or "schemaVersion" or "profile" or "identity" or "familyId"
            or "revision" or "project" or "applicationVersions" or "entryPoints" or "locales" or "requiredCapabilities"
            or "configuration" or "outputs" or "artifacts" or "presentation" or "localization" or "annotations";
        if (!knownRoot || path.Length > 0 && path[0] != '/') path = "";
        while (path.Length > 256 || path.Any(char.IsControl))
        {
            int separator = path.LastIndexOf('/');
            path = separator < 0 ? "" : path[..separator];
        }
        return path;
    }

    internal static System.Collections.ObjectModel.ReadOnlyCollection<CliMachineCorrectionLocation>? Targets(CliMachineDiagnostic diagnostic)
    {
        var targets = new List<CliMachineCorrectionLocation>();
        if (diagnostic.Targets is { } declaredTargets)
        {
            foreach (CliMachineCorrectionLocation target in declaredTargets.Take(16))
                if (Correction(target) is { } bounded && bounded.Segments.Count == target.Segments.Count)
                    targets.Add(bounded);
        }
        return targets.Count == 0 ? null : targets.AsReadOnly();
    }

    internal static CliMachineCorrectionLocation? Correction(CliMachineCorrectionLocation? correction)
    {
        if (correction is null || correction.InputRevision < 0 || correction.FieldId.Length > 128
            || correction.FieldId.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '_')))
            return null;
        return LimitSegments(correction);
    }

    private static CliMachineCorrectionLocation LimitSegments(CliMachineCorrectionLocation correction)
    {
        var segments = new List<CliMachineLocationSegment>();
        int characters = 0;
        foreach (CliMachineLocationSegment segment in correction.Segments.Take(32))
        {
            if (segment.Kind == "property" && segment.PropertyName is { } name && segment.Index is null
                && name.Length <= 256 - characters)
            {
                characters += name.Length;
                segments.Add(segment);
            }
            else if (segment.Kind is "arrayRow" or "mapEntry" && segment.PropertyName is null
                && segment.Index is >= 0 and <= 4095) segments.Add(segment);
            else break;
        }
        return correction with { Segments = segments.AsReadOnly() };
    }
}
