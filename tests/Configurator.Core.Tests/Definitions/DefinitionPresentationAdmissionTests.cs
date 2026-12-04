using System.Text;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

public sealed class DefinitionPresentationAdmissionTests
{
    private const string Source = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"69cdb122-41d2-4fab-9b82-7929a889c726","revision":1},
         "project":{"id":"example.service","name":"Example Service"},"applicationVersions":["1.0"],
         "configuration":{"type":"object","additionalProperties":false,"required":["TOKEN"],
          "x-configurator":{"sensitivity":"public"},"properties":{
           "Service port":{"type":"integer","x-configurator":{"sensitivity":"public","initialValue":8080}},
           "TOKEN":{"type":"string","description":"Credential for the service.",
             "x-configurator":{"sensitivity":"secret","detail":"basic","notBlank":true,
               "guidance":{"instructions":"Obtain the credential from your administrator.",
                 "links":[{"title":"Public instructions","url":"https://example.org/docs/credentials"}],
                 "searchTerms":["access","credential"]},
               "secret":{"kind":"opaque-token","acquisition":"issuer","encoding":"base64url"}}}}},
         "presentation":{"defaultJourney":"recommended","navigation":"wizard",
           "sections":[{"id":"access","title":"Access","pointers":["/TOKEN"]},
             {"id":"network","title":"Network","pointers":["/Service port"]}],
           "journeys":[{"id":"recommended","title":"Recommended","sections":["network","access"]},
             {"id":"custom","title":"Custom","description":"Review every setting.","sections":["access","network"]}]},
         "outputs":{"service.json":{"format":"json"}}}
        """;

    private const string Yaml = """
        $schema: urn:islamu:configurator:authoring:v0.0.1
        identity:
          familyId: 69cdb122-41d2-4fab-9b82-7929a889c726
          revision: 1
        project:
          id: example.service
          name: Example Service
        applicationVersions: ["1.0"]
        configuration:
          type: object
          additionalProperties: false
          required: [TOKEN]
          x-configurator: {sensitivity: public}
          properties:
            Service port:
              type: integer
              x-configurator: {sensitivity: public, initialValue: 8080}
            TOKEN:
              type: string
              # This syntax comment is not runtime help.
              description: Credential for the service.
              x-configurator:
                sensitivity: secret
                detail: basic
                notBlank: true
                guidance:
                  instructions: Obtain the credential from your administrator.
                  links:
                    - title: Public instructions
                      url: https://example.org/docs/credentials
                  searchTerms: [access, credential]
                secret:
                  kind: opaque-token
                  acquisition: issuer
                  encoding: base64url
        presentation:
          defaultJourney: recommended
          navigation: wizard
          sections:
            - id: access
              title: Access
              pointers: [/TOKEN]
            - id: network
              title: Network
              pointers: ["/Service port"]
          journeys:
            - id: recommended
              title: Recommended
              sections: [network, access]
            - id: custom
              title: Custom
              description: Review every setting.
              sections: [access, network]
        outputs:
          service.json:
            format: json
        """;

    private static Definition Compile(JsonObject source) =>
        DefinitionAuthoringTests.Compile(source.ToJsonString());

    private static JsonObject Authoring() => JsonNode.Parse(Source)!.AsObject();
    private static JsonObject Runtime() => JsonNode.Parse(Compile(Authoring()).CanonicalBytes.Span)!.AsObject();
    private static Definition Parse(JsonObject runtime) =>
        DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(runtime.ToJsonString()));
    private static JsonObject Token(JsonObject document) =>
        document["configuration"]!["properties"]!["TOKEN"]!.AsObject();
    private static JsonObject Metadata(JsonObject document) => Token(document)["x-configurator"]!.AsObject();

    internal static JsonObject OutputSelectorSource(string fieldName)
    {
        string pointer = DefinitionPath.FromSegments([fieldName]).ToPointer();
        JsonObject source = Authoring();
        source["configuration"]!["required"] = new JsonArray(fieldName);
        source["configuration"]!["properties"] = new JsonObject
        {
            [fieldName] = JsonNode.Parse("""
                {"type":"string","enum":["identity","settings"],
                 "x-configurator":{"sensitivity":"public","initialValue":"settings"}}
                """)
        };
        source["presentation"] = new JsonObject
        {
            ["defaultJourney"] = "configure",
            ["sections"] = new JsonArray(new JsonObject
            {
                ["id"] = "output",
                ["title"] = "Output",
                ["pointers"] = new JsonArray(pointer)
            }),
            ["journeys"] = new JsonArray(new JsonObject
            {
                ["id"] = "configure",
                ["title"] = "Configure",
                ["sections"] = new JsonArray("output")
            }),
            ["outputSelector"] = new JsonObject
            {
                ["pointer"] = pointer,
                ["options"] = new JsonArray(
                    new JsonObject { ["value"] = "settings", ["title"] = "Settings file", ["artifactIds"] = new JsonArray("settings") },
                    new JsonObject { ["value"] = "identity", ["title"] = "Identity file", ["artifactIds"] = new JsonArray("identity") })
            }
        };
        var outputs = new JsonObject();
        foreach (string value in new[] { "settings", "identity" })
            outputs[value + ".json"] = new JsonObject
            {
                ["id"] = value,
                ["format"] = "json",
                ["projection"] = new JsonObject
                {
                    ["op"] = "literal",
                    ["value"] = new JsonObject { ["kind"] = value },
                    ["when"] = new JsonObject
                    {
                        ["op"] = "equals",
                        ["value"] = value,
                        ["reference"] = new JsonObject { ["scope"] = "root", ["path"] = pointer }
                    }
                }
            };
        source["outputs"] = outputs;
        return source;
    }

    [Test]
    [Arguments("deployment/target")]
    [Arguments("file.kind")]
    public async Task OutputSelectorAdmitsLiteralPointersAndAuthoredOptionOrder(string fieldName)
    {
        Definition definition = Compile(OutputSelectorSource(fieldName));
        JsonObject runtime = JsonNode.Parse(definition.CanonicalBytes.Span)!.AsObject();
        JsonNode selector = runtime["presentation"]!["outputSelector"]!;
        await Assert.That(selector["pointer"]!.GetValue<string>())
            .IsEqualTo(DefinitionPath.FromSegments([fieldName]).ToPointer());
        await Assert.That(selector["options"]![0]!["value"]!.GetValue<string>()).IsEqualTo("settings");
        await Assert.That(Parse(runtime).Digest).IsEqualTo(definition.Digest);
        DefinitionOutputSelector admitted = definition.Preparation.Presentation!.OutputSelector!;
        await Assert.That(admitted.Location).IsEqualTo(DefinitionPath.FromSegments([fieldName]));
        await Assert.That(admitted.Options[0].Title).IsEqualTo("Settings file");
        await Assert.That(admitted.Options[0].ArtifactIds.Single()).IsEqualTo("settings");
        runtime["presentation"]!["outputSelector"]!["options"]!.AsArray().Clear();
        await Assert.That(admitted.Options.Count).IsEqualTo(2);
        await Assert.That(() => ((IList<DefinitionOutputOption>)admitted.Options).Clear()).Throws<NotSupportedException>();
        await Assert.That(() => ((IList<string>)admitted.Options[0].ArtifactIds).Clear()).Throws<NotSupportedException>();
        foreach (string schema in new[] { DefinitionSchema.Generate(), DefinitionAuthoringSchema.Generate() })
        {
            JsonNode selectorSchema = JsonNode.Parse(schema)!["properties"]!["presentation"]!["properties"]!["outputSelector"]!;
            await Assert.That(selectorSchema["additionalProperties"]!.GetValue<bool>()).IsFalse();
            await Assert.That(selectorSchema["properties"]!["options"]!["maxItems"]!.GetValue<int>()).IsEqualTo(64);
        }
    }

    [Test]
    public async Task OutputSelectorRejectsProtectedConditionalAndInexactBindings()
    {
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            root => root["configuration"]!["x-configurator"]!["sensitivity"] = "sensitive",
            root => root["configuration"]!["properties"]!["task"]!["x-configurator"]!["sensitivity"] = "secret",
            root => root["configuration"]!["properties"]!["task"]!["readOnly"] = true,
            root => root["configuration"]!["properties"]!["task"]!["writeOnly"] = true,
            root => root["configuration"]!["properties"]!["task"]!["type"] = new JsonArray("string", "null"),
            root => root["configuration"]!["properties"]!["task"]!.AsObject().Remove("enum"),
            root =>
            {
                root["configuration"]!["properties"]!["task"]!["type"] = "boolean";
                root["configuration"]!["properties"]!["task"]!.AsObject().Remove("enum");
            },
            root => root["configuration"]!["properties"]!["task"]!["x-configurator"]!["applicableWhen"] =
                JsonNode.Parse("""{"op":"exists","reference":{"scope":"root","path":"/enabled"}}"""),
            root => root["presentation"]!["outputSelector"]!["pointer"] = "/missing",
            root => root["presentation"]!["outputSelector"]!["pointer"] = "",
            root => root["presentation"]!["outputSelector"]!["options"]!.AsArray().RemoveAt(1),
            root => root["presentation"]!["outputSelector"]!["options"]![1]!["value"] = "settings",
            root => root["presentation"]!["outputSelector"]!["options"]![1]!["value"] = "unknown",
            root => root["presentation"]!["outputSelector"]!["options"]![0]!["artifactIds"] = new JsonArray(),
            root => root["presentation"]!["outputSelector"]!["options"]![0]!["artifactIds"] = new JsonArray("missing"),
            root => root["presentation"]!["outputSelector"]!["options"]![0]!["artifactIds"] = new JsonArray("settings", "settings"),
            root => root["presentation"]!["outputSelector"]!["options"]![0]!["artifactIds"] = new JsonArray("identity"),
            root => root["presentation"]!["outputSelector"]!["options"]![0]!["title"] = new string('x', 129),
            root => root["presentation"]!["outputSelector"]!["options"]![0]!["action"] = "execute",
            root => root["outputs"]!["settings.json"]!["projection"]!.AsObject().Remove("when")
        })
        {
            JsonObject source = OutputSelectorSource("task");
            source["configuration"]!["properties"]!["task"]!["x-configurator"]!.AsObject().Remove("initialValue");
            source["configuration"]!["properties"]!["enabled"] = JsonNode.Parse(
                """{"type":"boolean","x-configurator":{"sensitivity":"public"}}""");
            mutate(source);
            await Assert.That(() => Compile(source)).Throws<DefinitionException>();
        }
    }

    [Test]
    public async Task EquivalentYamlJsonCompilesPointersAndJourneysInAuthoredOrder()
    {
        Definition json = Compile(Authoring());
        Definition yaml = DefinitionAuthoringCompiler.Compile(
            DefinitionAuthoringCodec.ParseYaml(Encoding.UTF8.GetBytes(Yaml)));
        await Assert.That(json.Digest).IsEqualTo(yaml.Digest);
        JsonNode runtime = JsonNode.Parse(json.CanonicalBytes.Span)!;
        await Assert.That(runtime["presentation"]!["sections"]![0]!["pointers"]![0]!.GetValue<string>()).IsEqualTo("/TOKEN");
        await Assert.That(runtime["presentation"]!["sections"]![1]!["pointers"]![0]!.GetValue<string>()).IsEqualTo("/Service port");
        await Assert.That(runtime["presentation"]!["journeys"]![0]!["sections"]!.ToJsonString())
            .IsEqualTo("""["network","access"]""");
        await Assert.That(DefinitionCodec.ParseYaml(json.CanonicalBytes).Digest).IsEqualTo(json.Digest);
        await Assert.That(json.Preparation.Fields.Single(field => field.Id == "TOKEN").Help).IsEqualTo("Credential for the service.");
    }

    [Test]
    public async Task OptionalMachineOnlyMetadataAbsenceRemainsNeutral()
    {
        Definition definition = DefinitionAuthoringTests.Compile();
        JsonObject runtime = JsonNode.Parse(definition.CanonicalBytes.Span)!.AsObject();
        await Assert.That(runtime.ContainsKey("presentation")).IsFalse();
        JsonNode metadata = runtime["configuration"]!["properties"]!["SERVICE_TOKEN"]!["x-configurator"]!;
        await Assert.That(metadata["guidance"] is null).IsTrue();
        await Assert.That(metadata["secret"] is null).IsTrue();
        await Assert.That(definition.Preparation.Presentation is null).IsTrue();
    }

    [Test]
    public async Task PublicSnapshotsPreserveAuthoredSemanticsAndNeutralDefaults()
    {
        JsonObject source = Authoring();
        Definition definition = Compile(source);
        DefinitionPresentation presentation = definition.Preparation.Presentation!;
        source["presentation"]!["sections"]![0]!["pointers"]!.AsArray().Clear();
        byte[] bytes = definition.CanonicalBytes.ToArray();
        bytes.AsSpan().Clear();
        await Assert.That(presentation.DefaultExperience).IsEqualTo("recommended");
        await Assert.That(presentation.Sections[0].Pointers.SequenceEqual(["/TOKEN"])).IsTrue();
        await Assert.That(presentation.Sections[1].Pointers.SequenceEqual(["/Service port"])).IsTrue();
        await Assert.That(presentation.Experiences[0].Navigation).IsEqualTo("wizard");
        await Assert.That(presentation.Experiences[1].Navigation).IsEqualTo("wizard");
        await Assert.That(() => ((IList<string>)presentation.Sections[0].Fields).Clear()).Throws<NotSupportedException>();
        await Assert.That(() => ((IList<DefinitionSection>)presentation.Sections).Clear()).Throws<NotSupportedException>();
        await Assert.That(() => ((IList<DefinitionExperience>)presentation.Experiences).Clear()).Throws<NotSupportedException>();
        FieldDefinition field = definition.Preparation.Fields.Single(field => field.Id == "TOKEN");
        await Assert.That(field.Disclosure).IsEqualTo(FieldDisclosure.Essential);
        await Assert.That(field.Node.Secret!.Kind).IsEqualTo(DefinitionSecretKind.OpaqueToken);
        await Assert.That(field.Node.Secret.Acquisition).IsEqualTo(DefinitionSecretAcquisition.Issuer);
        await Assert.That(field.Guidance!.Links[0].Url).IsEqualTo("https://example.org/docs/credentials");
        await Assert.That(() => ((IList<DefinitionGuidanceLink>)field.Guidance.Links).Clear()).Throws<NotSupportedException>();
        await Assert.That(() => ((IList<string>)field.Guidance.SearchTerms).Clear()).Throws<NotSupportedException>();
        source = Authoring();
        source["presentation"]!.AsObject().Remove("navigation");
        Metadata(source).Remove("detail");
        Definition defaults = Compile(source);
        await Assert.That(defaults.Preparation.Presentation!.Experiences[0].Navigation).IsEqualTo("sections");
        await Assert.That(defaults.Preparation.Fields.Single(value => value.Id == "TOKEN").Disclosure).IsEqualTo(FieldDisclosure.Guided);
    }

    [Test]
    public async Task SectionsAndJourneysRejectInvalidReferencesAndClosedMetadata()
    {
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            root => root["presentation"]!["sections"]![0]!["pointers"] = new JsonArray("/missing"),
            root => root["presentation"]!["sections"]![0]!["pointers"]!.AsArray().Add("/TOKEN"),
            root => root["presentation"]!["journeys"]![0]!["sections"] = new JsonArray("access", "access"),
            root => root["presentation"]!["journeys"]![0]!["sections"] = new JsonArray("access", "missing"),
            root => root["presentation"]!["defaultJourney"] = "missing",
            root => root["presentation"]!.AsObject().Remove("defaultJourney"),
            root => root["presentation"]!["sections"]![1]!["id"] = "access",
            root => root["presentation"]!["journeys"]![1]!["id"] = "recommended",
            root => root["presentation"]!["navigation"] = "guided",
            root => root["presentation"]!["journeys"]![0]!["initialDisclosure"] = "essential",
            root => root["presentation"]!["journeys"]![0]!["answers"] = new JsonObject(),
            root => root["presentation"]!["sections"]![0]!["disclosure"] = "hidden",
            root => root["presentation"]!["sections"]![0]!["groups"] = new JsonArray("access"),
            root => root["presentation"]!["command"] = "synthetic-private-marker"
        })
        {
            JsonObject runtime = Runtime();
            mutate(runtime);
            await Reject(() => Parse(runtime));
        }
    }

    [Test]
    public async Task AuthoringRejectsLegacyGroupAndLogicalFieldSelectors()
    {
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            root => root["presentation"]!["sections"]![1]!["groups"] = new JsonArray("network"),
            root => root["presentation"]!["sections"]![1]!["fields"] = new JsonArray("Service port"),
            root => root["presentation"]!["sections"]![0]!["pointers"] = new JsonArray("TOKEN/child"),
            root => root["presentation"]!["sections"]![0]!["pointers"] = new JsonArray("/TOKEN/child"),
            root => root["presentation"]!["defaultExperience"] = "recommended",
            root => Metadata(root)["group"] = "access",
            root => Metadata(root)["consequence"] = "synthetic-private-marker"
        })
        {
            JsonObject source = Authoring();
            mutate(source);
            await Reject(() => Compile(source));
        }
    }

    [Test]
    public async Task ExplicitPointersKeepNestedPropertiesInsideTheirDeclaredRoot()
    {
        JsonObject source = Authoring();
        source["configuration"]!["properties"]!["ANOTHER"] = JsonNode.Parse(
            """{"type":"object","additionalProperties":false,"properties":{"child":{"type":"string"}}}""");
        source["presentation"]!["sections"]![1]!["pointers"] = new JsonArray("/ANOTHER", "/Service port");
        JsonNode runtime = JsonNode.Parse(Compile(source).CanonicalBytes.Span)!;
        JsonArray roots = runtime["presentation"]!["sections"]![1]!["pointers"]!.AsArray();
        await Assert.That(roots.Count).IsEqualTo(2);
        await Assert.That(roots[0]!.GetValue<string>()).IsEqualTo("/ANOTHER");
        await Assert.That(roots[1]!.GetValue<string>()).IsEqualTo("/Service port");
        source["presentation"]!["sections"]![0]!["pointers"] = new JsonArray();
        source["presentation"]!["journeys"]![0]!["sections"] = new JsonArray("network");
        DefinitionValidationResult validation = DefinitionValidator.Validate(Compile(source).Preparation, DefinitionFixture.Answers("{}"));
        await Assert.That(validation.IsReady).IsFalse();
        await Assert.That(validation.Fields.Single(field => field.Id == "TOKEN").IsRequired).IsTrue();
        await Assert.That(validation.Fields.Single(field => field.Id == "TOKEN").HasError).IsTrue();
    }

    [Test]
    public async Task PresentationBoundsAcceptTheirEdgesAndRejectOverflow()
    {
        foreach ((string member, int maximum) in new[] { ("id", 64), ("title", 128), ("description", 2048) })
        {
            JsonObject runtime = Runtime();
            runtime["presentation"]!["journeys"]![1]![member] = new string('x', maximum);
            _ = Parse(runtime);
            runtime["presentation"]!["journeys"]![1]![member] = new string('x', maximum + 1);
            await Reject(() => Parse(runtime));
            runtime = Runtime();
            runtime["presentation"]!["sections"]![0]![member] = new string('x', maximum + 1);
            await Reject(() => Parse(runtime));
        }
        foreach (string collection in new[] { "journeys", "sections" })
        {
            JsonObject runtime = Runtime();
            runtime["presentation"]![collection] = new JsonArray();
            await Reject(() => Parse(runtime));
            int maximum = collection == "journeys" ? 16 : 64;
            for (int index = 0; index <= maximum; index++)
                runtime["presentation"]![collection]!.AsArray().Add(collection == "journeys"
                    ? JsonNode.Parse($$"""{"id":"entry-{{index}}","title":"Entry","sections":["access","network"]}""")
                    : JsonNode.Parse($$"""{"id":"entry-{{index}}","title":"Entry","pointers":["/TOKEN"]}"""));
            await Reject(() => Parse(runtime));
        }
    }

    [Test]
    public async Task MaximumSectionAndJourneyCountsAdmitACompletePartition()
    {
        JsonObject runtime = Authoring();
        runtime["configuration"]!["properties"] = new JsonObject();
        runtime["configuration"]!["required"] = new JsonArray();
        var sections = new JsonArray();
        var sectionIds = new JsonArray();
        for (int index = 0; index < 64; index++)
        {
            string suffix = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            runtime["configuration"]!["properties"]!["root-" + suffix] = JsonNode.Parse(
                """{"type":"string","title":"Root","x-configurator":{"sensitivity":"public"}}""");
            sections.Add(new JsonObject
            {
                ["id"] = "section-" + suffix,
                ["title"] = "Section",
                ["pointers"] = new JsonArray("/root-" + suffix)
            });
            sectionIds.Add("section-" + suffix);
        }
        var journeys = new JsonArray();
        for (int index = 0; index < 16; index++)
            journeys.Add(new JsonObject
            {
                ["id"] = "journey-" + index,
                ["title"] = "Journey",
                ["sections"] = sectionIds.DeepClone()
            });
        runtime["presentation"] = new JsonObject
        {
            ["defaultJourney"] = "journey-0",
            ["sections"] = sections,
            ["journeys"] = journeys
        };
        Definition admitted = Compile(runtime);
        await Assert.That(admitted.Preparation.Presentation!.Sections.Count).IsEqualTo(64);
        await Assert.That(admitted.Preparation.Presentation.Experiences.Count).IsEqualTo(16);
        journeys.Add(new JsonObject
        {
            ["id"] = "overflow",
            ["title"] = "Overflow",
            ["sections"] = sectionIds.DeepClone()
        });
        await Reject(() => Compile(runtime));
        journeys.RemoveAt(16);
        sections.Add(new JsonObject { ["id"] = "overflow", ["title"] = "Overflow", ["pointers"] = new JsonArray("/root-0") });
        await Reject(() => Compile(runtime));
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
            field => field["guidance"]!["searchTerms"] = new JsonArray(Enumerable.Range(0, 17).Select(index => (JsonNode?)JsonValue.Create("term" + index)).ToArray()),
            field => field["guidance"]!["links"]![0]!["title"] = new string('x', 129),
            field => field["guidance"]!["links"]![0]!["url"] = "https://example.org/" + new string('x', 2048),
            field => field["guidance"]!["links"]![0]!["onclick"] = "synthetic-private-marker",
            field => field["guidance"]!["links"] = new JsonArray(Enumerable.Range(0, 5).Select(_ => JsonNode.Parse("""{"title":"Docs","url":"https://example.org"}""")).ToArray())
        })
        {
            JsonObject runtime = Runtime();
            mutate(Metadata(runtime));
            await Reject(() => Parse(runtime), $"guidance-case-{mutationIndex++}");
        }
        foreach (string url in new[] { "http://example.org", "/docs", "javascript:alert(1)", "https://user:pass@example.org",
            "https://example.org?q=value", "https://example.org/?",
            "https://example.org/${answer}", "https://example.org/{{answer}}" })
        {
            JsonObject runtime = Runtime();
            Metadata(runtime)["guidance"]!["links"]![0]!["url"] = url;
            await Reject(() => Parse(runtime), $"link-case-{mutationIndex++}");
        }
        foreach (string inert in new[] { "<script>synthetic-private-marker</script>", "line\nbreak",
            "[Run](https://example.org)", "`execute synthetic-command`" })
        {
            JsonObject source = Authoring();
            Metadata(source)["guidance"]!["instructions"] = inert;
            await Assert.That(Compile(source).Preparation.Fields.Single(field => field.Id == "TOKEN").Guidance!.Instructions).IsEqualTo(inert);
        }
        JsonObject fragment = Authoring();
        Metadata(fragment)["guidance"]!["links"]![0]!["url"] = "https://example.org/docs#credential";
        await Assert.That(Compile(fragment).Preparation.Fields.Single(field => field.Id == "TOKEN").Guidance!.Links[0].Url)
            .IsEqualTo("https://example.org/docs#credential");
    }

    [Test]
    public async Task GuidanceMaximumInstructionsLinksAndSearchTermsRemainUsable()
    {
        JsonObject source = Authoring();
        JsonNode guidance = Metadata(source)["guidance"]!;
        guidance["instructions"] = new string('x', 4096);
        guidance["searchTerms"] = new JsonArray(Enumerable.Range(0, 16)
            .Select(index => (JsonNode?)JsonValue.Create(index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + new string('x', 62))).ToArray());
        guidance["links"] = new JsonArray(Enumerable.Range(0, 4)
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
            await Reject(() => Parse(runtime));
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
                else await Reject(() => Compile(source));
            }
        foreach (string credential in new[] { """{"kind":"certificate","acquisition":"existing"}""",
            """{"kind":"password","acquisition":"generate"}""", """{"kind":"password"}""",
            """{"acquisition":"existing"}""", """{"kind":"password","acquisition":"create"}""",
            """{"kind":"password","acquisition":"existing","generation":{}}""",
            """{"kind":"password","acquisition":"existing","autocomplete":"current-password"}""" })
        {
            JsonObject source = Authoring();
            Metadata(source)["secret"] = JsonNode.Parse(credential);
            await Reject(() => Compile(source));
        }
    }

    [Test]
    public async Task SecretPolicyRequiresAStringAndEstablishesItsSensitivityFloor()
    {
        JsonObject contradictory = Authoring();
        Metadata(contradictory)["sensitivity"] = "public";
        await Reject(() => Compile(contradictory));
        JsonObject sensitive = Authoring();
        Metadata(sensitive)["sensitivity"] = "sensitive";
        await Assert.That(Compile(sensitive).Preparation.Fields.Single(field => field.Id == "TOKEN").Sensitivity).IsEqualTo(FieldSensitivity.Secret);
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
            await Reject(() => Compile(source));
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
            await Assert.That(definition.Preparation.Fields.Single(field => field.Id == "TOKEN").Sensitivity).IsEqualTo(FieldSensitivity.Secret);
            JsonNode child = array ? Token(source)["items"]!["properties"]!["child"]! : Token(source)["properties"]!["child"]!;
            child["x-configurator"]!["sensitivity"] = "public";
            await Reject(() => Compile(source));
        }
        JsonObject enumeration = Authoring();
        Token(enumeration)["enum"] = new JsonArray("c3ludGhldGlj");
        await Assert.That(Compile(enumeration).Preparation.Fields.Single(field => field.Id == "TOKEN").Node.Secret!.Kind).IsEqualTo(DefinitionSecretKind.OpaqueToken);
    }

    [Test]
    public async Task DescriptorsCannotDemoteSensitivityOrAdmitPrivateDefaults()
    {
        foreach (string member in new[] { "default", "initialValue", "suggestedValue" })
        {
            JsonObject source = Authoring();
            if (member == "default") Token(source)[member] = "synthetic-private-marker";
            else Metadata(source)[member] = "synthetic-private-marker";
            await Reject(() => Compile(source));
        }
        JsonObject inherited = Authoring();
        inherited["configuration"]!["properties"]!["TOKEN"] = JsonNode.Parse("""
            {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"secret"},
             "properties":{"child":{"type":"string","default":"synthetic-private-marker","x-configurator":{"sensitivity":"public",
               "secret":{"kind":"password","acquisition":"existing"}}}}}
            """);
        await Reject(() => Compile(inherited));
    }

    [Test]
    public async Task AnyAdmittedMetadataChangeBindsDigestAndConflictsAtTheSameRevision()
    {
        Definition original = Compile(Authoring());
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            source => source["presentation"]!["journeys"]![0]!["title"] = "A different title",
            source => Metadata(source)["guidance"]!["instructions"] = "Different public guidance.",
            source => Metadata(source)["secret"]!["acquisition"] = "existing"
        })
        {
            JsonObject source = Authoring();
            mutate(source);
            Definition changed = Compile(source);
            await Assert.That(changed.Digest == original.Digest).IsFalse();
            await Reject(() => _ = new DefinitionRegistry([original, changed]));
            source["identity"]!["revision"] = 2;
            Definition next = Compile(source);
            var registry = new DefinitionRegistry([original, next]);
            await Assert.That(registry.Resolve(original.FamilyId, "1.0", original.Digest).Digest).IsEqualTo(original.Digest);
        }
    }

    private static async Task Reject(Action action, string? scenario = null)
    {
        try
        {
            action();
        }
        catch (DefinitionException exception)
        {
            await Assert.That(exception.Code.Length <= 64).IsTrue();
            await Assert.That(exception.ToString().Contains("synthetic-private-marker", StringComparison.Ordinal)).IsFalse();
            return;
        }
        throw new InvalidOperationException($"Expected bounded admission rejection: {scenario ?? "metadata"}.");
    }
}
