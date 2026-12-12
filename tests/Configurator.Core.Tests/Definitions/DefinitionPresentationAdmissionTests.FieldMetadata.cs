using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

internal sealed partial class DefinitionPresentationAdmissionTests
{
    [Test]
    [Arguments("list")]
    [Arguments("row")]
    [Arguments("unspecified-row")]
    [Arguments("ancestor")]
    [Arguments("leaf")]
    [Arguments("write-only")]
    public async Task ItemTitlesRequirePublicAncestry(string location)
    {
        JsonObject source = Authoring();
        source["configuration"]!["properties"]!["rows"] = JsonNode.Parse("""
            {"type":"array","x-configurator":{"sensitivity":"public","itemTitlePointer":"/group/name"},
             "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
              "properties":{"group":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
               "properties":{"name":{"type":"string","x-configurator":{"sensitivity":"public"}}}}}}}
            """);
        JsonObject runtime = JsonNode.Parse(Compile(source).CanonicalBytes.Span)!.AsObject();
        JsonNode list = runtime["configuration"]!["properties"]!["rows"]!;
        _ = Parse(runtime);
        JsonNode row = list["items"]!;
        JsonNode ancestor = row["properties"]!["group"]!;
        JsonNode owner = location switch
        {
            "list" => list,
            "row" => row,
            "leaf" => ancestor["properties"]!["name"]!,
            _ => ancestor
        };
        if (location == "unspecified-row") row.AsObject().Remove("x-configurator");
        else if (location == "write-only") owner["writeOnly"] = true;
        else owner["x-configurator"]!["sensitivity"] = "sensitive";

        DefinitionException? error = await Assert.That(() => Parse(runtime)).Throws<DefinitionException>();
        await Assert.That(error?.Code).IsEqualTo("item-title-invalid");
    }

    [Test]
    public async Task GuidanceBoundsAndClosedLinksRejectActiveOrUnboundedMetadata()
    {
        int mutationIndex = 0;
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            field => field["guidance"]!["instructions"] = new string('x', 4097),
            field => field["guidance"]!["instructions"] = "",
            field => field["guidance"]!["instructions"] = "${answer}",
            field => field["guidance"]!["instructions"] = "{{answer}}",
            field => field["guidance"]!["instructions"] = "\u0001",
            field => field["guidance"]!["exec"] = "synthetic-private-marker",
            field => field["guidance"]!["searchTerms"] = new JsonArray("duplicate", "duplicate"),
            field => field["guidance"]!["searchTerms"] = new JsonArray(new string('x', 65)),
            field => field["guidance"]!["searchTerms"] = new JsonArray(""),
            field => field["guidance"]!["searchTerms"] = new JsonArray(Enumerable.Range(start: 0, count: 17).Select(index => (JsonNode?)JsonValue.Create("term" + index)).ToArray()),
            field => field["guidance"]!["links"]![0]!["title"] = new string('x', 129),
            field => field["guidance"]!["links"]![0]!["url"] = "https://example.org/" + new string('x', 2048),
            field => field["guidance"]!["links"]![0]!["onclick"] = "synthetic-private-marker",
            field => field["guidance"]!["links"] = new JsonArray(Enumerable.Range(start: 0, count: 5).Select(_ => JsonNode.Parse("""{"title":"Docs","url":"https://example.org"}""")).ToArray())
        })
        {
            JsonObject runtime = Runtime();
            mutate(Metadata(runtime));
            await Reject(() => Parse(runtime), $"guidance-case-{mutationIndex++}").ConfigureAwait(continueOnCapturedContext: false);
        }
        foreach (string url in new[] { "http://example.org", "/docs", "javascript:alert(1)", "https://user:pass@example.org",
            "https://example.org?q=value", "https://example.org/?",
            "https://example.org/${answer}", "https://example.org/{{answer}}" })
        {
            JsonObject runtime = Runtime();
            Metadata(runtime)["guidance"]!["links"]![0]!["url"] = url;
            await Reject(() => Parse(runtime), $"link-case-{mutationIndex++}").ConfigureAwait(continueOnCapturedContext: false);
        }
        foreach (string inert in new[] { "<script>synthetic-private-marker</script>", "line\nbreak",
            "[Run](https://example.org)", "`execute synthetic-command`" })
        {
            JsonObject source = Authoring();
            Metadata(source)["guidance"]!["instructions"] = inert;
            await Assert.That(Compile(source).Preparation.Fields.Single(field => field.Id.ToString() == "TOKEN").Guidance!.Instructions).IsEqualTo(inert);
        }
        JsonObject fragment = Authoring();
        Metadata(fragment)["guidance"]!["links"]![0]!["url"] = "https://example.org/docs#credential";
        await Assert.That(Compile(fragment).Preparation.Fields.Single(field => field.Id.ToString() == "TOKEN").Guidance!.Links[0].Url.OriginalString)
            .IsEqualTo("https://example.org/docs#credential");
    }

    [Test]
    public async Task GuidanceLinkIdentityKeepsOriginalSpellingAndFragment()
    {
        DefinitionGuidanceLink first = Link("https://example.org/docs%2Fsetup#one");
        DefinitionGuidanceLink same = Link("https://example.org/docs%2Fsetup#one");
        DefinitionGuidanceLink otherFragment = Link("https://example.org/docs%2Fsetup#two");
        DefinitionGuidanceLink otherSpelling = Link("https://EXAMPLE.org/docs%2Fsetup#one");

        await Assert.That(new HashSet<DefinitionGuidanceLink> { first }.Contains(same)).IsTrue();
        await Assert.That(first == otherFragment).IsFalse();
        await Assert.That(first == otherSpelling).IsFalse();

        static DefinitionGuidanceLink Link(string address)
        {
            JsonObject source = Authoring();
            Metadata(source)["guidance"]!["links"]![0]!["url"] = address;
            return Compile(source).Preparation.Fields.Single(field => field.Id.ToString() == "TOKEN").Guidance!.Links[0];
        }
    }

    [Test]
    public async Task GuidanceMaximumInstructionsLinksAndSearchTermsRemainUsable()
    {
        JsonObject source = Authoring();
        JsonNode guidance = Metadata(source)["guidance"]!;
        guidance["instructions"] = new string('x', 4096);
        guidance["searchTerms"] = new JsonArray(Enumerable.Range(start: 0, count: 16)
            .Select(index => (JsonNode?)JsonValue.Create(index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + new string('x', 62))).ToArray());
        guidance["links"] = new JsonArray(Enumerable.Range(start: 0, count: 4)
            .Select(_ => JsonNode.Parse("""{"title":"Docs","url":"https://example.org/docs"}""")).ToArray());
        _ = Compile(source);
        Metadata(source)["guidance"] = new JsonObject();
        _ = Compile(source);
        await Assert.That(Parse(Runtime()).Preparation.Fields.Count).IsEqualTo(2);
    }

    [Test]
    public async Task MetadataNullsAndUnknownMembersRejectThroughTheRuntimeBoundary()
    {
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            root => root["presentation"] = null,
            root => root["presentation"]!["sections"]![0]!["pointers"] = null,
            root => root["presentation"]!["navigation"] = null,
            root => Metadata(root)["detail"] = null,
            root => Metadata(root)["guidance"] = null,
            root => Metadata(root)["secret"] = null,
            root => Metadata(root)["guidance"]!["links"] = null,
            root => Metadata(root)["guidance"]!["searchTerms"] = null,
            root => Metadata(root)["secret"]!["kind"] = null,
            root => Metadata(root)["secret"]!["generation"] = new JsonObject(),
            root => Token(root)["comment"] = "synthetic-private-marker"
        })
        {
            JsonObject runtime = Runtime();
            mutate(runtime);
            await Reject(() => Parse(runtime)).ConfigureAwait(continueOnCapturedContext: false);
        }
    }

    [Test]
    public async Task SecretVocabularyAndAcquisitionAreClosedAndDoNotImplyGeneration()
    {
        foreach (string kind in new[] { "password", "connection-string" })
            foreach (string acquisition in new[] { "existing", "local", "issuer" })
            {
                JsonObject source = Authoring();
                Metadata(source)["secret"] = new JsonObject { ["kind"] = kind, ["acquisition"] = acquisition };
                _ = Compile(source);
                Metadata(source)["secret"]!["generation"] = new JsonObject();
                if (acquisition == "local" && kind == "password") _ = Compile(source);
                else await Reject(() => Compile(source)).ConfigureAwait(continueOnCapturedContext: false);
            }
        foreach (string credential in new[] { """{"kind":"certificate","acquisition":"existing"}""",
            """{"kind":"password","acquisition":"generate"}""", """{"kind":"password"}""",
            """{"acquisition":"existing"}""", """{"kind":"password","acquisition":"create"}""",
            """{"kind":"password","acquisition":"existing","generation":{}}""",
            """{"kind":"password","acquisition":"existing","autocomplete":"current-password"}""" })
        {
            JsonObject source = Authoring();
            Metadata(source)["secret"] = JsonNode.Parse(credential);
            await Reject(() => Compile(source)).ConfigureAwait(continueOnCapturedContext: false);
        }
    }

    [Test]
    public async Task SecretPolicyRequiresAStringAndEstablishesItsSensitivityFloor()
    {
        JsonObject contradictory = Authoring();
        Metadata(contradictory)["sensitivity"] = "public";
        await Reject(() => Compile(contradictory)).ConfigureAwait(continueOnCapturedContext: false);
        JsonObject sensitive = Authoring();
        Metadata(sensitive)["sensitivity"] = "sensitive";
        await Assert.That(Compile(sensitive).Preparation.Fields.Single(field => field.Id.ToString() == "TOKEN").Sensitivity).IsEqualTo(FieldSensitivity.Secret);
        foreach (string type in new[] { "integer", "boolean", "object", "array" })
        {
            JsonObject source = Authoring();
            Token(source)["type"] = type;
            Metadata(source).Remove("notBlank");
            if (type == "object")
            {
                Token(source)["additionalProperties"] = false;
                Token(source)["properties"] = new JsonObject { ["child"] = new JsonObject { ["type"] = "string" } };
            }
            if (type == "array") Token(source)["items"] = new JsonObject { ["type"] = "string" };
            await Reject(() => Compile(source)).ConfigureAwait(continueOnCapturedContext: false);
        }
        foreach (bool array in new[] { false, true })
        {
            JsonObject source = Authoring();
            JsonNode container = JsonNode.Parse("""
                {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"secret"},
                 "properties":{"child":{"type":"string","x-configurator":{
                   "secret":{"kind":"password","acquisition":"existing"}}}}}
                """)!;
            source["configuration"]!["properties"]!["TOKEN"] = array
                ? new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = container,
                    ["x-configurator"] = new JsonObject { ["sensitivity"] = "secret" }
                }
                : container;
            Definition definition = Compile(source);
            await Assert.That(definition.Preparation.Fields.Single(field => field.Id.ToString() == "TOKEN").Sensitivity).IsEqualTo(FieldSensitivity.Secret);
            JsonNode child = array ? Token(source)["items"]!["properties"]!["child"]! : Token(source)["properties"]!["child"]!;
            child["x-configurator"]!["sensitivity"] = "public";
            await Reject(() => Compile(source)).ConfigureAwait(continueOnCapturedContext: false);
        }
        JsonObject enumeration = Authoring();
        Token(enumeration)["enum"] = new JsonArray("c3ludGhldGlj");
        await Assert.That(Compile(enumeration).Preparation.Fields.Single(field => field.Id.ToString() == "TOKEN").Node.Secret!.Kind).IsEqualTo(DefinitionSecretKind.OpaqueToken);
    }

    [Test]
    public async Task DescriptorsCannotDemoteSensitivityOrAdmitPrivateDefaults()
    {
        foreach (string member in new[] { "default", "initialValue", "suggestedValue" })
        {
            JsonObject source = Authoring();
            if (member == "default") Token(source)[member] = "synthetic-private-marker";
            else Metadata(source)[member] = "synthetic-private-marker";
            await Reject(() => Compile(source)).ConfigureAwait(continueOnCapturedContext: false);
        }
        JsonObject inherited = Authoring();
        inherited["configuration"]!["properties"]!["TOKEN"] = JsonNode.Parse("""
            {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"secret"},
             "properties":{"child":{"type":"string","default":"synthetic-private-marker","x-configurator":{"sensitivity":"public",
               "secret":{"kind":"password","acquisition":"existing"}}}}}
            """);
        await Reject(() => Compile(inherited)).ConfigureAwait(continueOnCapturedContext: false);
    }
}
