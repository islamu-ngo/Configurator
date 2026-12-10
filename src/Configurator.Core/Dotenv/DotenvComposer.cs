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
        var relevantByKey = relevant.ToDictionary(item => item.Key, StringComparer.Ordinal);
        var diagnostics = new List<EnvironmentDiagnostic>();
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

        var suppliedByKey = new Dictionary<string, DotenvEntry>(StringComparer.Ordinal);
        foreach (List<DotenvEntry> group in groups.Values)
        {
            DotenvEntry first = group[0];
            EnvironmentVariableDefinition? relevantDefinition = relevant.FirstOrDefault(definition =>
                string.Equals(a: definition.Key, b: first.Key, StringComparison.OrdinalIgnoreCase));
            if (group.Count > 1)
            {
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

        var output = new List<DotenvEntry>();
        foreach (EnvironmentVariableDefinition definition in relevant)
        {
            bool isProtected = definition.Sensitivity != EnvironmentVariableSensitivity.Public;
            suppliedByKey.TryGetValue(definition.Key, out DotenvEntry? suppliedEntry);
            if (isProtected && !includeProtectedValues)
            {
                if (suppliedEntry is not null)
                    Add(diagnostics, code: "dotenv-secret-input-forbidden", key: definition.Key);
                if (definition.Requirement == EnvironmentVariableRequirement.Required)
                    output.Add(Placeholder(definition.Key, isSecret: true));
                continue;
            }

            if (suppliedEntry is not null)
            {
                if (!ValidSuppliedEntry(suppliedEntry, isProtected))
                {
                    Add(diagnostics, code: "dotenv-input-provenance-invalid", key: definition.Key);
                    if (definition.Requirement == EnvironmentVariableRequirement.Required)
                        output.Add(Placeholder(definition.Key, isProtected));
                    continue;
                }
                if (!isProtected && definition.SafeDefault is not null
                    && string.Equals(a: suppliedEntry.Value, b: definition.SafeDefault, StringComparison.Ordinal))
                    continue;
                var candidate = new DotenvEntry(key: definition.Key, value: suppliedEntry.Value, suppliedEntry.Kind,
                    isProtected, suppliedEntry.Provenance);
                if (!DotenvCodec.Render(new DotenvDocument([candidate]), finalNewline: true).Succeeded)
                {
                    Add(diagnostics, code: "dotenv-input-value-invalid", key: definition.Key);
                    if (definition.Requirement == EnvironmentVariableRequirement.Required)
                        output.Add(Placeholder(definition.Key, isProtected));
                    continue;
                }
                output.Add(candidate);
                continue;
            }

            if (definition.Requirement == EnvironmentVariableRequirement.Required)
                output.Add(Placeholder(definition.Key, isProtected));
        }

        var document = new DotenvDocument(output);
        DotenvReadinessResult readiness = DotenvReadiness.Evaluate(relevant, document);
        DotenvRenderResult validation = DotenvCodec.Render(document, finalNewline: true);
        diagnostics.AddRange(validation.Diagnostics);
        return new DotenvCompositionResult(document, readiness,
            diagnostics.OrderBy(item => item.Code, StringComparer.Ordinal).ThenBy(item => item.Key, StringComparer.Ordinal));
    }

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
