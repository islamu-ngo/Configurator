using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionBundleTests
{
    [Test]
    [Arguments(ActivityIdFormat.W3C)]
    [Arguments(ActivityIdFormat.Hierarchical)]
    public async Task SelectedOutputsShareOneMeasuredValidationAndEachComposeOnce(ActivityIdFormat idFormat)
    {
        using var activity = new Activity(nameof(SelectedOutputsShareOneMeasuredValidationAndEachComposeOnce));
        activity.SetIdFormat(idFormat);
        activity.Start();
        using var measurement = new PreparationMeasurement(activity);
        using DefinitionBundleResult bundle = DefinitionBundleComposer.Compose(Definition(3).Preparation,
            ["yaml2", "config", "dotenv1"], DefinitionFixture.Answers());

        await Assert.That(ReferenceEquals(objA: Activity.Current, objB: activity)).IsTrue();
        await Assert.That(bundle.Succeeded).IsTrue();
        await Assert.That(string.Join(',', measurement.Composed)).IsEqualTo("config,dotenv1,yaml2");
        await Assert.That(measurement.Validations).IsEqualTo(1);
        await Assert.That(measurement.DraftModes.SequenceEqual([false])).IsTrue();
    }

    [Test]
    public async Task ComposedBundleRejectsArtifactReadsAfterDisposal()
    {
        using DefinitionBundleResult bundle = DefinitionBundleComposer.Compose(Definition(3).Preparation,
            ["config", "dotenv1", "yaml2"], DefinitionFixture.Answers());
        await Assert.That(bundle.Artifacts.All(artifact => artifact.Bytes.ToArray().Any(value => value != 0))).IsTrue();
        await Assert.That(bundle.Artifacts[0].ByteLength).IsEqualTo(17);

        bundle.Dispose();
        bundle.Dispose();

        foreach (DefinitionArtifact artifact in bundle.Artifacts)
            await Assert.That(() => artifact.Bytes).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task BundleDisposalClearsTheTransferredArtifactBuffer()
    {
        var batch = new object();
        var artifacts = new List<DefinitionArtifact>();
        var buffers = new List<byte[]>();
        foreach (ArtifactDefinition definition in Definition(3).Preparation.Artifacts)
        {
            byte[] owned = Encoding.UTF8.GetBytes(definition.Id);
            artifacts.Add(new(batch, definition, inputRevision: 0, owned));
            buffers.Add(owned);
        }
        using var bundle = new DefinitionBundleResult(artifacts, []);

        await Assert.That(buffers.Count).IsEqualTo(3);
        await Assert.That(buffers.All(owned => owned.Any(value => value != 0))).IsTrue();
        bundle.Dispose();
        bundle.Dispose();
        await Assert.That(buffers.All(owned => owned.All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task DeclaredFormatsUseOneSnapshotAndDefinitionOrder()
    {
        Definition definition = Definition(3);
        using DefinitionBundleResult result = DefinitionBundleComposer.Compose(definition.Preparation,
            ["yaml2", "config", "dotenv1"], DefinitionFixture.Answers());

        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(string.Join(',', result.Artifacts.Select(item => item.ArtifactId)))
            .IsEqualTo("config,dotenv1,yaml2");
        await Assert.That(Encoding.UTF8.GetString(result.Artifacts[0].Bytes.Span)).IsEqualTo("""{"name":"sample"}""");
        await Assert.That(Encoding.UTF8.GetString(result.Artifacts[1].Bytes.Span)).IsEqualTo("NAME=sample\n");
        await Assert.That(Encoding.UTF8.GetString(result.Artifacts[2].Bytes.Span)).IsEqualTo("\"name\": \"sample\"\n");
        string[] digests =
        [
            "976cd2d13306ef7b411425368f511318aed70ea05278b4e7559099f7820eaf1b",
            "a871146e6c5914b69930037c8cf0893b33a209b85d244aa5149c4bccc752e128",
            "5299f07bd93b982a0900910440867f3915f4bb37a08f28096ca3d9d3e73062d0"
        ];
        for (int index = 0; index < result.Artifacts.Count; index++)
        {
            DefinitionArtifact artifact = result.Artifacts[index];
            await Assert.That(artifact.InputRevision).IsEqualTo(7L);
            await Assert.That(artifact.Digest).IsEqualTo(Configurator.Core.ArtifactDigest.Compute(artifact.Bytes.Span));
            await Assert.That(artifact.Digest.Value).IsEqualTo(digests[index]);
            await Assert.That(artifact.Sensitivity).IsEqualTo(ArtifactSensitivity.Restricted);
            await Assert.That(artifact.ToString().Contains("sample", StringComparison.Ordinal)).IsFalse();
        }
    }

    [Test]
    public async Task OrderedByteOracleRejectsPermutedContents()
    {
        using DefinitionBundleResult result = DefinitionBundleComposer.Compose(Definition(3).Preparation,
            ["yaml2", "config", "dotenv1"], DefinitionFixture.Answers());
        byte[] expected = """{"name":"sample"}"""u8.ToArray();
        await Assert.That(result.Artifacts[0].Bytes.Span.SequenceEqual(expected)).IsTrue();
        (expected[0], expected[1]) = (expected[1], expected[0]);
        await Assert.That(result.Artifacts[0].Bytes.Span.SequenceEqual(expected)).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CancellationAfterFirstComposedOutputAbandonsTheWholeBundle(bool draft)
    {
        using var cancellation = new CancellationTokenSource();
        using var activity = new Activity(nameof(CancellationAfterFirstComposedOutputAbandonsTheWholeBundle));
        activity.Start();
        using var measurement = new PreparationMeasurement(activity, _ => cancellation.Cancel());
        Definition definition = Definition(3);

        await Assert.That(() =>
        {
            if (draft)
            {
                using DefinitionDraftBundleResult result = DefinitionDraftArtifactComposer.ComposeBundle(
                    definition.Preparation, ["config", "dotenv1", "yaml2"], DefinitionFixture.Answers(), cancellation.Token);
            }
            else
            {
                using DefinitionBundleResult result = DefinitionBundleComposer.Compose(
                    definition.Preparation, ["config", "dotenv1", "yaml2"], DefinitionFixture.Answers(), cancellation.Token);
            }
        }).Throws<OperationCanceledException>();
        await Assert.That(string.Join(',', measurement.Composed)).IsEqualTo("config");
        await Assert.That(measurement.Validations).IsEqualTo(1);
        await Assert.That(measurement.DraftModes.SequenceEqual([draft])).IsTrue();
        await Assert.That(ReferenceEquals(objA: Activity.Current, objB: activity)).IsTrue();
    }

    [Test]
    public async Task OversizedLaterArtifactLeavesNoPublishablePrefix()
    {
        JsonNode root = JsonNode.Parse(DefinitionFixture.Json)!;
        root["configuration"]!["properties"]!["service.name"]!["maxLength"] = 65_536;
        var members = new JsonObject();
        for (int index = 0; index < 17; index++)
            members[index.ToString(System.Globalization.CultureInfo.InvariantCulture)] = JsonNode.Parse(
                """{"op":"copy","reference":{"scope":"root","path":"/service.name"}}""");
        root["outputs"]!["service1.json"] = new JsonObject
        {
            ["id"] = "bad",
            ["format"] = "json",
            ["projection"] = new JsonObject { ["op"] = "object", ["members"] = members }
        };
        DefinitionBundleResult result = DefinitionBundleComposer.Compose(DefinitionFixture.Parse(root.ToJsonString()).Preparation,
            ["config", "bad"], DefinitionFixture.Answers(
                JsonSerializer.Serialize(new Dictionary<string, string> { ["service.name"] = new('x', 65_536) })));
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Artifacts).IsEmpty();
        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("artifact-limit");
        await Assert.That(result.ToString().Contains("sample", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task AggregateBytesAreBoundedAcrossIndividuallyValidArtifacts()
    {
        Definition definition = Definition(64);
        string value = new('x', CompositionLimits.DefaultScalarCharacters);
        string answer = JsonSerializer.Serialize(new Dictionary<string, string> { ["service.name"] = value });
        DefinitionBundleResult result = DefinitionBundleComposer.Compose(definition.Preparation,
            definition.Preparation.Artifacts.Select(item => item.Id), DefinitionFixture.Answers(answer));
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Artifacts).IsEmpty();
        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("bundle-limit");
    }

    [Test]
    public async Task OversizedSelectionStopsAtDefinitionArtifactCount()
    {
        DefinitionBundleResult result = DefinitionBundleComposer.Compose(DefinitionFixture.Parse().Preparation,
            ["config", "extra"], DefinitionFixture.Answers());
        await Assert.That(result.Artifacts).IsEmpty();
        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("artifact-limit");
    }

    [Test]
    public async Task ActiveBundleIncludesOnlyResolvedActiveArtifactsWithoutWeakeningExplicitSelection()
    {
        JsonNode root = JsonNode.Parse(DefinitionFixture.Json)!;
        root["outputs"]!["service.json"]!["projection"]!["when"] = JsonNode.Parse(
            """{"op":"equals","reference":{"scope":"root","path":"/service.name"},"value":"first"}""");
        JsonNode second = root["outputs"]!["service.json"]!.DeepClone();
        second["id"] = "second";
        second["projection"]!["when"]!["value"] = "second";
        root["outputs"]!["service2.json"] = second;
        Definition definition = DefinitionFixture.Parse(root.ToJsonString());
        AnswerSnapshot answers = DefinitionFixture.Answers("""{"service.name":"first"}""");

        using DefinitionBundleResult explicitSelection = DefinitionBundleComposer.Compose(definition.Preparation, ["config", "second"], answers);
        await Assert.That(explicitSelection.Succeeded).IsFalse();
        await Assert.That(explicitSelection.Artifacts).IsEmpty();
        await Assert.That(explicitSelection.Diagnostics.Single().Code).IsEqualTo("artifact-omitted");
        using DefinitionBundleResult active = DefinitionBundleComposer.ComposeActive(definition.Preparation, answers);
        await Assert.That(active.Succeeded).IsTrue();
        await Assert.That(active.Artifacts.Single().ArtifactId).IsEqualTo("config");
        await Assert.That(Encoding.UTF8.GetString(active.Artifacts.Single().Bytes.Span)).IsEqualTo("""{"name":"first"}""");

        using DefinitionBundleResult inactive = DefinitionBundleComposer.ComposeActive(definition.Preparation,
            DefinitionFixture.Answers("""{"service.name":"neither"}"""));
        await Assert.That(inactive.Artifacts).IsEmpty();
        await Assert.That(inactive.Diagnostics.Single().Code).IsEqualTo("artifact-empty");
        using DefinitionBundleResult invalid = DefinitionBundleComposer.ComposeActive(definition.Preparation, DefinitionFixture.Answers("{}"));
        await Assert.That(invalid.Artifacts).IsEmpty();
        await Assert.That(invalid.Diagnostics.Single().Code).IsEqualTo("value-required");
    }

    [Test]
    public async Task ActiveBundleRejectsIncompatibleShapesBeforePreparation()
    {
        JsonNode root = JsonNode.Parse(DefinitionFixture.Json)!;
        root["outputs"]!["service1.env"] = JsonNode.Parse("""
            {"id":"bad","format":"dotenv","targetUpdateMode":"create","restartRequirement":"none",
             "projection":{"op":"literal","value":[]}}
            """);
        await Assert.That(() => DefinitionFixture.Parse(root.ToJsonString())).Throws<DefinitionException>();
    }

    [Test]
    public async Task ActiveBundleRetainsTheAggregateOutputLimit()
    {
        using DefinitionBundleResult result = DefinitionBundleComposer.ComposeActive(Definition(64).Preparation,
            DefinitionFixture.Answers("{\"service.name\":\"" + new string('x', CompositionLimits.DefaultScalarCharacters) + "\"}"));
        await Assert.That(result.Artifacts).IsEmpty();
        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("bundle-limit");
    }

    private static Definition Definition(int count)
    {
        JsonNode root = JsonNode.Parse(DefinitionFixture.Json)!;
        JsonObject outputs = root["outputs"]!.AsObject();
        for (int index = 1; index < count; index++)
        {
            JsonNode artifact = outputs["service.json"]!.DeepClone();
            artifact["id"] = (index % 3) switch { 1 => "dotenv" + index, 2 => "yaml" + index, _ => "config" + index };
            artifact["format"] = count == 64 ? "json" : (index % 3) switch { 1 => "dotenv", 2 => "yaml", _ => "json" };
            if (count != 64 && index % 3 == 1)
                artifact["projection"]!["members"]!["NAME"] = artifact["projection"]!["members"]!["name"]!.DeepClone();
            if (count != 64 && index % 3 == 1)
                artifact["projection"]!["members"]!.AsObject().Remove("name");
            outputs["service" + index + "." + ((index % 3) switch { 1 => "env", 2 => "yaml", _ => "json" })] = artifact;
        }
        if (count == 64) root["configuration"]!["properties"]!["service.name"]!["maxLength"] = CompositionLimits.DefaultScalarCharacters;
        return DefinitionFixture.Parse(root.ToJsonString());
    }

    internal sealed class PreparationMeasurement : IDisposable
    {
        private readonly Activity _activity;
        private readonly Action<string>? _composed;
        private readonly ActivityListener _listener;
        public PreparationMeasurement(Activity activity, Action<string>? composed = null)
        {
            _activity = activity;
            _composed = composed;
            _listener = new()
            {
                ShouldListenTo = source => source.Name == "Configurator.Core.Preparation",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
                ActivityStarted = OnStarted
            };
            ActivitySource.AddActivityListener(_listener);
        }
        public int Validations { get; private set; }
        public List<bool> DraftModes { get; } = [];
        public List<string> Composed { get; } = [];
        private void OnStarted(Activity activity)
        {
            if (!ReferenceEquals(objA: activity.Parent, objB: _activity)) return;
            if (activity.OperationName == "ValidationCompleted")
            {
                Validations++;
                DraftModes.Add((bool)activity.GetTagItem("draft")!);
            }
            if (activity.OperationName == "ArtifactComposed")
            {
                string id = (string)activity.GetTagItem("artifact.id")!;
                Composed.Add(id);
                _composed?.Invoke(id);
            }
        }
        public void Dispose() => _listener.Dispose();
    }
}
