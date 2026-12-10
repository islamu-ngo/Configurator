namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;

internal sealed partial class AuthoringProjectMerge
{
    private int _envLedger;

    private void Env(AuthoringProjectSource source, AuthoringProjectEdge edge)
    {
        var opts = edge.Selection;
        var outputs = Map(Get(_root, "outputs"));
        var named = opts.Output;
        if (named is null)
        {
            var destinations = outputs.Entries.Where(pair => pair.Value is CompositionMap o &&
                o.SourceSpan?.DocumentIndex == 0 && Get(o, "format") is CompositionScalar { Value: "dotenv" }).Take(2).ToArray();
            if (destinations.Length == 1) named = destinations[0].Key;
        }
        if (named is null || Get(outputs, named) is not CompositionMap output ||
            output.SourceSpan?.DocumentIndex != 0 || Get(output, "format") is not CompositionScalar { Value: "dotenv" })
            throw new AuthoringProjectException(CompositionFailureCode.InvalidDocument, edge.Span);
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
            _ => throw Invalid()
        };
        var imported = EnvSchemaReader.ImportFragment(source.Bytes.AsMemory(),
            new(dialect, policy, EnvSchemaMetadata.Direct, Pick: opts.Pick, Omit: opts.Omit, DocumentOrdinal: source.Ordinal), budget, token);
        _envLedger = checked(_envLedger + imported.LocatedTransformations.Count);
        if (_envLedger > 4096) throw new AuthoringProjectException(CompositionFailureCode.LimitExceeded, _at);
        if (imported.Candidate is not { } candidate)
        {
            var failure = imported.Diagnostics[0];
            throw new AuthoringProjectException(failure.Code == "env-schema-limit" ? CompositionFailureCode.LimitExceeded :
                CompositionFailureCode.InvalidDocument, failure.Code == "env-schema-selection" ? edge.Span : Span(failure.Path));
        }
        var schema = candidate.Configuration.GetProperty("properties");
        var config = Map(Get(_root, "configuration"));
        var fields = Child(config, "properties");
        foreach (var field in candidate.Fields)
        {
            if (field.Derived) continue;
            _at = Span(field.Position);
            Put(fields, field.Key, FromElement(schema.GetProperty(field.Key), 4));
            if (field.Required && _required.Add(field.Key))
                Append(Items(config, "required"), String(field.Key));
        }
        if (!_envTargets.TryGetValue(named, out var targets)) _envTargets.Add(named, targets = new(StringComparer.Ordinal));
        if (candidate.Bindings.Count == 0) return;
        var bindingIntents = candidate.Outputs.GetProperty(".env").GetProperty("bindings");
        var locations = candidate.Fields.ToDictionary(field => field.Key, field => field.Position, StringComparer.Ordinal);
        foreach (var key in candidate.Bindings)
        {
            _at = Span(locations[key]);
            var intent = FromElement(bindingIntents.GetProperty(key), 5);
            if (!targets.Add(key)) throw Conflict(intent);
            Put(Child(output, "bindings"), key, intent);
        }
    }

    private DefinitionSourceSpan Span(EnvSchemaPosition p) =>
        new(documentIndex: _ordinal, startLine: p.Line, startColumn: p.Column, endLine: p.Line, endColumn: Math.Max(val1: p.Column + 1, val2: p.EndColumn));

    private CompositionNode FromElement(JsonElement value, int depth)
    {
        budget.Node(depth);
        token.ThrowIfCancellationRequested();
        if (value.ValueKind == JsonValueKind.Object)
        {
            var map = new CompositionMap(new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal)) { SourceSpan = _at };
            foreach (var pair in value.EnumerateObject())
            {
                budget.Scalar(pair.Name);
                Put(map, pair.Name, FromElement(pair.Value, depth + 1));
            }
            return map;
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            var seq = new CompositionSequence(new List<CompositionNode>()) { SourceSpan = _at };
            foreach (var child in value.EnumerateArray()) Append(seq, FromElement(child, depth + 1));
            return seq;
        }
        var kind = value.ValueKind switch
        {
            JsonValueKind.String => CompositionScalarKind.String,
            JsonValueKind.Number => CompositionScalarKind.JsonNumber,
            JsonValueKind.False or JsonValueKind.True => CompositionScalarKind.Boolean,
            JsonValueKind.Null => CompositionScalarKind.Null,
            _ => throw Invalid()
        };
        var text = kind == CompositionScalarKind.String ? value.GetString() : kind == CompositionScalarKind.Null ? null : value.GetRawText();
        budget.Scalar(text);
        return new CompositionScalar(kind, text) { SourceSpan = _at };
    }

    private CompositionScalar String(string text)
    {
        budget.Node(1);
        budget.Scalar(text);
        return new(CompositionScalarKind.String, text) { SourceSpan = _at };
    }

    // Targets are instance pointers through literal properties, not schema paths, patterns or $ref expansion.
    private void Augment(CompositionMap additions)
    {
        foreach (var (pointer, delta) in additions.Entries)
        {
            _at = delta.SourceSpan!.Value;
            var segments = DefinitionPath.Parse(pointer).Segments;
            if (segments.Count == 0) throw Invalid(delta);
            var field = Map(Get(_root, "configuration"));
            var parent = field;
            int floor = Floor(field);
            foreach (string segment in segments)
            {
                parent = field;
                field = Map(Get(Map(Get(parent, "properties")), segment));
                floor = Math.Max(val1: floor, val2: Floor(field));
            }
            if (field.SourceSpan?.DocumentIndex is not > 0) throw Invalid(delta);
            var patch = Map(delta);
            foreach (var (name, value) in patch.Entries)
            {
                if (name == "required")
                {
                    if (value is not CompositionScalar { Kind: CompositionScalarKind.Boolean, Value: "true" })
                        throw Invalid(value);
                    var required = Items(parent, "required");
                    if (!required.Entries.Any(n => Text(n) == segments[^1])) Append(required, String(segments[^1]));
                }
                else if (name is "title" or "description") Put(field, name, value);
                else if (name == "x-configurator")
                {
                    var ext = Child(field, name);
                    var extra = Map(value);
                    foreach (var (key, v) in extra.Entries)
                    {
                        if (key == "sensitivity")
                        {
                            int rank = Rank(Text(v));
                            if (rank < floor || Get(extra, "secret") is not null && rank != 2) throw Invalid(v);
                            Mutable(ext)[key] = v;
                        }
                        else if (key == "secret")
                        {
                            Put(ext, key, v); // recipes are atomic; constrained existing recipes cannot be replaced
                            if (Get(extra, "sensitivity") is null) Mutable(ext)["sensitivity"] = String("secret");
                        }
                        else if (key == "guidance") Disjoint(target: Child(ext, key), source: Map(v));
                        else if (key == "tags")
                        {
                            var tags = Items(ext, key);
                            var seen = tags.Entries.Select(Text).ToHashSet(StringComparer.Ordinal);
                            foreach (var tag in Seq(v).Entries)
                            {
                                if (!DefinitionTags.IsSlug(Text(tag)) || !seen.Add(Text(tag)) || seen.Count > DefinitionTags.MaximumCount)
                                    throw Invalid(tag);
                                Append(tags, tag);
                            }
                        }
                        else throw Invalid(v);
                    }
                }
                else throw Invalid(value);
            }
        }
    }

    private int Floor(CompositionMap field)
    {
        var ext = Get(field, "x-configurator") is { } node ? Map(node) : null;
        return Get(field, "writeOnly") is CompositionScalar { Value: "true" } || ext is not null && Get(ext, "secret") is not null
            ? 2 : ext is not null && Get(ext, "sensitivity") is { } s ? Rank(Text(s)) : 1;
    }

    private int Rank(string text) => text switch { "public" => 0, "sensitive" => 1, "secret" => 2, _ => throw Invalid() };
}
