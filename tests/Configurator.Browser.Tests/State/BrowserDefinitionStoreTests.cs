namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Catalog.Embedded;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Presentation.Store;
using Microsoft.Extensions.DependencyInjection;

internal sealed partial class BrowserDefinitionStoreTests
{
    [Test]
    public async Task IndexParserFailuresMapToValueSafeLaunchExceptionsWithoutEcho()
    {
        using var context = new BunitContext();
        var registry = new BrowserDefinitionRegistry([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);

        string[] invalidIndexes =
        [
            "private-canary",
            "{\"schemaVersion\":\"0.0.1\",\"projects\":null}",
            "{\"schemaVersion\":\"unsupported\",\"projects\":[]}"
        ];
        foreach (string document in invalidIndexes)
        {
            var provider = new TestDefinitionStoreProvider(
                _ => Task.FromResult(DefinitionStoreIndexParser.ParseIndex(Encoding.UTF8.GetBytes(document))));
            var catalog = new DefinitionStoreCatalog(provider, registry, policy);
            await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

            BrowserLaunchException? failure = null;
            try { _ = await catalog.LoadAsync().ConfigureAwait(continueOnCapturedContext: true); }
            catch (BrowserLaunchException caught) { failure = caught; }

            await Assert.That(failure).IsNotNull();
            await Assert.That(failure!.Code).IsEqualTo("store-index-invalid");
            await Assert.That(failure.Message).IsEqualTo("store-index-invalid");
            await Assert.That(failure.Message).DoesNotContain("private-canary");
        }
    }

    [Test]
    public async Task SnapshotMismatchCannotPublishIntoRegistry()
    {
        using var context = new BunitContext();
        Definition definition = WithTitle(BrowserFixture.Definition, "Updated public title");
        DefinitionStoreProject project = CreateProject(projectId: "demo", name: "Demo", BrowserFixture.Definition);
        var provider = TestDefinitionStoreProvider.FromIndex([project], ("demo", BrowserFixture.Definition.Revision, definition));
        var registry = new BrowserDefinitionRegistry([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var catalog = new DefinitionStoreCatalog(provider, registry, policy);
        await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

        BrowserLaunchException? failure = null;
        try { _ = await catalog.OpenAsync("demo", BrowserFixture.Definition.Revision).ConfigureAwait(continueOnCapturedContext: true); }
        catch (BrowserLaunchException caught) { failure = caught; }

        await Assert.That(failure).IsNotNull();
        await Assert.That(failure!.Code).IsEqualTo("store-snapshot-mismatch");
        await Assert.That(registry.Current.Definitions).IsEmpty();
    }

    [Test]
    public async Task ProviderFailuresMapToValueSafeBrowserLaunchCodesWithoutRegistryAdmission()
    {
        using var context = new BunitContext();
        var registry = new BrowserDefinitionRegistry([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);

        (DefinitionStoreResult Result, string ExpectedCode)[] cases =
        [
            (new DefinitionStoreProjectNotFound(), "store-revision-unavailable"),
            (new DefinitionStoreRevisionNotFound(), "store-revision-unavailable"),
            (new DefinitionStoreSnapshotMismatch(), "store-snapshot-mismatch"),
            (new DefinitionStoreCorruptAsset(), "store-unavailable")
        ];

        foreach ((DefinitionStoreResult result, string expectedCode) in cases)
        {
            var provider = new TestDefinitionStoreProvider(open: (_, _, _) => Task.FromResult(result));
            var catalog = new DefinitionStoreCatalog(provider, registry, policy);
            await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

            BrowserLaunchException? failure = null;
            try { _ = await catalog.OpenAsync("demo", 1).ConfigureAwait(continueOnCapturedContext: true); }
            catch (BrowserLaunchException caught) { failure = caught; }

            await Assert.That(failure).IsNotNull();
            await Assert.That(failure!.Code).IsEqualTo(expectedCode);
            await Assert.That(registry.Current.Definitions).IsEmpty();
        }
    }

    [Test]
    public async Task ConflictingPreviouslyAdmittedRevisionRejectsAfterRegistryRemoval()
    {
        using var context = new BunitContext();
        var registry = new BrowserDefinitionRegistry([BrowserFixture.Definition]);
        registry.Replace([]);
        Definition conflicting = WithTitle(BrowserFixture.Definition, "Conflicting snapshot");
        DefinitionStoreProject project = CreateProject(projectId: "demo", name: "Demo", conflicting);
        var provider = TestDefinitionStoreProvider.FromIndex([project], ("demo", conflicting.Revision, conflicting));
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var catalog = new DefinitionStoreCatalog(provider, registry, policy);
        await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

        BrowserLaunchException? failure = null;
        try { _ = await catalog.OpenAsync("demo", conflicting.Revision).ConfigureAwait(continueOnCapturedContext: true); }
        catch (BrowserLaunchException caught) { failure = caught; }

        await Assert.That(failure?.Code).IsEqualTo("revision-conflict");
        await Assert.That(registry.Current.Definitions).IsEmpty();
    }

    [Test]
    public async Task EmbeddedStoreRemainsReadableOfflineButBlockedDuringAnswerCustody()
    {
        using var context = new BunitContext();
        var pwa = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        pwa.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = false });
        pwa.Setup<long>("subscribeConnectivity", _ => true).SetResult(1L);
        pwa.SetupVoid("unsubscribeConnectivity", 1L).SetVoidResult();
        pwa.Setup<bool>("canReadPublicAssets").SetResult(result: true);
        pwa.Setup<bool>("beginWorkspace", _ => true).SetResult(result: true);
        pwa.SetupVoid("endWorkspace", _ => true).SetVoidResult();

        using var provider = new EmbeddedDefinitionStoreProvider();
        var registry = new BrowserDefinitionRegistry([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        await policy.InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        policy.ConnectivityChanged(online: false);
        var catalog = new DefinitionStoreCatalog(provider, registry, policy);
        await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

        IReadOnlyList<DefinitionStoreProject> projects = await catalog.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);
        DefinitionStoreProject sample = projects.Single(item => item.ProjectId == "minimal-self-hosted");
        Definition opened = await catalog.OpenAsync(sample.ProjectId, sample.Revisions[0].Revision).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(policy.CanFetchDefinition).IsFalse();
        await Assert.That(opened.Digest.Value).IsEqualTo(sample.Revisions[0].Digest);

        await policy.BeginWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true);
        BrowserLaunchException? loadFailure = null;
        try { _ = await catalog.LoadAsync().ConfigureAwait(continueOnCapturedContext: true); }
        catch (BrowserLaunchException caught) { loadFailure = caught; }
        BrowserLaunchException? openFailure = null;
        try { _ = await catalog.OpenAsync(sample.ProjectId, sample.Revisions[0].Revision).ConfigureAwait(continueOnCapturedContext: true); }
        catch (BrowserLaunchException caught) { openFailure = caught; }

        await Assert.That(loadFailure?.Code).IsEqualTo("store-active");
        await Assert.That(openFailure?.Code).IsEqualTo("store-active");
        await policy.EndWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task LateSnapshotCannotAdmitAcrossAnAnswerWorkspaceGenerationOrSupersedingLoad()
    {
        using var context = new BunitContext();
        var pwa = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        pwa.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = false });
        pwa.Setup<long>("subscribeConnectivity", _ => true).SetResult(1L);
        pwa.SetupVoid("unsubscribeConnectivity", 1L).SetVoidResult();
        pwa.Setup<bool>("beginWorkspace", _ => true).SetResult(result: true);
        pwa.SetupVoid("endWorkspace", _ => true).SetVoidResult();

        var pendingOpen = new TaskCompletionSource<DefinitionStoreResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        DefinitionStoreProject project = CreateProject(projectId: "demo", name: "Demo", BrowserFixture.Definition);
        var provider = new TestDefinitionStoreProvider(
            _ => Task.FromResult<IReadOnlyList<DefinitionStoreProject>>([project]),
            (_, _, _) => pendingOpen.Task);
        var registry = new BrowserDefinitionRegistry([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        await policy.InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        var catalog = new DefinitionStoreCatalog(provider, registry, policy);
        await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

        Task<Definition> inflight = catalog.OpenAsync("demo", BrowserFixture.Definition.Revision);
        await policy.BeginWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true);
        await policy.EndWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true);
        pendingOpen.SetResult(new DefinitionStoreSuccess(BrowserFixture.Definition));

        BrowserLaunchException? failure = null;
        try { _ = await inflight.ConfigureAwait(continueOnCapturedContext: true); }
        catch (BrowserLaunchException caught) { failure = caught; }

        await Assert.That(failure?.Code).IsEqualTo("store-invalidated");
        await Assert.That(registry.Current.Definitions).IsEmpty();
    }

    [Test]
    public async Task StoreAdmissionPreservesCoreAuthoredWhitespaceInMetadata()
    {
        using var context = new BunitContext();
        Definition preserved = WithTitle(BrowserFixture.Definition, "  Preserved Title  ");
        DefinitionStoreProject project = CreateProject(projectId: "demo", name: "  Demo Project  ", preserved);
        var provider = TestDefinitionStoreProvider.FromIndex([project], ("demo", preserved.Revision, preserved));
        var registry = new BrowserDefinitionRegistry([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var catalog = new DefinitionStoreCatalog(provider, registry, policy);
        await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

        IReadOnlyList<DefinitionStoreProject> projects = await catalog.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);
        Definition opened = await catalog.OpenAsync("demo", preserved.Revision).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(projects[0].Name).IsEqualTo("  Demo Project  ");
        await Assert.That(opened.Title).IsEqualTo("  Preserved Title  ");
        await Assert.That(opened.Digest).IsEqualTo(preserved.Digest);
    }

    [Test]
    public async Task StoreAliasReusesOnlyTheIndexedDigestWhenNewerDefinitionIsAdmitted()
    {
        Definition origin = BrowserFixture.Definition;
        Definition newer = WithIdentity(origin, origin.FamilyId, origin.ApplicationId, origin.Revision + 1);
        DefinitionStoreProject project = CreateProject(projectId: "demo", name: "Demo", origin);
        project = project with { Revisions = [project.Revisions[0] with { CompatibleVersions = [.. origin.ApplicationVersions, "1.1"] }] };
        var provider = new TestDefinitionStoreProvider(
            _ => Task.FromResult<IReadOnlyList<DefinitionStoreProject>>([project]),
            (_, _, _) => Task.FromResult<DefinitionStoreResult>(new DefinitionStoreCorruptAsset()));
        using var context = new BunitContext();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var catalog = new DefinitionStoreCatalog(provider, new BrowserDefinitionRegistry([origin, newer]), policy);
        await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

        Definition opened = await catalog.OpenAsync(projectId: "demo", softwareVersion: "1.1").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(opened.Digest).IsEqualTo(origin.Digest);
        BrowserLaunchException? missing = null;
        try { _ = await catalog.OpenAsync(projectId: "demo", softwareVersion: "1.1.1").ConfigureAwait(continueOnCapturedContext: true); }
        catch (BrowserLaunchException exception) { missing = exception; }
        await Assert.That(missing?.Code).IsEqualTo("store-revision-unavailable");
    }

    [Test]
    public async Task EmbeddedStoreCatalogContainsPublishedProjectsAndOpensExactRevisions()
    {
        using var context = new BunitContext();
        using var provider = new EmbeddedDefinitionStoreProvider();
        var registry = new BrowserDefinitionRegistry([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var catalog = new DefinitionStoreCatalog(provider, registry, policy);
        await using var catalogLifetime = catalog.ConfigureAwait(continueOnCapturedContext: true);

        IReadOnlyList<DefinitionStoreProject> projects = await catalog.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(projects.Select(project => project.ProjectId).Order(StringComparer.Ordinal).ToArray())
            .IsEquivalentTo(["grafana-oss", "islamu-event", "minimal-self-hosted"]);
        DefinitionStoreProject grafana = projects.Single(project => project.ProjectId == "grafana-oss");
        await Assert.That(grafana.IconData).IsNull();
        await Assert.That(grafana.Conformance).IsNotNull();
        await Assert.That(grafana.Conformance!.EvidenceKind).IsEqualTo("target-runtime-verified");
        DefinitionStoreProject minimal = projects.Single(project => project.ProjectId == "minimal-self-hosted");
        Definition opened = await catalog.OpenAsync(minimal.ProjectId, minimal.Revisions[0].Revision).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(opened.FamilyId).IsEqualTo(minimal.FamilyId);
        await Assert.That(opened.Digest.Value).IsEqualTo(minimal.Revisions[0].Digest);
        await Assert.That(registry.Current.Definitions.Any(item => item.Digest == opened.Digest)).IsTrue();
    }

    [Test]
    public async Task ExploreRouteInspectsDefinitionReadOnlyWithoutAnswerCustodyOrArtifacts()
    {
        var emptyRegistry = new BrowserDefinitionRegistry([]);
        var context = BrowserFixture.Context(emptyRegistry);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        string family = "a2ef550d-e304-46c5-94e4-1705953f6b50";

        var component = context.Render<Pages.Explore>(parameters => parameters.Add(page => page.FamilyId, family));

        await Assert.That(component.FindAll("[data-explore-definition]").Count).IsEqualTo(1);
        await Assert.That(component.Find("[data-explore-definition]").TextContent).Contains("Minimal self-hosted service");
        await Assert.That(component.FindAll("[data-explore-section]").Count).IsGreaterThan(0);
        await Assert.That(component.FindAll("[data-explore-field]").Count).IsGreaterThan(0);
        await Assert.That(component.Find("a[href^='launch/']").GetAttribute("href")).Contains(family);
        await Assert.That(component.FindAll("#secret-consent")).IsEmpty();
        await Assert.That(component.FindComponents<ConfigurationEditor>()).IsEmpty();
        await Assert.That(emptyRegistry.Current.Definitions).IsEmpty();
    }

    [Test]
    public async Task ExploreGroupsNestedAndEscapedPointersByTheirDistinctRootFields()
    {
        Definition definition = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"814b5da0-79a1-4d41-a972-3714608fa7a1","revision":1},
             "project":{"id":"browser.sections","name":"Section ownership"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "a":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                 "b":{"type":"string","x-configurator":{"sensitivity":"public"}},
                 "c":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
               "a/b":{"type":"string","x-configurator":{"sensitivity":"public"}},
               "notes":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
             "presentation":{"defaultJourney":"setup",
               "sections":[{"id":"nested","title":"Nested","pointers":["/a/b","/a/c"]},
                           {"id":"literal","title":"Literal","pointers":["/a~1b"]}],
               "journeys":[{"id":"setup","title":"Setup","sections":["nested","literal"]}]},
             "outputs":{"settings.json":{"format":"json"}}}
            """u8.ToArray());
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([definition]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<Pages.Explore>(parameters =>
            parameters.Add(page => page.FamilyId, definition.FamilyId.ToString("D")));

        await Assert.That(component.FindAll("[data-explore-field]").Count).IsEqualTo(3);
        await Assert.That(component.Find("[data-explore-section='nested'] [data-explore-field]").GetAttribute("data-explore-field")).IsEqualTo("a");
        await Assert.That(component.Find("[data-explore-section='literal'] [data-explore-field]").GetAttribute("data-explore-field")).IsEqualTo("a/b");
        await Assert.That(component.Find("[data-explore-section='other'] [data-explore-field]").GetAttribute("data-explore-field")).IsEqualTo("notes");
    }

    [Test]
    public async Task ExploreRendersArabicReachAsTextBesideTheLiteralWireKey()
    {
        Definition definition = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"5c11a8f3-8d95-4b23-b1dc-8e2f6308339d","revision":1},
             "project":{"id":"browser.reach","name":"Browser reach"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "enabled":{"type":"boolean","x-configurator":{"sensitivity":"public"}},
               "service.name":{"type":"string","x-configurator":{"sensitivity":"public"}},
               "notes":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
             "outputs":{"config.json":{"id":"config","format":"json","projection":{"op":"object","members":{
               "enabled":{"op":"copy","reference":{"scope":"root","path":"/enabled"}},
               "name":{"op":"copy","reference":{"scope":"root","path":"/service.name"},
                 "when":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}}}}}}
            """u8.ToArray());
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([definition]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<Pages.Explore>(parameters => parameters
            .Add(page => page.FamilyId, definition.FamilyId.ToString("D"))
            .AddCascadingValue(("ar", "rtl")));

        await Assert.That(component.Find("[data-explore-field='enabled']").TextContent).Contains("يصل إلى المخرجات دائمًا");
        await Assert.That(component.Find("[data-explore-field='service.name']").TextContent).Contains("يصل إلى المخرجات بشروط");
        await Assert.That(component.Find("[data-explore-field='notes']").TextContent).Contains("لا يصل إلى المخرجات");
        await Assert.That(component.Find(".explore-page").GetAttribute("dir")).IsEqualTo("rtl");
        await Assert.That(component.Find("[data-explore-field='service.name'] bdi[dir=ltr] code").TextContent).IsEqualTo("service.name");
        await Assert.That(component.FindAll("[data-explore-field] [tabindex]")).IsEmpty();
    }

    [Test]
    public async Task ExploreSupportsLiveFilterRequirementFilterSectionOutlineAndReset()
    {
        var registry = BrowserDefinitionRegistry.LoadBundled();
        Definition neutral = registry.Current.Resolve(Guid.Parse("4d8950ad-972c-4357-8605-7a7c89c05a17"));
        var context = BrowserFixture.Context(registry);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);

        var component = context.Render<Pages.Explore>(parameters => parameters.Add(page => page.FamilyId, neutral.FamilyId.ToString("D")));

        int initialFields = component.FindAll("[data-explore-field]").Count;
        await Assert.That(initialFields).IsGreaterThan(1);
        await Assert.That(component.FindAll("[data-explore-outline] [data-explore-jump]").Count).IsEqualTo(component.FindAll("[data-explore-section]").Count);
        await Assert.That(component.FindAll("[data-explore-field] .explore-page__badge").All(badge => !string.Equals(a: badge.TextContent, b: "Optional", StringComparison.Ordinal))).IsTrue();

        await component.Find("[data-explore-requirement='required']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        int requiredFields = component.FindAll("[data-explore-field]").Count;
        await Assert.That(requiredFields).IsGreaterThan(0);
        await Assert.That(requiredFields).IsLessThan(initialFields);

        await component.Find("[data-explore-requirement='all']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#explore-filter").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "metrics" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-explore-field]").Count).IsLessThan(initialFields);
        await Assert.That(component.FindAll("[data-explore-field]").All(row => row.TextContent.Contains("metrics", StringComparison.OrdinalIgnoreCase))).IsTrue();

        await component.Find("#explore-filter").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "zz-nonexistent-setting" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-explore-field]")).IsEmpty();
        await Assert.That(component.FindAll("[data-explore-empty]").Count).IsEqualTo(1);

        await component.Find("[data-action='clear-explore-filter']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-explore-field]").Count).IsEqualTo(initialFields);
    }

    internal static Definition WithIdentity(Definition source, Guid familyId, string applicationId, long revision)
    {
        JsonNode node = JsonNode.Parse(source.CanonicalBytes.Span)!;
        node["familyId"] = familyId.ToString("D");
        node["project"]!["id"] = applicationId;
        node["revision"] = revision;
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(node.ToJsonString()));
    }
}
