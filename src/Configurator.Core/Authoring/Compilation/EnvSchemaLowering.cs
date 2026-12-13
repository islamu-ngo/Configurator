namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using static EnvSchemaReader;

internal static class EnvSchemaLowering
{
    internal static EnvSchemaImportResult Lower(List<Directive> root, List<Item> items,
        EnvSchemaImportOptions options, Work work, bool project, CancellationToken cancellationToken)
    {
        var policy = new EnvSchemaPolicy(work);
        policy.ReadDefaults(root);
        HashSet<string> protectedKeys = policy.ProtectedKeys(items);
        var classified = new List<EnvSchemaColumn>(items.Count);
        foreach (Item item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var field = new EnvSchemaFieldLowering(item, policy, work);
            classified.Add(field.Classify(options, project: project, protectedKey: protectedKeys.Contains(item.Key)));
        }

        var all = classified.GroupBy(column => column.Field.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        CheckReferences(root, policy.Selector, classified, all, work);
        if (work.Errors.Count == 0 && classified.Any(RequiresBindingProof))
            ProveBindings(classified, work);
        if (work.Errors.Count != 0) return work.Finish(null);

        var selection = new Selection(all, work);
        selection.Resolve(options, project);
        if (work.Errors.Count != 0) return work.Finish(null);
        return Project(classified, selection, options, work, project);
    }

    private static void CheckReferences(List<Directive> root, string? selector, List<EnvSchemaColumn> classified,
        Dictionary<string, EnvSchemaColumn> all, Work work)
    {
        if (selector is not null && (!all.TryGetValue(selector, out var selected) ||
            selected.Field.Type != "string" || !selected.IsInput))
            work.Refusal("env-schema-selector", root.First(d => d.Name == "currentEnv").At);
        foreach (EnvSchemaColumn column in classified)
            foreach (string read in column.Reads)
                if (!all.TryGetValue(read, out var source) || !source.IsInput)
                    work.Refusal("env-schema-reference", column.Field.Position);
    }

    private static bool RequiresBindingProof(EnvSchemaColumn column) =>
        column.Reads.Count != 0 || column.Binding.ContainsKey("when") || column.Field.Derived;

    private static void ProveBindings(List<EnvSchemaColumn> classified, Work work)
    {
        var proofProperties = new JsonObject();
        foreach (EnvSchemaColumn column in classified)
            if (column.IsInput)
                proofProperties.Add(column.Field.Key, column.Schema.DeepClone());
        try
        {
            using var proof = JsonDocument.Parse(new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["properties"] = proofProperties
            }.ToJsonString());
            var capabilities = new SortedSet<string>(StringComparer.Ordinal);
            var compiled = DefinitionNodeReader.Read(proof.RootElement, capabilities, publicAncestors: true,
                proof.RootElement, [], work.Budget, 1);
            DefinitionAdmission.ValidateApplicability(compiled, capabilities);
            foreach (EnvSchemaColumn column in classified)
                ProveBinding(column, compiled, capabilities, work);
        }
        catch (DefinitionException) { work.Refusal("env-schema-condition", new() { Line = 1, Column = 1 }); }
    }

    private static void ProveBinding(EnvSchemaColumn column, DefinitionNode compiled,
        SortedSet<string> capabilities, Work work)
    {
        try
        {
            using var descriptor = JsonDocument.Parse(column.Binding.ToJsonString());
            if (descriptor.RootElement.TryGetProperty("derive", out var expression))
                DefinitionStringExpression.Read(expression).Bind(compiled);
            if (descriptor.RootElement.TryGetProperty("when", out var predicate))
                DefinitionAdmission.ValidateCondition(predicate, compiled, capabilities);
        }
        catch (DefinitionException) { work.Refusal("env-schema-expression", column.Field.Position); }
    }

    private static EnvSchemaImportResult Project(List<EnvSchemaColumn> classified, Selection selection,
        EnvSchemaImportOptions options, Work work, bool project)
    {
        var properties = new JsonObject();
        var must = new JsonArray();
        var fields = ImmutableArray.CreateBuilder<EnvSchemaField>();
        var bindings = new JsonObject();
        foreach (var (field, node, intent, reads) in classified)
        {
            if (!selection.Includes(field))
            {
                work.Row(classification: "discarded", code: field.Internal ? "internal" : "selection", field.Position);
                continue;
            }
            if (reads.Any(selection.ExcludesReference))
                work.Refusal("env-schema-reference", field.Position);
            if (selection.Binds(field))
            {
                if (bindings.Count == 1024) throw new CompositionException(CompositionFailureCode.LimitExceeded);
                bindings.Add(field.Key, intent);
            }
            if (!field.Derived) properties.Add(field.Key, node);
            fields.Add(field);
            if (field.Required) must.Add(field.Key);
        }
        var configuration = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
            ["required"] = must,
            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
        };
        if (!project) ProveConfiguration(configuration, work);
        return work.Finish(new(configuration, fields.ToImmutable(), bindings, options));
    }

    private static void ProveConfiguration(JsonObject configuration, Work work)
    {
        try
        {
            using var proof = JsonDocument.Parse(configuration.ToJsonString());
            _ = DefinitionNodeReader.Read(proof.RootElement, new SortedSet<string>(StringComparer.Ordinal),
                publicAncestors: true, proof.RootElement, new HashSet<string>(StringComparer.Ordinal), work.Budget, 1);
        }
        catch (DefinitionException) { work.Refusal("env-schema-admission", new() { Line = 1, Column = 1 }); }
    }

    private sealed class Selection(Dictionary<string, EnvSchemaColumn> all, Work work)
    {
        private readonly HashSet<string> _declared = all.Keys.ToHashSet(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _tagIndex = new(StringComparer.Ordinal);
        private HashSet<string>? _pick;
        private HashSet<string>? _omit;
        private HashSet<string>? _bind;

        internal void Resolve(EnvSchemaImportOptions options, bool project)
        {
            foreach (EnvSchemaColumn column in all.Values)
                foreach (string tag in column.Field.Tags)
                {
                    if (!_tagIndex.TryGetValue(tag, out var matches)) _tagIndex.Add(tag, matches = []);
                    matches.Add(column.Field.Key);
                }
            _pick = Expand(options.Pick, project);
            _omit = Expand(options.Omit, project);
            _bind = Expand(options.Bind, allowTags: false);
        }

        internal bool Includes(EnvSchemaField field) => !field.Internal &&
            (_pick is null || _pick.Contains(field.Key)) && _omit?.Contains(field.Key) != true;

        internal bool ExcludesReference(string key) => !Includes(all[key].Field);
        internal bool Binds(EnvSchemaField field) => _bind is null || _bind.Contains(field.Key);

        private HashSet<string>? Expand(IReadOnlyList<string>? selection, bool allowTags)
        {
            if (selection is null) return null;
            if (selection.Count > CompositionLimits.DefaultMappingEntries)
                throw new CompositionException(CompositionFailureCode.LimitExceeded);
            var result = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in selection)
                if (!seen.Add(key) || !TryInclude(key, selection.Count, allowTags, result))
                    work.Refusal("env-schema-selection", new() { Line = 1, Column = 1 });
            return result;
        }

        private bool TryInclude(string key, int count, bool allowTags, HashSet<string> result)
        {
            if (allowTags && key == "*" && count == 1) result.UnionWith(_declared);
            else if (allowTags && key.StartsWith('#') && _tagIndex.TryGetValue(key[1..], out var matches))
                result.UnionWith(matches);
            else if (_declared.Contains(key)) result.Add(key);
            else return false;
            return true;
        }
    }
}
