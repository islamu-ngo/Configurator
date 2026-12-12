namespace Configurator.Core.Tests.Profiles;

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Profiles;
using Configurator.Core.Tests.Definitions;

internal sealed partial class ProfileCompositionTests
{
    private const string Hidden = "synthetic-retained-composition-sentinel";
    private const string Properties = """
        {"token":{"type":"string","x-configurator":{"sensitivity":"secret"}},
         "endpoint":{"type":"string","x-configurator":{"sensitivity":"public"}}}
        """;

    [Test]
    public async Task AdmittedFixtureSupportsOrdinaryCompleteComposition()
    {
        Definition definition = Definition(Properties, required: ["token", "endpoint"]);
        AnswerSnapshot answers = Answers($$"""{"token":"{{Hidden}}","endpoint":"old"}""");
        await Assert.That(DefinitionValidator.Validate(definition.Preparation, answers).IsReady).IsTrue();
        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, definition.Preparation.Artifacts[0].Id, answers);
        using DefinitionArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(artifact!.Bytes.Span))
            .IsEqualTo($$"""{"endpoint":"old","token":"{{Hidden}}"}""");
    }

    [Test]
    public async Task RetainedValuesReachOnlyTheDeliberateSinkAndItsOwnedCopyClears()
    {
        Definition definition = Definition(Properties, required: ["token", "endpoint"]);
        using UnlockedProfile profile = Profile(definition, $$"""{"token":"{{Hidden}}","endpoint":"old"}""");
        AnswerSnapshot replacements = Answers("""{"endpoint":"new"}""", 17);
        using var input = new ProfileCompositionInput(profile, definition, replacements);
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(artifact!.InputRevision).IsEqualTo(17L);
        await Assert.That(artifact.Sensitivity).IsEqualTo(ArtifactSensitivity.Restricted);
        await Assert.That(JsonSerializer.Serialize(new { input, result, replacements })).DoesNotContain(Hidden);
        await Assert.That(input.ToString() + result + artifact).DoesNotContain(Hidden);

        ReadOnlyMemory<byte> borrowed = default;
        string delivered = "";
        await artifact.WriteToNativeSaveAsync((bytes, _) =>
        {
            borrowed = bytes;
            delivered = Encoding.UTF8.GetString(bytes.Span);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(delivered).IsEqualTo($$"""{"endpoint":"new","token":"{{Hidden}}"}""");
        await Assert.That(borrowed.Length > 0 && borrowed.Span.IndexOfAnyExcept((byte)0) == -1).IsTrue();
        await Assert.That(async () => await artifact.WriteToBrowserDownloadAsync((_, _) => ValueTask.CompletedTask).ConfigureAwait(continueOnCapturedContext: false))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task NestedPublicReplacementPreservesOnlyEligibleFixedSecretSiblings()
    {
        Definition definition = Definition("""
            {"connection":{"type":"object","additionalProperties":false,"required":["token","endpoint"],
             "x-configurator":{"sensitivity":"public"},"properties":{
              "token":{"type":"string","x-configurator":{"sensitivity":"secret"}},
              "endpoint":{"type":"string","x-configurator":{"sensitivity":"public"}}}}}
            """, required: ["connection"]);
        using UnlockedProfile profile = Profile(definition, $$$"""{"connection":{"token":"{{{Hidden}}}","endpoint":"old"}}""");
        using var input = new ProfileCompositionInput(profile, definition, Answers("""{"connection":{"endpoint":"new"}}"""));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(await Download(artifact!).ConfigureAwait(continueOnCapturedContext: false))
            .IsEqualTo($$$"""{"connection":{"endpoint":"new","token":"{{{Hidden}}}"}}""");
    }

    [Test]
    public async Task NewRequiredPublicAnswerDoesNotPreventUnchangedSecretCarry()
    {
        Definition source = Definition(Properties, required: ["token", "endpoint"]);
        Definition target = Definition("""
            {"token":{"type":"string","x-configurator":{"sensitivity":"secret"}},
             "endpoint":{"type":"string","x-configurator":{"sensitivity":"public"}},
             "region":{"type":"string","x-configurator":{"sensitivity":"public"}}}
            """, 2, ["token", "endpoint", "region"]);
        using UnlockedProfile profile = Profile(source, $$"""{"token":"{{Hidden}}","endpoint":"old"}""");
        using var input = new ProfileCompositionInput(profile, target, Answers("""{"region":"west"}"""));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, target.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(await Download(artifact!).ConfigureAwait(continueOnCapturedContext: false))
            .IsEqualTo($$"""{"endpoint":"old","region":"west","token":"{{Hidden}}"}""");
    }

    [Test]
    public async Task TightenedSecretPolicyRequiresReplacementDespiteIncidentalValidity()
    {
        Definition source = Definition(Properties, required: ["token"]);
        Definition target = Definition("""
            {"token":{"type":"string","minLength":5,"x-configurator":{"sensitivity":"secret"}},
             "endpoint":{"type":"string","x-configurator":{"sensitivity":"public"}}}
            """, 2, ["token"]);
        await Assert.That(DefinitionValidator.Validate(target.Preparation, Answers($$"""{"token":"{{Hidden}}"}""")).IsReady).IsTrue();
        using UnlockedProfile profile = Profile(source, $$"""{"token":"{{Hidden}}"}""");
        using var input = new ProfileCompositionInput(profile, target, Answers("{}"));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, target.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Diagnostics.Any(item => item.Code == "value-required")).IsTrue();
        await Assert.That(JsonSerializer.Serialize(result)).DoesNotContain(Hidden);

        using var replacement = new ProfileCompositionInput(profile, target, Answers("""{"token":"synthetic-replacement"}"""));
        ProfileArtifactResult replaced = ProfileArtifactComposer.Compose(replacement, target.Preparation.Artifacts[0].Id);
        using ProfileArtifact? replacedArtifact = replaced.Artifact;
        await Assert.That(replaced.Succeeded).IsTrue();
        await Assert.That(await Download(replacedArtifact!).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo("""{"token":"synthetic-replacement"}""");
    }

    [Test]
    public async Task NestedSecretTighteningRejectsIncidentallyValidRetainedValue()
    {
        Definition source = Definition("""
            {"connection":{"type":"object","additionalProperties":false,"required":["token"],
             "x-configurator":{"sensitivity":"public"},"properties":{
              "token":{"type":"string","minLength":2,"x-configurator":{"sensitivity":"secret"}},
              "endpoint":{"type":"string","x-configurator":{"sensitivity":"public"}}}}}
            """, required: ["connection"]);
        Definition target = Definition("""
            {"connection":{"type":"object","additionalProperties":false,"required":["token"],
             "x-configurator":{"sensitivity":"public"},"properties":{
              "token":{"type":"string","minLength":5,"x-configurator":{"sensitivity":"secret"}},
              "endpoint":{"type":"string","x-configurator":{"sensitivity":"public"}}}}}
            """, 2, ["connection"]);
        string retained = $$$"""{"connection":{"token":"{{{Hidden}}}","endpoint":"old"}}""";
        await Assert.That(DefinitionValidator.Validate(source.Preparation, Answers(retained)).IsReady).IsTrue();
        await Assert.That(DefinitionValidator.Validate(target.Preparation, Answers(retained)).IsReady).IsTrue();
        using UnlockedProfile profile = Profile(source, retained);
        using var input = new ProfileCompositionInput(profile, target, Answers("""{"connection":{"endpoint":"new"}}"""));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, target.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Diagnostics.Any(item => item.Code == "value-required")).IsTrue();
        await Assert.That(ProfileUpgradePlanner.Plan(profile, target).Fields.Single().Eligibility)
            .IsEqualTo(ProfileCarryEligibility.ReplacementRequired);
        await Assert.That(JsonSerializer.Serialize(result)).DoesNotContain(Hidden);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ClonedPermanentExclusionsPreventOriginalValuesReturningAfterUndo(bool required)
    {
        Definition definition = Definition(Properties, required: required ? ["token"] : []);
        using UnlockedProfile profile = Profile(definition, $$"""{"token":"{{Hidden}}","endpoint":"old"}""");
        var exclusions = new HashSet<DefinitionPath> { DefinitionPath.Parse("/token") };
        using var input = new ProfileCompositionInput(profile, definition, Answers("{}"), exclusions);
        exclusions.Clear();
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsEqualTo(!required);
        if (required)
            await Assert.That(result.Diagnostics.Any(item => item.Code == "value-required")).IsTrue();
        else
            await Assert.That(await Download(artifact!).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo("""{"endpoint":"old"}""");

        using var replacement = new ProfileCompositionInput(profile, definition,
            Answers("""{"token":"replacement"}"""), new HashSet<DefinitionPath> { DefinitionPath.Parse("/token") });
        ProfileArtifactResult replaced = ProfileArtifactComposer.Compose(replacement, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? replacedArtifact = replaced.Artifact;
        await Assert.That(await Download(replacedArtifact!).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo("""{"endpoint":"old","token":"replacement"}""");
    }

    [Test]
    public async Task ExplicitOmissionSuppressesRetainedValues()
    {
        Definition definition = Definition(Properties);
        using UnlockedProfile profile = Profile(definition, $$"""{"token":"{{Hidden}}","endpoint":"old"}""");
        using var input = new ProfileCompositionInput(profile, definition,
            Answers("{}", omitted: [DefinitionPath.Parse("/token")]));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(await Download(artifact!).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo("""{"endpoint":"old"}""");
    }

    [Test]
    public async Task StoredFixedOmissionSuppressesInitialValueUntilExplicitlyReplaced()
    {
        Definition definition = Definition("""
            {"endpoint":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":"initial"}}}
            """);
        using UnlockedProfile profile = Profile(definition, "{}", [DefinitionPath.Parse("/endpoint")]);
        using var input = new ProfileCompositionInput(profile, definition, Answers("{}"));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(await Download(artifact!).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo("{}");

        using var replacement = new ProfileCompositionInput(profile, definition, Answers("""{"endpoint":"replacement"}"""));
        ProfileArtifactResult replaced = ProfileArtifactComposer.Compose(replacement, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? replacementArtifact = replaced.Artifact;
        await Assert.That(replaced.Succeeded).IsTrue();
        await Assert.That(await Download(replacementArtifact!).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo("""{"endpoint":"replacement"}""");
    }

    [Test]
    public async Task CollectionRowsNeverCarryByOrdinal()
    {
        Definition definition = Definition("""
            {"rows":{"type":"array","items":{"type":"object","additionalProperties":false,
             "x-configurator":{"sensitivity":"public"},"required":["token"],"properties":{
              "name":{"type":"string","x-configurator":{"sensitivity":"public"}},
              "token":{"type":"string","x-configurator":{"sensitivity":"secret"}}}}}}
            """, required: ["rows"]);
        using UnlockedProfile profile = Profile(definition, $$"""{"rows":[{"name":"first","token":"{{Hidden}}"}]}""");
        using var input = new ProfileCompositionInput(profile, definition, Answers("""{"rows":[{"name":"different"}]}"""));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(JsonSerializer.Serialize(result)).DoesNotContain(Hidden);
    }

    [Test]
    public async Task TargetScopeUsesReplacementSelectorsAndRejectsOtherArtifacts()
    {
        Definition definition = DefinitionDeploymentScopeTests.Create();
        using UnlockedProfile profile = Profile(definition,
            $$"""{"scope":"all","endpoint":"old","workerSecret":"{{Hidden}}"}""");
        using var input = new ProfileCompositionInput(profile, definition, Answers("""{"scope":"dashboard","endpoint":"new"}"""));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, "dashboard");
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(await Download(artifact!).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo("""{"endpoint":"new"}""");
        ProfileArtifactResult forbidden = ProfileArtifactComposer.Compose(input, "worker");
        using ProfileArtifact? forbiddenArtifact = forbidden.Artifact;
        await Assert.That(forbidden.Succeeded).IsFalse();
        await Assert.That(forbidden.Diagnostics.Single().Code).IsEqualTo("artifact-context");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RetiringScopeOrProfilePreventsPreparedOutputDisclosure(bool retireProfile)
    {
        Definition definition = Definition(Properties);
        using UnlockedProfile profile = Profile(definition, $$"""{"token":"{{Hidden}}"}""");
        using var input = new ProfileCompositionInput(profile, definition, Answers("{}"));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        if (retireProfile) profile.Dispose();
        else input.Dispose();
        bool entered = false;
        await Assert.That(async () => await artifact!.WriteToNativeSaveAsync((_, _) =>
        {
            entered = true;
            return ValueTask.CompletedTask;
        }).ConfigureAwait(continueOnCapturedContext: false)).Throws<ObjectDisposedException>();
        await Assert.That(entered).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RetirementAtCompositionCompletionCannotPublishLateOutput(bool cancel)
    {
        Definition definition = Definition(Properties);
        using UnlockedProfile profile = Profile(definition, $$"""{"token":"{{Hidden}}"}""");
        using var input = new ProfileCompositionInput(profile, definition, Answers("{}"));
        using var cancellation = new CancellationTokenSource();
        using var activity = new Activity(nameof(RetirementAtCompositionCompletionCannotPublishLateOutput));
        activity.Start();
        using var measurement = new DefinitionBundleTests.PreparationMeasurement(activity, _ =>
        {
            if (cancel) cancellation.Cancel();
            else input.Dispose();
        });
        if (cancel)
            await Assert.That(() => ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id, cancellation.Token))
                .Throws<OperationCanceledException>();
        else
            await Assert.That(() => ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id))
                .Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task FailingSinkClearsItsCopyAndConsumesOutput()
    {
        Definition definition = Definition(Properties);
        using UnlockedProfile profile = Profile(definition, $$"""{"token":"{{Hidden}}"}""");
        using var input = new ProfileCompositionInput(profile, definition, Answers("{}"));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(input, definition.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        ReadOnlyMemory<byte> borrowed = default;
        await Assert.That(async () => await artifact!.WriteToBrowserDownloadAsync((bytes, _) =>
        {
            borrowed = bytes;
            throw new InvalidOperationException("synthetic-sink-failure");
        }).ConfigureAwait(continueOnCapturedContext: false)).Throws<InvalidOperationException>();
        await Assert.That(borrowed.Length > 0 && borrowed.Span.IndexOfAnyExcept((byte)0) == -1).IsTrue();
        await Assert.That(async () => await artifact!.WriteToNativeSaveAsync((_, _) => ValueTask.CompletedTask).ConfigureAwait(continueOnCapturedContext: false))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task ConflictingTargetRevisionCannotCreateCompositionScope()
    {
        Definition source = Definition(Properties);
        Definition conflicting = Definition("""{"different":{"type":"boolean"}}""");
        using UnlockedProfile profile = Profile(source, "{}");
        await Assert.That(() => new ProfileCompositionInput(profile, conflicting, Answers("{}"))).Throws<DefinitionException>();
    }

    private static async Task<string> Download(ProfileArtifact artifact)
    {
        string result = "";
        await artifact.WriteToBrowserDownloadAsync((bytes, _) =>
        {
            result = Encoding.UTF8.GetString(bytes.Span);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(continueOnCapturedContext: false);
        return result;
    }

    private static AnswerSnapshot Answers(string json, long revision = 0, IEnumerable<DefinitionPath>? omitted = null)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return new(revision, document.RootElement.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal), omitted);
    }

    private static UnlockedProfile Profile(Definition definition, string json, IEnumerable<DefinitionPath>? omitted = null)
    {
        byte[] payload = ProfilePayloadCodec.Serialize(definition, Answers(json, omitted: omitted), ProfileProtectionMode.ImportUpgradeOnly,
            profileId: Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), snapshotId: Guid.NewGuid(), definitionSource: "synthetic-source", environmentContext: "synthetic-environment");
        try { return ProfilePayloadCodec.Admit(payload); }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    private static Definition Definition(string properties, int revision = 1, string[]? required = null)
    {
        JsonNode source = JsonNode.Parse("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"b1fc3999-8668-4d78-8a66-b6c9cd5f30da","revision":1},
             "project":{"id":"synthetic.composition","name":"Synthetic composition"},"applicationVersions":["1.0"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{}},
             "outputs":{"settings.json":{"format":"json"}}}
            """)!;
        source["identity"]!["revision"] = revision;
        source["configuration"]!["properties"] = JsonNode.Parse(properties);
        if (required is not null) source["configuration"]!["required"] = JsonSerializer.SerializeToNode(required);
        return DefinitionAuthoringCompiler.Compile(DefinitionAuthoringCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())));
    }
}
