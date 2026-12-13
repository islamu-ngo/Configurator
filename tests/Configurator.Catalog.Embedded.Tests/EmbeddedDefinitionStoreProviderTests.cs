namespace Configurator.Catalog.Embedded.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Presentation.Store;

internal sealed class EmbeddedDefinitionStoreProviderTests
{
    [Test]
    public async Task VersionNamedSnapshotAdmitsExactCanonicalBytesWithSeparateAlias()
    {
        Definition definition = Revision(Definition(), 7, "v0.1");
        JsonObject project = Project(id: "demo", name: "Demo", definition);
        JsonObject revision = project["revisions"]![0]!.AsObject();
        revision["softwareVersion"] = "v0.1";
        revision["development"] = false;
        revision["compatibleVersions"] = new JsonArray("v0.1", "v0.1-preview.1");
        revision["snapshotPath"] = "definitions/demo/demo-v0.1.json";
        var resources = Resources(Index(project));
        resources.Add("Configurator.Store.definitions/demo/demo-v0.1.json", definition.CanonicalBytes.ToArray());
        using var provider = new EmbeddedDefinitionStoreProvider(resources.Open);

        DefinitionStoreResult opened = await provider.OpenAsync("demo", 7).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(opened).IsTypeOf<DefinitionStoreSuccess>();
        var success = (DefinitionStoreSuccess)opened;
        await Assert.That(success.Definition.Digest).IsEqualTo(definition.Digest);
        await Assert.That(string.Join(',', success.Definition.ApplicationVersions)).IsEqualTo("v0.1");
    }

    [Test]
    public async Task IndexRejectsMissingCanonicalVersionAndAmbiguousAliases()
    {
        Definition first = Revision(Definition(), 1, "1.2.3");
        Definition second = Revision(first, 2, "2.0.0");
        JsonObject missing = Project(id: "demo", name: "Demo", first);
        missing["revisions"]![0]!["compatibleVersions"] = new JsonArray("1.2.4");
        JsonObject collision = Project(id: "demo", name: "Demo", first, second);
        collision["revisions"]![1]!["compatibleVersions"] = new JsonArray("2.0.0", "1.2.3");
        JsonObject competing = Project(id: "alternate", name: "Alternate", second);
        competing["revisions"]![0]!["compatibleVersions"] = new JsonArray("2.0.0", "1.2.3");
        JsonObject development = Project(id: "demo", name: "Demo", first);
        development["revisions"]![0]!["development"] = true;
        development["revisions"]![0]!["compatibleVersions"] = new JsonArray("1.2.3", "1.2.4");

        foreach (JsonObject index in new[] { Index(missing), Index(collision), Index(Project(id: "demo", name: "Demo", first), competing), Index(development) })
            await Assert.That(() => DefinitionStoreIndexParser.ParseIndex(Encoding.UTF8.GetBytes(index.ToJsonString())))
                .Throws<DefinitionStoreException>();
    }

    [Test]
    public async Task OnlyTheCatalogueAdapterCarriesPublicSnapshots()
    {
        await Assert.That(typeof(IDefinitionStoreProvider).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("Configurator.Store.", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(typeof(EmbeddedDefinitionStoreProvider).Assembly.GetName().Name).IsEqualTo("Configurator.Catalog.Embedded");
    }

    [Test]
    public async Task DisposingDuringDiscoveryDrainsAdmittedReadersAndRejectsNewOnes()
    {
        var index = Index(Project(id: "demo", name: "Demo", Definition()));
        using var stream = new HeldIndex(Encoding.UTF8.GetBytes(index.ToJsonString()));
        using var provider = new EmbeddedDefinitionStoreProvider(_ => stream);
        TimeSpan deadline = TimeSpan.FromSeconds(10);
        var first = provider.LoadAsync();
        await stream.Entered.Task.WaitAsync(deadline).ConfigureAwait(continueOnCapturedContext: true);
        using var cancellation = new CancellationTokenSource();
        var cancelled = provider.LoadAsync(cancellation.Token);
        var second = provider.LoadAsync();
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(async () => await cancelled.WaitAsync(deadline).ConfigureAwait(continueOnCapturedContext: true))
            .Throws<OperationCanceledException>();
        provider.Dispose();
        stream.Resume.SetResult();
        var projects = await first.WaitAsync(deadline).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(projects.Single().ProjectId).IsEqualTo("demo");
        await Assert.That(await second.WaitAsync(deadline).ConfigureAwait(continueOnCapturedContext: true)).IsSameReferenceAs(projects);
        await Assert.That(async () => await provider.LoadAsync().ConfigureAwait(continueOnCapturedContext: true)).Throws<ObjectDisposedException>();
        await Assert.That(async () => await provider.OpenAsync("demo", 1).ConfigureAwait(continueOnCapturedContext: true)).Throws<ObjectDisposedException>();
    }

    private sealed class HeldIndex(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await Resume.Task.WaitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            return await base.ReadAsync(buffer, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
    }

    [Test]
    public async Task EmbeddedCatalogMatchesAllCheckedInSourcesAndConformanceClaims()
    {
        using var provider = new EmbeddedDefinitionStoreProvider();
        IReadOnlyList<DefinitionStoreProject> projects = await provider.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(projects.Select(project => project.ProjectId)).IsEquivalentTo(["grafana-oss", "islamu-event", "minimal-self-hosted"]);
        var fixtures = typeof(EmbeddedDefinitionStoreProviderTests).Assembly;
        var snapshots = new List<string> { "Configurator.Store.index.json" };
        var sources = fixtures.GetManifestResourceNames().Where(name => name.StartsWith("Sources.", StringComparison.Ordinal)).ToArray();
        await Assert.That(projects.Sum(project => project.Revisions.Count)).IsEqualTo(sources.Length);
        foreach (string source in sources)
        {
            using Stream stream = fixtures.GetManifestResourceStream(source)!;
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes).ConfigureAwait(continueOnCapturedContext: true);
            Definition expected = source.EndsWith(".json", StringComparison.Ordinal)
                ? DefinitionSourceCodec.ParseJson(bytes.ToArray()) : DefinitionSourceCodec.ParseYaml(bytes.ToArray());
            DefinitionStoreProject project = projects.Single(item => item.FamilyId == expected.FamilyId);
            string path = $"definitions/{project.ProjectId}/{Path.GetFileNameWithoutExtension(source["Sources.".Length..])}.json";
            snapshots.Add("Configurator.Store." + path);
            DefinitionStoreRevision revision = project.Revisions.Single(item => item.Revision == expected.Revision);
            await Assert.That(revision.SnapshotPath).IsEqualTo(path);
            await Assert.That(revision.Digest).IsEqualTo(expected.Digest.Value);
            DefinitionStoreResult opened = await provider.OpenAsync(project.ProjectId, expected.Revision).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(opened).IsTypeOf<DefinitionStoreSuccess>();
            await Assert.That(((DefinitionStoreSuccess)opened).Definition.Digest).IsEqualTo(expected.Digest);
            using Stream? curation = fixtures.GetManifestResourceStream("Curation." + project.ProjectId);
            JsonNode? record = curation is null ? null :
                (await JsonNode.ParseAsync(curation).ConfigureAwait(continueOnCapturedContext: true))?["conformance"];
            await Assert.That(project.Conformance).IsEqualTo(record?.Deserialize<DefinitionStoreConformance>(JsonSerializerOptions.Web));
        }
        await Assert.That(typeof(EmbeddedDefinitionStoreProvider).Assembly.GetManifestResourceNames()).IsEquivalentTo(snapshots);
    }

    [Test]
    public async Task ResourcesAreOrderedCachedAndOpenedWithoutFileOrNetworkInput()
    {
        Definition first = Definition();
        Definition second = Revision(first, 2, "2.0.0");
        JsonObject demo = Project(id: "demo", name: "Zulu", first, second);
        JsonObject other = Project(id: "other", name: "Alpha", first);
        var resources = Resources(Index(demo, other), (first, "demo"), (second, "demo"), (first, "other"));
        using var provider = new EmbeddedDefinitionStoreProvider(resources.Open);

        IReadOnlyList<DefinitionStoreProject>[] loads = await Task.WhenAll(
            Enumerable.Range(start: 0, count: 16).Select(_ => provider.LoadAsync())).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(loads.All(projects => ReferenceEquals(objA: projects, objB: loads[0]))).IsTrue();
        await Assert.That(string.Join(',', loads[0].Select(project => project.Name))).IsEqualTo("Alpha,Zulu");
        await Assert.That(string.Join(',', loads[0][1].Revisions.Select(revision => revision.Revision))).IsEqualTo("2,1");
        await Assert.That(resources.Names.Count(name => name == "Configurator.Store.index.json")).IsEqualTo(1);
        DefinitionStoreResult opened = await provider.OpenAsync("demo", 1).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(opened).IsTypeOf<DefinitionStoreSuccess>();
        var success = (DefinitionStoreSuccess)opened;
        await Assert.That(success.Definition.Digest).IsEqualTo(first.Digest);
        await Assert.That(resources.Names.All(name => name.StartsWith("Configurator.Store.", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task MissingProjectsAndRevisionsHaveDistinctTypedResults()
    {
        Definition definition = Definition();
        var resources = Resources(Index(Project(id: "demo", name: "Demo", definition)), (definition, "demo"));
        using var provider = new EmbeddedDefinitionStoreProvider(resources.Open);
        await provider.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(await provider.OpenAsync("missing", 1).ConfigureAwait(continueOnCapturedContext: true)).IsTypeOf<DefinitionStoreProjectNotFound>();
        await Assert.That(await provider.OpenAsync("demo", 2).ConfigureAwait(continueOnCapturedContext: true)).IsTypeOf<DefinitionStoreRevisionNotFound>();
    }

    [Test]
    public async Task EverySnapshotSelectorMustMatchBeforeSuccess()
    {
        string[] members = ["digest", "publisher", "title", "applicationVersions", "entryPoints", "locales", "outputNames", "applicationId", "familyId", "revision"];
        foreach (string member in members)
        {
            Definition definition = Definition();
            JsonObject project = Project(id: "demo", name: "Demo", definition);
            JsonObject revision = project["revisions"]![0]!.AsObject();
            if (member == "familyId") project[member] = "71cdd5fa-4adc-49fb-9f6a-349807670c31";
            else if (member == "applicationId") project[member] = "other.application";
            else if (member == "digest") revision[member] = new string('f', 64);
            else if (member == "revision") revision[member] = definition.Revision + 1;
            else if (member == "applicationVersions")
            {
                revision[member] = new JsonArray("2.0.0");
                revision["compatibleVersions"] = new JsonArray("2.0.0");
                revision["softwareVersion"] = "2.0.0";
                revision["snapshotPath"] = "definitions/demo/demo-2.0.0.json";
            }
            else if (revision[member] is JsonArray array) array[0] = "different";
            else revision[member] = "Different metadata";
            long selectedRevision = member == "revision" ? definition.Revision + 1 : definition.Revision;
            var resources = Resources(Index(project));
            resources.Add($"Configurator.Store.{revision["snapshotPath"]!.GetValue<string>()}", definition.CanonicalBytes.ToArray());
            using var provider = new EmbeddedDefinitionStoreProvider(resources.Open);
            await provider.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);

            DefinitionStoreResult result = await provider.OpenAsync("demo", selectedRevision).ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(result).IsTypeOf<DefinitionStoreSnapshotMismatch>();
        }
    }

    [Test]
    public async Task MissingMalformedAndOversizedSnapshotsFailClosed()
    {
        Definition definition = Definition();
        byte[] index = Encoding.UTF8.GetBytes(Index(Project(id: "demo", name: "Demo", definition)).ToJsonString());
        foreach (byte[]? snapshot in new byte[]?[] { null, [], "private-canary"u8.ToArray(), new byte[4 * 1024 * 1024 + 1] })
        {
            using var provider = new EmbeddedDefinitionStoreProvider(name => name == "Configurator.Store.index.json"
                ? new MemoryStream(index, writable: false)
                : snapshot is null ? null : new MemoryStream(snapshot, writable: false));
            await provider.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);

            DefinitionStoreResult result = await provider.OpenAsync("demo", 1).ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(result).IsTypeOf<DefinitionStoreCorruptAsset>();
            await Assert.That(result.ToString()).DoesNotContain("private-canary");
        }
    }

    [Test]
    public async Task InjectedPathsUnknownMembersAndUnsafeRepositoriesRejectWithoutEcho()
    {
        foreach (string path in new[] { "../private-canary.json", "https://private-canary.example/a.json", "definitions/demo/%2e%2e/a.json", "definitions/other/1.json" })
        {
            JsonNode index = Index(Project(id: "demo", name: "Demo", Definition()));
            index["projects"]![0]!["revisions"]![0]!["snapshotPath"] = path;
            await Assert.That(() => DefinitionStoreIndexParser.ParseIndex(Encoding.UTF8.GetBytes(index.ToJsonString())))
                .Throws<DefinitionStoreException>();
        }
        JsonNode unknown = Index(Project(id: "demo", name: "Demo", Definition()));
        unknown["projects"]![0]!["answer"] = "private-canary";
        await Assert.That(() => DefinitionStoreIndexParser.ParseIndex(Encoding.UTF8.GetBytes(unknown.ToJsonString())))
            .Throws<DefinitionStoreException>();
        try { _ = DefinitionStoreIndexParser.ParseIndex(Encoding.UTF8.GetBytes(unknown.ToJsonString())); }
        catch (DefinitionStoreException failure)
        {
            await Assert.That(failure.Code).IsEqualTo("store-index-invalid");
            await Assert.That(failure.Message).DoesNotContain("private-canary");
        }
        foreach (string repository in new[] { "javascript:private-canary", "http://publisher.example/demo", "https://private-canary@publisher.example/demo", "https://publisher.example/demo?answer=private-canary", "https://publisher.example/%2e%2e/demo" })
        {
            JsonNode index = Index(Project(id: "demo", name: "Demo", Definition()));
            index["projects"]![0]!["sourceRepository"] = repository;
            await Assert.That(() => DefinitionStoreIndexParser.ParseIndex(Encoding.UTF8.GetBytes(index.ToJsonString())))
                .Throws<DefinitionStoreException>();
        }
    }

    [Test]
    public async Task MalformedDuplicateAndOversizedIndexesHaveOnlyValueSafeFailures()
    {
        string[] documents =
        [
            "private-canary", "{\"schemaVersion\":\"0.0.1\",\"schemaVersion\":\"0.0.1\",\"projects\":[]}",
            "{\"schemaVersion\":\"0.0.1\",\"projects\":null}", "{\"schemaVersion\":\"unsupported\",\"projects\":[]}",
            "{\"schemaVersion\":1,\"projects\":[]}"
        ];
        foreach (string document in documents)
        {
            await Assert.That(() => DefinitionStoreIndexParser.ParseIndex(Encoding.UTF8.GetBytes(document)))
                .Throws<DefinitionStoreException>();
            try { _ = DefinitionStoreIndexParser.ParseIndex(Encoding.UTF8.GetBytes(document)); }
            catch (DefinitionStoreException failure)
            {
                await Assert.That(failure.Code).IsEqualTo("store-index-invalid");
                await Assert.That(failure.Message).DoesNotContain("private-canary");
            }
        }
        await Assert.That(() => DefinitionStoreIndexParser.ParseIndex(new byte[DefinitionStoreIndexParser.MaximumIndexBytes + 1]))
            .Throws<DefinitionStoreException>();
    }

    internal static Definition Definition()
    {
        using Stream stream = typeof(EmbeddedDefinitionStoreProviderTests).Assembly.GetManifestResourceStream("Conformance.RootMap")!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return DefinitionSourceCodec.ParseJson(bytes.ToArray());
    }

    internal static Definition Revision(Definition definition, long revision, string? softwareVersion = null)
    {
        JsonNode node = JsonNode.Parse(definition.CanonicalBytes.Span)!;
        node["revision"] = revision;
        if (softwareVersion is not null)
            node["applicationVersions"] = new JsonArray(softwareVersion);
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(node.ToJsonString()));
    }

    internal static JsonObject Index(params JsonObject[] projects) => new()
    {
        ["schemaVersion"] = ConfiguratorVersion.Current,
        ["projects"] = new JsonArray(projects.Select(project => (JsonNode?)project).ToArray())
    };

    internal static JsonObject Project(string id, string name, params Definition[] definitions)
    {
        Definition first = definitions[0];
        return new JsonObject
        {
            ["projectId"] = id,
            ["name"] = name,
            ["description"] = "Public configuration",
            ["sourceRepository"] = "https://publisher.example/demo",
            ["license"] = "MIT",
            ["tags"] = new JsonArray("self-hosted"),
            ["applicationId"] = first.ApplicationId,
            ["familyId"] = first.FamilyId.ToString("D"),
            ["revisions"] = new JsonArray(definitions.Select(definition => (JsonNode?)RevisionMetadata(id, definition)).ToArray())
        };
    }

    private static JsonObject RevisionMetadata(string id, Definition definition) => new()
    {
        ["revision"] = definition.Revision,
        ["digest"] = definition.Digest.Value,
        ["publisher"] = definition.Publisher,
        ["title"] = definition.Title,
        ["applicationVersions"] = Strings(definition.ApplicationVersions),
        ["softwareVersion"] = definition.ApplicationVersions[0],
        ["development"] = false,
        ["compatibleVersions"] = Strings(definition.ApplicationVersions),
        ["entryPoints"] = Strings(definition.EntryPoints),
        ["locales"] = Strings(definition.Preparation.Locales),
        ["outputNames"] = Strings(definition.Preparation.Artifacts.Select(artifact => artifact.FileName)),
        ["snapshotPath"] = $"definitions/{id}/{id}-{definition.ApplicationVersions[0]}.json"
    };

    private static JsonArray Strings(IEnumerable<string> values) =>
        new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());

    private static StoreResources Resources(JsonNode index, params (Definition Definition, string ProjectId)[] snapshots)
    {
        var resources = new StoreResources();
        resources.Add("Configurator.Store.index.json", Encoding.UTF8.GetBytes(index.ToJsonString()));
        foreach ((Definition definition, string projectId) in snapshots)
            resources.Add($"Configurator.Store.definitions/{projectId}/{projectId}-{definition.ApplicationVersions[0]}.json", definition.CanonicalBytes.ToArray());
        return resources;
    }

    private sealed class StoreResources
    {
        private readonly Dictionary<string, byte[]> _resources = new(StringComparer.Ordinal);
        internal List<string> Names { get; } = [];
        internal void Add(string name, byte[] bytes) => _resources.Add(name, bytes);
        internal MemoryStream? Open(string name)
        {
            lock (Names) Names.Add(name);
            return _resources.TryGetValue(name, out byte[]? bytes) ? new MemoryStream(bytes, writable: false) : null;
        }
    }
}
