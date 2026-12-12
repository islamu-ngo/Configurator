namespace Configurator.Core.Tests.Definitions.Authoring;

using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

internal sealed class AuthoringProjectMergeTests
{
    private const string Native = """
        configuration:
          properties:
            zebra:
              type: string
              x-configurator:
                sensitivity: public
          required: [zebra]
        """;
    private const string Env = "# @public @tag(group)\nALPHA=\n# @tag(group)\nSECRET=\n# @public\nREST=value\n";
    private static readonly AuthoringProjectSelection Selection = new("app.env", Pick: ["ALPHA", "#group"], Omit: ["SECRET"], "fail");

    [Test]
    public async Task MixedSourcesApplyRootOrderAndAugmentWithOriginalEnvCoordinates()
    {
        var root = Root();
        root["configuration"]!["x-configurator"]!["propertyOrder"] = new JsonArray("ALPHA", "zebra");
        root["augment"] = JsonNode.Parse("""{"/ALPHA":{"title":"Field","x-configurator":{"tags":["ops"],"sensitivity":"sensitive"},"required":true}}""");
        var definition = Merge(root, native: Native, env: Env, Selection);
        await Assert.That(definition.Preparation.Configuration.Properties.Keys.ToHashSet().SetEquals(["ALPHA", "zebra"])).IsTrue();
        await Assert.That(definition.Preparation.Configuration.Keywords.GetProperty("x-configurator").GetProperty("propertyOrder")[0].GetString()).IsEqualTo("ALPHA");
        var alpha = definition.Preparation.Configuration.Properties["ALPHA"].Keywords;
        await Assert.That(alpha.GetProperty("x-configurator").GetProperty("tags")[0].GetString()).IsEqualTo("ops");
        await Assert.That(definition.Preparation.SourceMap.TryGetSpan("/configuration/properties/ALPHA", out var span)).IsTrue();
        await Assert.That((span.DocumentIndex, span.StartLine)).IsEqualTo((2, 2));
        await Assert.That(definition.Preparation.SourceMap.TryGetSpan("/configuration/properties/zebra", out span)).IsTrue();
        await Assert.That(span.DocumentIndex).IsEqualTo(1);
        await Assert.That(definition.Document.TryGetProperty("augment", out _)).IsFalse();
    }

    [Test]
    [Arguments("omitted-invalid", 2)]
    [Arguments("omitted-constraint", 2)]
    [Arguments("unknown-tag", 0)]
    [Arguments("unknown-key", 0)]
    [Arguments("identity", 1)]
    [Arguments("duplicate-key", 2)]
    [Arguments("duplicate-binding", 2)]
    [Arguments("weakening", 0)]
    [Arguments("constraint", 0)]
    [Arguments("new-type", 0)]
    [Arguments("localization", 1)]
    [Arguments("inherited-binding", -1)]
    [Arguments("dangling-binding", -1)]
    public async Task InvalidMergeReturnsOnlyLogicalFailure(string scenario, int ordinal)
    {
        var root = Root();
        string native = Native, env = Env;
        var options = Selection;
        switch (scenario)
        {
            case "omitted-invalid": env += "# @exec\nOMITTED=\n"; break;
            case "omitted-constraint": env += "# @type(string(minLength=9,maxLength=1))\nUNUSED=\n"; break;
            case "unknown-tag": options = options with { Pick = ["#unknown"] }; break;
            case "unknown-key": options = options with { Omit = ["ALP"] }; break;
            case "identity": native += "\nidentity:\n  revision: 1\n"; break;
            case "duplicate-key": native = native.Replace(oldValue: "zebra", newValue: "ALPHA", StringComparison.Ordinal); break;
            case "duplicate-binding": root["outputs"]!["app.env"]!["bindings"] = JsonNode.Parse("""{"ALPHA":"/zebra"}"""); break;
            case "weakening":
                options = options with { Omit = [] };
                root["augment"] = JsonNode.Parse("""{"/SECRET":{"x-configurator":{"sensitivity":"public"}}}""");
                break;
            case "constraint": root["augment"] = JsonNode.Parse("""{"/ALPHA":{"minLength":0}}"""); break;
            case "new-type": root["augment"] = JsonNode.Parse("""{"/zebra":{"type":"number"}}"""); break;
            case "localization":
                root["localization"] = JsonNode.Parse("""{"translations":{"ar":{"overrides":{"/project/name":"اسم"}}}}""");
                native += "\nlocalization:\n  translations:\n    ar:\n      overrides:\n        /project/name: اسم\n";
                break;
            case "inherited-binding": root["outputs"]!["app.env"]!["bindObject"] = new JsonArray(""); break;
            case "dangling-binding": root["outputs"]!["out.json"]!["bindings"] = JsonNode.Parse("""{"/key":"/SECRET"}"""); break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        var failure = await Assert.That(() => Merge(root, native: native, env: env, options)).Throws<AuthoringProjectException>();
        await Assert.That(failure!.Span.HasValue).IsTrue();
        if (ordinal >= 0) await Assert.That(failure.Span!.Value.DocumentIndex).IsEqualTo(ordinal);
    }

    [Test]
    public async Task SplitLocalizedSourceCompilesToExactlyTheMonolithBytes()
    {
        var root = Root();
        root["outputs"] = JsonNode.Parse("""{"steps.md":{"format":"markdown","projection":{"op":"literal","value":["instructions"]}}}""");
        root["localization"] = JsonNode.Parse("""{"defaultLocale":"en","translations":{"en":{"direction":"ltr"},"ar":{"direction":"rtl"}}}""");
        var whole = root.DeepClone();
        whole["configuration"]!["properties"]!["zebra"] = JsonNode.Parse("""{"type":"string","title":"Zebra"}""");
        whole["localization"]!["translations"]!["ar"]!["overrides"] =
            JsonNode.Parse("""{"/configuration/properties/zebra/title":"حقل"}""");
        var expected = DefinitionAuthoringCompiler.Compile(DefinitionAuthoringCodec.ParseJson(
            Encoding.UTF8.GetBytes(whole.ToJsonString())));
        const string fragment = """
            configuration:
              properties:
                zebra: {type: string, title: Zebra}
            localization:
              translations:
                ar:
                  overrides:
                    /configuration/properties/zebra/title: حقل
            """;
        var budget = new CompositionBudget(CompositionLimits.Default);
        var actual = DefinitionAuthoringCompiler.Merge(new([
            Discover(0, AuthoringProjectKind.Json, root.ToJsonString(), budget),
            Discover(1, AuthoringProjectKind.Yaml, fragment, budget)],
            [new AuthoringProjectEdge
            {
                From = 0, Slot = 0, To = 1, Selection = AuthoringProjectSelection.Default, Span = new(documentIndex: 0, startLine: 1, startColumn: 1, endLine: 1, endColumn: 2)
            }]), budget, default);
        await Assert.That(actual.CanonicalBytes.Span.SequenceEqual(expected.CanonicalBytes.Span)).IsTrue();
        await Assert.That(actual.Preparation.SourceMap.TryGetSpan("/configuration/properties/zebra", out var span)).IsTrue();
        await Assert.That(span.DocumentIndex).IsEqualTo(1);
    }

    [Test]
    public async Task RevisionDraftChangesOnlyRootTokenAndPreservesOriginalCapture()
    {
        string original = Root().ToJsonString().Replace(oldValue: "\"revision\":9", newValue: "\"revision\" : 9", StringComparison.Ordinal);
        var budget = new CompositionBudget(CompositionLimits.Default);
        var root = Discover(0, AuthoringProjectKind.Json, original, budget);
        var child = Discover(1, AuthoringProjectKind.Yaml, Native, budget);
        var draft = DefinitionAuthoringIdentityEditor.ReviseRoot(new([root, child], []), 10);
        await Assert.That(Encoding.UTF8.GetString(draft.AsSpan()))
            .IsEqualTo(original.Replace(oldValue: "\"revision\" : 9", newValue: "\"revision\" : 10", StringComparison.Ordinal));
        await Assert.That(Encoding.UTF8.GetString(root.Bytes.AsSpan())).IsEqualTo(original);
        await Assert.That(Encoding.UTF8.GetString(child.Bytes.AsSpan())).IsEqualTo(Native);
    }

    [Test]
    public async Task MergeCannotResetExhaustedPreflightBudget()
    {
        var budget = new CompositionBudget(CompositionLimits.Default);
        var source = Discover(0, AuthoringProjectKind.Json, Root().ToJsonString(), budget);
        while (budget.Nodes < CompositionLimits.DefaultNormalizedNodes) budget.Node(1);
        var failure = await Assert.That(() => DefinitionAuthoringCompiler.Merge(new([source], []), budget, default))
            .Throws<AuthoringProjectException>();
        await Assert.That(failure!.Code).IsEqualTo(CompositionFailureCode.LimitExceeded);
    }

    private static Definition Merge(JsonObject root, string native, string env, AuthoringProjectSelection options)
    {
        var budget = new CompositionBudget(CompositionLimits.Default);
        ImmutableArray<AuthoringProjectSource> sources = [
            Discover(0, AuthoringProjectKind.Json, root.ToJsonString(), budget),
            Discover(1, AuthoringProjectKind.Yaml, native, budget),
            Discover(2, AuthoringProjectKind.EnvSpec, env, budget)];
        var span = new DefinitionSourceSpan(documentIndex: 0, startLine: 1, startColumn: 1, endLine: 1, endColumn: 2);
        return DefinitionAuthoringCompiler.Merge(new(sources, [
            new AuthoringProjectEdge { From = 0, Slot = 0, To = 1, Selection = AuthoringProjectSelection.Default, Span = span },
            new AuthoringProjectEdge { From = 0, Slot = 1, To = 2, Selection = options, Span = span }]), budget, default);
    }

    private static AuthoringProjectSource Discover(int ordinal, AuthoringProjectKind kind, string text, CompositionBudget budget) =>
        AuthoringProjectDeclarations.Discover(ordinal, kind, [.. Encoding.UTF8.GetBytes(text)], budget, 256, default).Source;

    private static JsonObject Root() => new()
    {
        ["$schema"] = DefinitionAuthoringCodec.SchemaId,
        ["identity"] = JsonNode.Parse("""{"familyId":"831c49bf-f9f3-4ad0-99a5-97555f94258f","revision":9}"""),
        ["project"] = JsonNode.Parse("""{"id":"demo","name":"Example"}"""),
        ["applicationVersions"] = new JsonArray("1.0"),
        ["configuration"] = JsonNode.Parse("""{"type":"object","additionalProperties":false,"properties":{},"x-configurator":{"sensitivity":"public"}}"""),
        ["outputs"] = JsonNode.Parse("""{"app.env":{"format":"dotenv","environmentDialect":"docker-run"},"out.json":{"format":"json"},"out.yaml":{"format":"yaml"},"steps.md":{"format":"markdown","projection":{"op":"literal","value":["instructions"]}}}""")
    };
}
