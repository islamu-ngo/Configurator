namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;
using static Configurator.Core.Definitions.Authoring.AuthoringProjectTree;

/// <summary>Enriches included fields and root-owned dotenv outputs without weakening inherited sensitivity.</summary>
internal sealed class AuthoringProjectEnrichment(AuthoringProjectTree tree, CompositionMap root)
{
    private int _envLedger;
    internal Dictionary<string, HashSet<string>> EnvTargets { get; } = new(StringComparer.Ordinal);

    internal void Env(AuthoringProjectSource source, AuthoringProjectEdge edge)
    {
        var (name, output) = Destination(edge);
        var candidate = Import(source, edge, output);
        AddFields(candidate);
        AddBindings(candidate, name, output);
    }

    private (string Name, CompositionMap Output) Destination(AuthoringProjectEdge edge)
    {
        var outputs = tree.Map(Get(root, "outputs"));
        var named = edge.Selection.Output;
        if (named is null)
        {
            var destinations = outputs.Entries.Where(pair => IsRootDotenv(pair.Value)).Take(2).ToArray();
            if (destinations.Length == 1) named = destinations[0].Key;
        }
        if (named is null || Get(outputs, named) is not CompositionMap output || !IsRootDotenv(output))
            throw new AuthoringProjectException(CompositionFailureCode.InvalidDocument, edge.Span);
        return (named, output);
    }

    private static bool IsRootDotenv(CompositionNode node) => node is CompositionMap output
        && output.SourceSpan?.DocumentIndex == 0 && Get(output, "format") is CompositionScalar { Value: "dotenv" };

    private EnvSchemaCandidate Import(AuthoringProjectSource source, AuthoringProjectEdge edge, CompositionMap output)
    {
        var opts = edge.Selection;
        var dialect = Get(output, "environmentDialect") switch
        {
            CompositionScalar { Value: "docker-run" } => EnvironmentDestinationDialect.DockerRun,
            CompositionScalar { Value: "compose" } => EnvironmentDestinationDialect.Compose,
            _ => throw new AuthoringProjectException(CompositionFailureCode.InvalidDocument, edge.Span)
        };
        var policy = opts.OnUnsupported switch
        {
            "fail" => EnvSchemaUnsupportedPolicy.Fail,
            "manual-secret" => EnvSchemaUnsupportedPolicy.ManualSecret,
            _ => throw tree.Invalid()
        };
        var imported = EnvSchemaReader.ImportFragment(source.Bytes.AsMemory(),
            new(dialect, policy, EnvSchemaMetadata.Direct, Pick: opts.Pick, Omit: opts.Omit, DocumentOrdinal: source.Ordinal), tree.Budget, tree.Token);
        _envLedger = checked(_envLedger + imported.LocatedTransformations.Count);
        if (_envLedger > 4096) throw new AuthoringProjectException(CompositionFailureCode.LimitExceeded, tree.At);
        if (imported.Candidate is not { } candidate)
        {
            var failure = imported.Diagnostics[0];
            throw new AuthoringProjectException(failure.Code == "env-schema-limit" ? CompositionFailureCode.LimitExceeded :
                CompositionFailureCode.InvalidDocument, failure.Code == "env-schema-selection" ? edge.Span : Span(failure.Path));
        }
        return candidate;
    }

    private void AddFields(EnvSchemaCandidate candidate)
    {
        var schema = candidate.Configuration.GetProperty("properties");
        var config = tree.Map(Get(root, "configuration"));
        var fields = tree.Child(config, "properties");
        foreach (var field in candidate.Fields)
        {
            if (field.Derived) continue;
            tree.At = Span(field.Position);
            tree.Put(fields, field.Key, FromElement(schema.GetProperty(field.Key), 4));
            if (field.Required && tree.Required.Add(field.Key))
                tree.Append(tree.Items(config, "required"), String(field.Key));
        }
    }

    private void AddBindings(EnvSchemaCandidate candidate, string named, CompositionMap output)
    {
        if (!EnvTargets.TryGetValue(named, out var targets)) EnvTargets.Add(named, targets = new(StringComparer.Ordinal));
        if (candidate.Bindings.Count == 0) return;
        var bindingIntents = candidate.Outputs.GetProperty(".env").GetProperty("bindings");
        var locations = candidate.Fields.ToDictionary(field => field.Key, field => field.Position, StringComparer.Ordinal);
        foreach (var key in candidate.Bindings)
        {
            tree.At = Span(locations[key]);
            var intent = FromElement(bindingIntents.GetProperty(key), 5);
            if (!targets.Add(key)) throw tree.Conflict(intent);
            tree.Put(tree.Child(output, "bindings"), key, intent);
        }
    }

    private DefinitionSourceSpan Span(EnvSchemaPosition p) =>
        new(documentIndex: tree.At.DocumentIndex, startLine: p.Line, startColumn: p.Column, endLine: p.Line, endColumn: Math.Max(val1: p.Column + 1, val2: p.EndColumn));

    private CompositionNode FromElement(JsonElement value, int depth)
    {
        tree.Budget.Node(depth);
        tree.Token.ThrowIfCancellationRequested();
        if (value.ValueKind == JsonValueKind.Object)
        {
            var map = new CompositionMap(new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal)) { SourceSpan = tree.At };
            foreach (var pair in value.EnumerateObject())
            {
                tree.Budget.Scalar(pair.Name);
                tree.Put(map, pair.Name, FromElement(pair.Value, depth + 1));
            }
            return map;
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            var seq = new CompositionSequence(new List<CompositionNode>()) { SourceSpan = tree.At };
            foreach (var child in value.EnumerateArray()) tree.Append(seq, FromElement(child, depth + 1));
            return seq;
        }
        var kind = value.ValueKind switch
        {
            JsonValueKind.String => CompositionScalarKind.String,
            JsonValueKind.Number => CompositionScalarKind.JsonNumber,
            JsonValueKind.False or JsonValueKind.True => CompositionScalarKind.Boolean,
            JsonValueKind.Null => CompositionScalarKind.Null,
            _ => throw tree.Invalid()
        };
        var text = kind == CompositionScalarKind.String ? value.GetString() : kind == CompositionScalarKind.Null ? null : value.GetRawText();
        tree.Budget.Scalar(text);
        return new CompositionScalar(kind, text) { SourceSpan = tree.At };
    }

    private CompositionScalar String(string text)
    {
        tree.Budget.Node(1);
        tree.Budget.Scalar(text);
        return new(CompositionScalarKind.String, text) { SourceSpan = tree.At };
    }

    // Targets are instance pointers through literal properties, not schema paths, patterns or $ref expansion.
    internal void Augment(CompositionMap additions)
    {
        foreach (var (pointer, delta) in additions.Entries)
        {
            tree.At = delta.SourceSpan!.Value;
            var target = ResolveTarget(pointer, delta);
            Apply(target, tree.Map(delta));
        }
    }

    private readonly record struct AugmentationTarget(CompositionMap Field, CompositionMap Parent, string Key, int Floor);

    private AugmentationTarget ResolveTarget(string pointer, CompositionNode delta)
    {
        var segments = DefinitionPath.Parse(pointer).Segments;
        if (segments.Count == 0) throw tree.Invalid(delta);
        var field = tree.Map(Get(root, "configuration"));
        var parent = field;
        int floor = Floor(field);
        foreach (string segment in segments)
        {
            parent = field;
            field = tree.Map(Get(tree.Map(Get(parent, "properties")), segment));
            floor = Math.Max(val1: floor, val2: Floor(field));
        }
        if (field.SourceSpan?.DocumentIndex is not > 0) throw tree.Invalid(delta);
        return new(Field: field, Parent: parent, segments[^1], floor);
    }

    private void Apply(AugmentationTarget target, CompositionMap patch)
    {
        foreach (var (name, value) in patch.Entries)
        {
            if (name == "required")
            {
                if (value is not CompositionScalar { Kind: CompositionScalarKind.Boolean, Value: "true" })
                    throw tree.Invalid(value);
                var required = tree.Items(target.Parent, "required");
                if (!required.Entries.Any(n => tree.Text(n) == target.Key)) tree.Append(required, String(target.Key));
            }
            else if (name is "title" or "description") tree.Put(target.Field, name, value);
            else if (name == "x-configurator")
                Metadata(ext: tree.Child(target.Field, name), extra: tree.Map(value), target.Floor);
            else throw tree.Invalid(value);
        }
    }

    private void Metadata(CompositionMap ext, CompositionMap extra, int floor)
    {
        foreach (var (key, v) in extra.Entries)
        {
            if (key == "sensitivity")
            {
                int rank = Rank(tree.Text(v));
                if (rank < floor || Get(extra, "secret") is not null && rank != 2) throw tree.Invalid(v);
                Mutable(ext)[key] = v;
            }
            else if (key == "secret")
            {
                tree.Put(ext, key, v); // recipes are atomic; constrained existing recipes cannot be replaced
                if (Get(extra, "sensitivity") is null) Mutable(ext)["sensitivity"] = String("secret");
            }
            else if (key == "guidance") tree.Disjoint(target: tree.Child(ext, key), source: tree.Map(v));
            else if (key == "tags") AddTags(ext, v);
            else throw tree.Invalid(v);
        }
    }

    private void AddTags(CompositionMap ext, CompositionNode value)
    {
        var tags = tree.Items(ext, "tags");
        var seen = tags.Entries.Select(tree.Text).ToHashSet(StringComparer.Ordinal);
        foreach (var tag in tree.Seq(value).Entries)
        {
            if (!DefinitionTags.IsSlug(tree.Text(tag)) || !seen.Add(tree.Text(tag)) || seen.Count > DefinitionTags.MaximumCount)
                throw tree.Invalid(tag);
            tree.Append(tags, tag);
        }
    }

    private int Floor(CompositionMap field)
    {
        var ext = Get(field, "x-configurator") is { } node ? tree.Map(node) : null;
        return Get(field, "writeOnly") is CompositionScalar { Value: "true" } || ext is not null && Get(ext, "secret") is not null
            ? 2 : ext is not null && Get(ext, "sensitivity") is { } s ? Rank(tree.Text(s)) : 1;
    }

    private int Rank(string text) => text switch { "public" => 0, "sensitive" => 1, "secret" => 2, _ => throw tree.Invalid() };
}
