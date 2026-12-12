using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Presentation;

namespace Configurator.Architecture.Tests;

internal sealed class OutputGuidanceProviderTests
{
    private const string EventStoreSource = "store/islamu-event/islamu-event-v0.1.json";
    private static readonly string[] Names =
    [
        "isOfficialInstance", "jurisdictionCountryCode", "legalName", "operatorId",
        "operatorKindCode", "publicName", "websiteUrl"
    ];

    [Test]
    [Arguments("examples/islamu-event/configurator.json")]
    [Arguments(EventStoreSource)]
    public async Task SevenSameEntityDraftLinksRetainCompatiblePublicSourceAndSensitiveDestination(string path)
    {
        JsonNode source = JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: path)).ConfigureAwait(continueOnCapturedContext: true))!;
        JsonNode properties = source["configuration"]!["properties"]!;
        JsonNode bootstrap = properties["identity"]!["properties"]!["operatorIdentity"]!["properties"]!;
        JsonNode document = properties["operatorIdentity"]!["properties"]!["document"]!["properties"]!;
        foreach (JsonNode ancestor in new[]
        {
            source["configuration"]!, properties["identity"]!,
            properties["identity"]!["properties"]!["operatorIdentity"]!
        })
            await Assert.That(ancestor["x-configurator"]!["sensitivity"]!.GetValue<string>()).IsEqualTo("public");
        foreach (string name in Names)
        {
            await Assert.That(bootstrap[name]!["type"]!.GetValue<string>())
                .IsEqualTo(name == "isOfficialInstance" ? "boolean" : "string");
            await Assert.That(document[name]!["type"]!.GetValue<string>())
                .IsEqualTo(name == "isOfficialInstance" ? "boolean" : "string");
            await Assert.That(bootstrap[name]!["x-configurator"]!["sensitivity"]!.GetValue<string>()).IsEqualTo("public");
            await Assert.That(document[name]!["x-configurator"]!["sensitivity"]!.GetValue<string>()).IsEqualTo("sensitive");
            await Assert.That(document[name]!["x-configurator"]!["suggestedFrom"]!["pointer"]!.GetValue<string>())
                .IsEqualTo("/identity/operatorIdentity/" + name);
        }
        await Assert.That(bootstrap["operatorKindCode"]!["enum"]!.AsArray().Count).IsEqualTo(5);
        await Assert.That(bootstrap["websiteUrl"]!["format"]!.GetValue<string>()).IsEqualTo("uri");
        await Assert.That(document["websiteUrl"]!["format"]).IsNull();
        await Assert.That(document["operatorKindCode"]!["enum"]).IsNull();
        _ = Compile(path);
    }

    [Test]
    [Arguments("Bootstrap", "MultiTenant", true, 3)]
    [Arguments("ValidateOnly", "SingleTenant", true, 2)]
    [Arguments("Off", "MultiTenant", false, 1)]
    [Arguments("Off", "SingleTenant", false, 0)]
    [Arguments("Bootstrap", "SingleTenant", false, 1)]
    [Arguments("ValidateOnly", "MultiTenant", false, 2)]
    [Arguments("Off", "SingleTenant", true, 1)]
    public async Task EnvironmentGuidanceUsesActualHostingModesAndOperatorPresence(
        string mode, string tenancy, bool identity, int count)
    {
        using var form = new DefinitionFormModel(Compile("examples/islamu-event/configurator.json").Preparation);
        form.SetValue(["hosting"], JsonSerializer.SerializeToElement(new
        {
            deploymentMode = tenancy,
            configurationManifest = new { mode }
        }));
        if (identity) SupplyBootstrap(form);
        string[] eligible = form.EligibleArtifacts.Select(artifact => artifact.Id).ToArray();
        var context = form.CaptureOutputExportContext(form.InputRevision, eligible);
        await Assert.That(form.RecordOutputExport(context, eligible, DefinitionOutputDeliveryKind.DownloadRequested)).IsTrue();
        var targets = form.OutputWorkflow.ProposedNextActions.Select(action => action.TargetOption).ToArray();
        await Assert.That(targets.Length).IsEqualTo(count);
        await Assert.That(targets.Contains("configuration-manifest")).IsEqualTo(mode != "Off");
        await Assert.That(targets.Contains("tenant-package")).IsEqualTo(tenancy == "MultiTenant");
        await Assert.That(targets.Contains("operator-identity")).IsEqualTo(identity);
    }

    [Test]
    public async Task RetainedInactiveBootstrapSupportsSevenExplicitTransfersAndMissingIdSupportsNone()
    {
        using var form = new DefinitionFormModel(Compile("examples/islamu-event/configurator.json").Preparation);
        await Assert.That(form.ReviewOutputTransition("operator-identity").Candidates.Count).IsEqualTo(0);
        SupplyBootstrap(form);
        await Assert.That(form.ReviewOutputTransition("operator-identity").Candidates.Count).IsEqualTo(7);
        form.SelectOutput("operator-identity");
        await Assert.That(form.Validate().Fields.Single(field => field.Definition.Name == "identity").IsActive).IsFalse();
        var review = form.ReviewOutputTransition("operator-identity");
        await Assert.That(review.Candidates.Count).IsEqualTo(7);
        await Assert.That(form.ApplyTransfer(review, review.Candidates.Select(candidate => candidate.Id).ToArray()).Succeeded).IsTrue();
        string[] expected = ["false", "\"ZZ\"", "\"Synthetic Operator\"", "\"synthetic-operator\"",
            "\"individual\"", "\"Synthetic\"", "\"https://example.invalid\""];
        for (int index = 0; index < Names.Length; index++)
        {
            await Assert.That(form.Validate().TryGetEffectiveValue(
                DefinitionPath.Parse("/operatorIdentity/document/" + Names[index]), out var value)).IsTrue();
            await Assert.That(value.GetRawText()).IsEqualTo(expected[index]);
        }
        string[] eligible = form.EligibleArtifacts.Select(artifact => artifact.Id).ToArray();
        var context = form.CaptureOutputExportContext(form.InputRevision, eligible);
        form.RecordOutputExport(context, eligible, DefinitionOutputDeliveryKind.DownloadRequested);
        await Assert.That(form.OutputWorkflow.ProposedNextActions.Single().TargetOption).IsEqualTo("legal-drafts");
    }

    [Test]
    public async Task OperatorTaskWithoutDocumentIdDoesNotProposeLegalDrafts()
    {
        using var form = new DefinitionFormModel(Compile(EventStoreSource).Preparation);
        form.SelectOutput("operator-identity");
        string[] eligible = form.EligibleArtifacts.Select(artifact => artifact.Id).ToArray();
        var context = form.CaptureOutputExportContext(form.InputRevision, eligible);
        form.RecordOutputExport(context, eligible, DefinitionOutputDeliveryKind.DownloadRequested);
        await Assert.That(form.OutputWorkflow.ProposedNextActions.Count).IsEqualTo(0);
    }

    [Test]
    public async Task EventHasOneDevelopmentSourceWithStableFamilyAndNoQualityFindings()
    {
        string entry = Path.Combine(path1: ReleaseTestPaths.Root, path2: EventStoreSource);
        string[] files = Directory.GetFiles(Path.GetDirectoryName(entry)!, "*", SearchOption.AllDirectories);
        await Assert.That(files).IsEquivalentTo([entry]);
        byte[] example = await File.ReadAllBytesAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: "examples/islamu-event/configurator.json")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await File.ReadAllBytesAsync(entry).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(example)).IsTrue();
        Definition current = Compile(EventStoreSource);
        await Assert.That(current.FamilyId).IsEqualTo(Guid.Parse("f79259e8-af23-49b0-8d8d-6e371cc96080"));
        await Assert.That(DefinitionQualityLinter.Lint(current.Preparation)).IsEmpty();
    }

    [Test]
    [Arguments("examples/minimal-self-hosted/configurator.yaml")]
    [Arguments("examples/grafana-13.2.2/configurator.yaml")]
    [Arguments("examples/secret-generation/configurator.yaml")]
    public async Task NonTaskExamplesRemainQuiet(string path)
    {
        Definition definition = DefinitionAuthoringCompiler.Compile(
            DefinitionAuthoringCodec.ParseYaml(await File.ReadAllBytesAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: path)).ConfigureAwait(continueOnCapturedContext: true)));
        using var form = new DefinitionFormModel(definition.Preparation);
        await Assert.That(form.OutputWorkflow.ProposedNextActions.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ManuallySuppliedSyntheticOperatorArtifactPreservesGoldenBytes()
    {
        Definition current = Compile(EventStoreSource);
        using var form = new DefinitionFormModel(current.Preparation);
        form.SelectOutput("operator-identity");
        string example = Path.Combine(path1: ReleaseTestPaths.Root, path2: "examples/islamu-event");
        using JsonDocument input = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(path1: example, path2: "answers/operator-identity.json")).ConfigureAwait(continueOnCapturedContext: true));
        JsonElement values = input.RootElement.GetProperty("values");
        form.SetValue(["operation"], values.GetProperty("operation"));
        form.SetValue(["operatorIdentity"], values.GetProperty("operatorIdentity"));
        var artifact = DefinitionArtifactComposer.Compose(current.Preparation, "operator-identity", form.Snapshot());
        await Assert.That(artifact.Succeeded).IsTrue()
            .Because(string.Join(",", artifact.Diagnostics.Select(diagnostic => diagnostic.Code)));
        byte[] expected = await File.ReadAllBytesAsync(Path.Combine(path1: example, path2: "expected/operator-identity.json")).ConfigureAwait(continueOnCapturedContext: true);
        using var prepared = artifact.Artifact!;
        await Assert.That(prepared.Bytes.Span.SequenceEqual(expected)).IsTrue();
    }

    private static Definition Compile(string path) => DefinitionAuthoringCompiler.Compile(
        DefinitionAuthoringCodec.ParseJson(File.ReadAllBytes(Path.Combine(path1: ReleaseTestPaths.Root, path2: path))));

    private static void SupplyBootstrap(DefinitionFormModel form) =>
        form.SetValue(["identity"], JsonSerializer.SerializeToElement(new
        {
            bootstrapMode = "Interactive",
            operatorIdentity = new
            {
                isOfficialInstance = false,
                jurisdictionCountryCode = "ZZ",
                legalName = "Synthetic Operator",
                operatorId = "synthetic-operator",
                operatorKindCode = "individual",
                publicName = "Synthetic",
                websiteUrl = "https://example.invalid"
            }
        }));
}
