namespace Configurator.Core.Dotenv;

using Configurator.Core.Environment;

public static class DotenvReadiness
{
    public static DotenvReadinessResult Evaluate(
        EnvironmentCatalogue catalogue,
        EnvironmentActivationContext context,
        DotenvDocument document)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(context);
        return Evaluate(catalogue.Relevant(context), document);
    }

    public static DotenvReadinessResult Evaluate(
        IEnumerable<EnvironmentVariableDefinition> relevantDefinitions,
        DotenvDocument document)
    {
        ArgumentNullException.ThrowIfNull(relevantDefinitions);
        ArgumentNullException.ThrowIfNull(document);
        EnvironmentVariableDefinition[] relevant = relevantDefinitions.ToArray();
        var diagnostics = new List<EnvironmentDiagnostic>();
        var entries = IndexEntries(document, diagnostics);
        var missing = new List<string>();
        var blocked = new List<string>();
        foreach (EnvironmentVariableDefinition definition in relevant)
        {
            if (definition.Requirement != EnvironmentVariableRequirement.Required) continue;
            bool isProtected = definition.Sensitivity != EnvironmentVariableSensitivity.Public;
            bool present = entries.TryGetValue(definition.Key, out DotenvEntry? entry)
                && ValidRequiredState(entry, isProtected);
            if (present) continue;
            if (entry is not null && entry.Kind != DotenvEntryKind.EmptyPlaceholder)
                diagnostics.Add(new EnvironmentDiagnostic(
                    Code: "dotenv-entry-state-invalid", Path: "$.readiness", Key: definition.Key, Category: "dotenv-readiness"));
            if (isProtected) blocked.Add(definition.Key);
            else missing.Add(definition.Key);
        }
        DotenvReadinessState state = blocked.Count > 0
            ? DotenvReadinessState.Blocked
            : missing.Count > 0 ? DotenvReadinessState.Incomplete : DotenvReadinessState.Ready;
        return new DotenvReadinessResult(state, missing: missing, blocked: blocked, diagnostics);
    }

    private static Dictionary<string, DotenvEntry?> IndexEntries(DotenvDocument document,
        List<EnvironmentDiagnostic> diagnostics)
    {
        var entries = new Dictionary<string, DotenvEntry?>(StringComparer.Ordinal);
        foreach (DotenvEntry? entry in document.Entries)
        {
            if (entry is null)
            {
                diagnostics.Add(new EnvironmentDiagnostic(
                    Code: "dotenv-entry-state-invalid", Path: "$.readiness", Key: null, Category: "dotenv-readiness"));
                continue;
            }
            if (!entries.TryAdd(entry.Key, entry)) entries[entry.Key] = null;
        }
        return entries;
    }

    private static bool ValidRequiredState(DotenvEntry? entry, bool isProtected)
    {
        if (entry is null || string.IsNullOrEmpty(entry.Value)) return false;
        if (!isProtected)
            return !entry.IsSecret
                && entry.Kind == DotenvEntryKind.LocalHumanValue
                && entry.Provenance == DotenvProvenance.UserInput;
        return entry.IsSecret && entry.Kind switch
        {
            DotenvEntryKind.LocalHumanValue => entry.Provenance == DotenvProvenance.UserInput,
            DotenvEntryKind.GeneratedValueReference => entry.Provenance == DotenvProvenance.Generated,
            _ => false,
        };
    }
}
