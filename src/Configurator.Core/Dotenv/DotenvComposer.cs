namespace Configurator.Core.Dotenv;

using Configurator.Core.Environment;

public static class DotenvComposer
{
    public static DotenvCompositionResult ComposeNoSecrets(
        EnvironmentCatalogue catalogue,
        EnvironmentActivationContext context,
        IEnumerable<DotenvEntry> suppliedEntries) =>
        Compose(catalogue, context, suppliedEntries, includeProtectedValues: false);

    public static DotenvCompositionResult ComposeWithSecrets(
        EnvironmentCatalogue catalogue,
        EnvironmentActivationContext context,
        IEnumerable<DotenvEntry> suppliedEntries) =>
        Compose(catalogue, context, suppliedEntries, includeProtectedValues: true);

    private static DotenvCompositionResult Compose(
        EnvironmentCatalogue catalogue,
        EnvironmentActivationContext context,
        IEnumerable<DotenvEntry> suppliedEntries,
        bool includeProtectedValues)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(suppliedEntries);
        DotenvEntry?[] supplied = suppliedEntries.Cast<DotenvEntry?>().ToArray();
        EnvironmentVariableDefinition[] relevant = catalogue.Relevant(context)
            .Where(item => item.Generation.Surfaces.HasFlag(EnvironmentGenerationSurface.Dotenv))
            .ToArray();
        var diagnostics = new List<EnvironmentDiagnostic>();
        var suppliedByKey = ResolveInputs(catalogue, relevant, supplied, diagnostics);
        var output = new List<DotenvEntry>();
        foreach (EnvironmentVariableDefinition definition in relevant)
        {
            suppliedByKey.TryGetValue(definition.Key, out DotenvEntry? suppliedEntry);
            DotenvEntry? entry = ComposeEntry(definition, suppliedEntry, includeProtectedValues, diagnostics);
            if (entry is not null) output.Add(entry);
        }

        var document = new DotenvDocument(output);
        DotenvReadinessResult readiness = DotenvReadiness.Evaluate(relevant, document);
        DotenvRenderResult validation = DotenvCodec.Render(document, finalNewline: true);
        diagnostics.AddRange(validation.Diagnostics);
        return new DotenvCompositionResult(document, readiness,
            diagnostics.OrderBy(item => item.Code, StringComparer.Ordinal).ThenBy(item => item.Key, StringComparer.Ordinal));
    }

    private static Dictionary<string, List<DotenvEntry>> GroupInputs(
        DotenvEntry?[] supplied, List<EnvironmentDiagnostic> diagnostics)
    {
        var groups = new Dictionary<string, List<DotenvEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (DotenvEntry? entry in supplied)
        {
            if (entry is null)
            {
                diagnostics.Add(new EnvironmentDiagnostic(
                    Code: "dotenv-input-null", Path: "$.inputs", Key: null, Category: "dotenv-composition"));
                continue;
            }
            if (!groups.TryGetValue(entry.Key, out List<DotenvEntry>? group))
            {
                group = [];
                groups.Add(entry.Key, group);
            }
            group.Add(entry);
        }
        return groups;
    }

    private static Dictionary<string, DotenvEntry> ResolveInputs(EnvironmentCatalogue catalogue,
        EnvironmentVariableDefinition[] relevant, DotenvEntry?[] supplied, List<EnvironmentDiagnostic> diagnostics)
    {
        var relevantByKey = relevant.ToDictionary(item => item.Key, StringComparer.Ordinal);
        var groups = GroupInputs(supplied, diagnostics);
        var suppliedByKey = new Dictionary<string, DotenvEntry>(StringComparer.Ordinal);
        foreach (List<DotenvEntry> group in groups.Values)
        {
            DotenvEntry first = group[0];
            if (group.Count > 1)
            {
                EnvironmentVariableDefinition? relevantDefinition = relevant.FirstOrDefault(definition =>
                    string.Equals(a: definition.Key, b: first.Key, StringComparison.OrdinalIgnoreCase));
                string code = group.Select(item => item.Key).Distinct(StringComparer.Ordinal).Count() == 1
                    ? "dotenv-input-duplicate-key"
                    : "dotenv-input-key-case-collision";
                if (relevantDefinition is not null) Add(diagnostics, code: code, key: relevantDefinition.Key);
                else diagnostics.Add(new EnvironmentDiagnostic(Code: code, Path: "$.inputs", Key: null, Category: "dotenv-composition"));
                continue;
            }

            EnvironmentVariableDefinition? known = catalogue.Lookup(first.Key);
            if (known is null)
            {
                diagnostics.Add(new EnvironmentDiagnostic(
                    Code: "dotenv-input-key-unknown", Path: "$.inputs", Key: null, Category: "dotenv-composition"));
                continue;
            }
            if (!relevantByKey.ContainsKey(first.Key))
            {
                Add(diagnostics, code: "dotenv-input-key-irrelevant", key: first.Key);
                continue;
            }
            suppliedByKey.Add(first.Key, first);
        }
        return suppliedByKey;
    }

    private static DotenvEntry? ComposeEntry(EnvironmentVariableDefinition definition,
        DotenvEntry? supplied, bool includeProtectedValues, List<EnvironmentDiagnostic> diagnostics)
    {
        bool isProtected = definition.Sensitivity != EnvironmentVariableSensitivity.Public;
        if (isProtected && !includeProtectedValues)
        {
            if (supplied is not null)
                Add(diagnostics, code: "dotenv-secret-input-forbidden", key: definition.Key);
        }
        else if (supplied is not null)
        {
            if (!ValidSuppliedEntry(supplied, isProtected))
                Add(diagnostics, code: "dotenv-input-provenance-invalid", key: definition.Key);
            else if (MatchesPublicDefault(definition, supplied))
                return null;
            else
            {
                var candidate = new DotenvEntry(key: definition.Key, value: supplied.Value, supplied.Kind,
                    isProtected, supplied.Provenance);
                if (DotenvCodec.Render(new DotenvDocument([candidate]), finalNewline: true).Succeeded)
                    return candidate;
                Add(diagnostics, code: "dotenv-input-value-invalid", key: definition.Key);
            }
        }
        return definition.Requirement == EnvironmentVariableRequirement.Required
            ? Placeholder(definition.Key, isProtected) : null;
    }

    private static bool MatchesPublicDefault(EnvironmentVariableDefinition definition, DotenvEntry supplied) =>
        definition.Sensitivity == EnvironmentVariableSensitivity.Public && definition.SafeDefault is not null
        && string.Equals(a: supplied.Value, b: definition.SafeDefault, StringComparison.Ordinal);

    private static bool ValidSuppliedEntry(DotenvEntry entry, bool isProtected)
    {
        if (string.IsNullOrEmpty(entry.Value) || entry.Kind == DotenvEntryKind.EmptyPlaceholder) return false;
        if (!isProtected)
            return entry.Kind == DotenvEntryKind.LocalHumanValue
                && entry.Provenance == DotenvProvenance.UserInput;
        return entry.Kind switch
        {
            DotenvEntryKind.LocalHumanValue => entry.Provenance == DotenvProvenance.UserInput,
            DotenvEntryKind.GeneratedValueReference => entry.Provenance == DotenvProvenance.Generated,
            _ => false,
        };
    }

    private static DotenvEntry Placeholder(string key, bool isSecret) =>
        new(key: key, value: null, DotenvEntryKind.EmptyPlaceholder, isSecret, DotenvProvenance.UserInput);

    private static void Add(List<EnvironmentDiagnostic> diagnostics, string code, string key) =>
        diagnostics.Add(new EnvironmentDiagnostic(Code: code, Path: "$.inputs", Key: key, Category: "dotenv-composition"));
}
