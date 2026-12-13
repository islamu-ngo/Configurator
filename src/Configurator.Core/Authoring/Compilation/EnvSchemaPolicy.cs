namespace Configurator.Core.Definitions.Authoring;

using static EnvSchemaReader;
using static EnvSchemaValues;

/// <summary>Resolves file defaults and transitive protection before any metadata is retained.</summary>
internal sealed class EnvSchemaPolicy(Work work)
{
    internal string Required { get; private set; } = "true";
    internal string? Selector { get; private set; }
    private bool _sensitive = true;
    private string? _publicPrefix;

    internal void ReadDefaults(List<Directive> root)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Directive directive in root)
        {
            if (!seen.Add(directive.Name))
                work.Refusal("env-schema-conflict", directive.At);
            else if (!ReadDefault(directive))
                work.Refusal("env-schema-root-option", directive.At);
            else
                work.Row(classification: "converted", code: "file-policy", directive.At);
        }
    }

    private bool ReadDefault(Directive directive)
    {
        switch (directive.Name)
        {
            case "defaultRequired" when directive.Argument is { Form: '\0', Quoted: false, Text: "true" or "false" or "infer" } value:
                Required = value.Text;
                return true;
            case "defaultSensitive":
                return ReadSensitivity(directive.Argument);
            case "currentEnv" when directive.Argument is { } selector && RefKey(selector) is { } key:
                Selector = key;
                return true;
            default:
                return false;
        }
    }

    private bool ReadSensitivity(Value? argument)
    {
        if (Flag(argument, out bool sensitive))
        {
            _sensitive = sensitive;
            return true;
        }
        if (argument is not { Text: "inferFromPrefix", Members: [{ Name: null, Value: { Form: '\0' } prefix }] }
            || prefix.Text.Length == 0 || !prefix.Text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            return false;
        _publicPrefix = prefix.Text;
        return true;
    }

    internal HashSet<string> ProtectedKeys(List<Item> items)
    {
        var inputs = items.GroupBy(item => item.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var protectedKeys = inputs.Values.Where(IsProtected).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (Item item in inputs.Values)
        {
            foreach (string read in Reads(item))
            {
                if (!inputs.ContainsKey(read)) continue;
                if (!dependents.TryGetValue(read, out var targets)) dependents[read] = targets = [];
                targets.Add(item.Key);
            }
        }
        var pending = new Queue<string>(protectedKeys);
        while (pending.TryDequeue(out string? controller))
            if (dependents.TryGetValue(controller, out var targets))
                foreach (string target in targets)
                    if (protectedKeys.Add(target)) pending.Enqueue(target);
        return protectedKeys;
    }

    private bool IsProtected(Item item)
    {
        if (item.Directives.Any(d => d.Name is "internal" or "sensitive") || IsProtectedSource(item.Formula))
            return true;
        if (item.Directives.Any(d => d.Name == "public")) return false;
        return _publicPrefix is null ? _sensitive : !item.Key.StartsWith(_publicPrefix, StringComparison.Ordinal);
    }

    private static bool IsProtectedSource(Value? formula) =>
        formula?.Text is "op" or "awsSecret" or "varlock" or "keychain" or "randomHex" or "randomString";

    // Both the protection pass and the classified binding pass charge the shared traversal budget.
    internal HashSet<string> Reads(Item item)
    {
        var reads = new HashSet<string>(StringComparer.Ordinal);
        if (!IsProtectedSource(item.Formula)) CollectReads(item.Formula, reads);
        foreach (Directive directive in item.Directives)
            if (directive.Name == "when") CollectReads(directive.Argument, reads);
        return reads;
    }

    private void CollectReads(Value? value, HashSet<string> reads)
    {
        if (value is null) return;
        work.Budget.ParserEvent();
        if (RefKey(value) is { } key) reads.Add(key);
        if (value.Text == "forEnv" && Selector is not null) reads.Add(Selector);
        foreach (var argument in value.Members ?? []) CollectReads(argument.Value, reads);
    }
}
