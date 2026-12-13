namespace Configurator.Presentation.Tests.Store;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Presentation.Store;

internal sealed class DefinitionStoreIndexParserTests
{
    [Test]
    public async Task DiscoveryAliasesSelectTheSameSnapshotButCannotAlterItsCanonicalMetadata()
    {
        Definition definition = ReadDefinition();
        DefinitionStoreProject project = Parse(Project(definition));
        DefinitionStoreRevision revision = project.FindCompatibleVersion("1.1")!;
        await Assert.That(revision).IsSameReferenceAs(project.FindCompatibleVersion("1")!);
        await Assert.That(project.FindCompatibleVersion("1.2")).IsNull();
        await Assert.That(revision.SnapshotPath).IsEqualTo("definitions/archive/archive-1.json");
        await Assert.That(DefinitionStoreIndexParser.MatchesDefinition(project, revision, definition)).IsTrue();

        DefinitionStoreRevision[] altered =
        [
            revision with { Publisher = "unrelated" },
            revision with { Digest = new string('b', 64) },
            revision with { EntryPoints = ["unrelated"] },
            revision with { ApplicationVersions = ["1", "1.1"] },
            revision with { Locales = ["unrelated"] },
            revision with { OutputNames = ["unrelated.json"] }
        ];
        foreach (DefinitionStoreRevision candidate in altered)
            await Assert.That(DefinitionStoreIndexParser.MatchesDefinition(project, candidate, definition)).IsFalse();
    }

    [Test]
    public async Task FixtureEvidenceMustFollowTheHighestRevisionRegardlessOfArrayOrder()
    {
        Definition definition = ReadDefinition();
        JsonObject project = Project(definition);
        JsonArray revisions = project["revisions"]!.AsArray();
        JsonNode newer = revisions[0]!.DeepClone();
        string digest = new('b', 64);
        newer["revision"] = 2;
        newer["digest"] = digest;
        newer["softwareVersion"] = "2";
        newer["applicationVersions"] = new JsonArray("2");
        newer["compatibleVersions"] = new JsonArray("2");
        newer["snapshotPath"] = "definitions/archive/archive-2.json";
        revisions.Add(newer);

        await Assert.That(() => Parse(project)).Throws<DefinitionStoreException>();
        project["conformance"]!["definitionDigest"] = digest;
        DefinitionStoreProject accepted = Parse(project);
        await Assert.That(accepted.Revisions[0].Revision).IsEqualTo(2);
        await Assert.That(accepted.Conformance!.DefinitionDigest).IsEqualTo(digest);
        await Assert.That(accepted.Conformance.FixtureDigest).IsEqualTo(new string('a', 64));
        await Assert.That(accepted.FindCompatibleVersion("1.1")!.Digest).IsEqualTo(definition.Digest.Value);
    }

    [Test]
    [Arguments("fixtureDigest", null)]
    [Arguments("fixtureDigest", "unverified")]
    [Arguments("recordedAt", "2026-02-29")]
    [Arguments("claimBoundary", "This grants target apply rights.")]
    [Arguments("claimBoundary", "This is a SIGNED RELEASE.")]
    [Arguments("evidenceKind", "publisher-authenticated")]
    public async Task InvalidEvidenceCannotPromoteAValidSnapshot(string member, string? value)
    {
        JsonObject project = Project(ReadDefinition());
        JsonObject evidence = project["conformance"]!.AsObject();
        if (value is null) evidence.Remove(member);
        else evidence[member] = value;
        await Assert.That(() => Parse(project)).Throws<DefinitionStoreException>();
    }

    [Test]
    [Arguments("http://publisher.example/archive")]
    [Arguments("https://publisher.example/archive?query=synthetic")]
    [Arguments("https://publisher.example/archive#fragment")]
    [Arguments("https://127.0.0.1/archive")]
    [Arguments("https://publisher.example/%2e%2e/archive")]
    public async Task RepositoryMetadataRejectsUnsafeDiscoveryLinks(string repository)
    {
        JsonObject project = Project(ReadDefinition());
        project["sourceRepository"] = repository;
        await Assert.That(() => Parse(project)).Throws<DefinitionStoreException>();
    }

    private static Definition ReadDefinition()
    {
        using Stream source = typeof(DefinitionStoreIndexParserTests).Assembly.GetManifestResourceStream("Conformance.RootMap")!;
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return DefinitionSourceCodec.ParseJson(buffer.ToArray());
    }

    private static DefinitionStoreProject Parse(JsonObject project) =>
        DefinitionStoreIndexParser.ParseIndex(JsonSerializer.SerializeToUtf8Bytes(
            new { schemaVersion = "0.0.1", projects = new[] { project } })).Single();

    private static JsonObject Project(Definition definition) => JsonSerializer.SerializeToNode(new
    {
        projectId = "archive",
        name = "Archive retention",
        description = "Synthetic retention policy",
        sourceRepository = "https://publisher.example/archive",
        license = "MIT",
        tags = new JsonArray("local-archive"),
        applicationId = "synthetic.archive-retention",
        familyId = "8591fb92-bf75-45cc-b114-66bd6bcbf37f",
        revisions = new[]
        {
            new
            {
                revision = 1,
                digest = definition.Digest.Value,
                publisher = definition.Publisher,
                title = "Synthetic archive retention",
                applicationVersions = new JsonArray("1"),
                softwareVersion = "1",
                development = false,
                compatibleVersions = new JsonArray("1", "1.1"),
                entryPoints = definition.EntryPoints,
                locales = definition.Preparation.Locales,
                outputNames = new JsonArray("retention.json"),
                snapshotPath = "definitions/archive/archive-1.json"
            }
        },
        conformance = new
        {
            evidenceKind = "fixture-verified",
            definitionDigest = definition.Digest.Value,
            fixtureDigest = new string('a', 64),
            engineVersion = "0.0.1",
            recordedAt = "2026-10-31T12:00:00Z",
            claimBoundary = "The fixture verifies only the prepared shape."
        }
    })!.AsObject();
}
