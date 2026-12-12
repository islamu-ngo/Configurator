namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Services;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Presentation.Store;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

internal sealed class BrowserStoreIndependenceTests
{
    [Test]
    public async Task MissingMalformedAndEmptyStoreLeaveLocalAdmissionUsable()
    {
        Func<CancellationToken, Task<IReadOnlyList<DefinitionStoreProject>>>[] failures =
        [
            _ => Task.FromException<IReadOnlyList<DefinitionStoreProject>>(new DefinitionStoreException("store-unavailable")),
            _ => Task.FromResult(DefinitionStoreIndexParser.ParseIndex("private-canary"u8.ToArray())),
            _ => Task.FromResult<IReadOnlyList<DefinitionStoreProject>>([])
        ];

        foreach (Func<CancellationToken, Task<IReadOnlyList<DefinitionStoreProject>>> load in failures)
        {
            var context = BrowserFixture.Context();
            await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
            context.Services.AddSingleton<IDefinitionStoreProvider>(new TestDefinitionStoreProvider(load));

            var component = context.Render<Pages.Catalogue>();
            await Assert.That(component.FindAll("article")).Count().IsEqualTo(1);
            await Assert.That(component.Find("a[href^='launch/']").GetAttribute("href"))
                .IsEqualTo($"launch/{BrowserFixture.Family}?digest={BrowserFixture.Definition.Digest.Value}");
        }
    }

    [Test]
    public async Task CanonicalMatchesMergeSourcesAndSearchNamesAndTagsWithoutRenderingMetadata()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        DefinitionStoreProject demo = BrowserDefinitionStoreTests.CreateProject(projectId: "demo", name: "Demo Portal", BrowserFixture.Definition) with
        {
            Description = "<script>alert(1)</script>Public metadata",
            Tags = ["identity", "directory"]
        };
        Definition extra1 = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition, Guid.Parse("11111111-1111-4111-8111-222222222201"), "publisher.example.alpha", 1);
        Definition extra2 = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition, Guid.Parse("11111111-1111-4111-8111-222222222202"), "publisher.example.beta", 1);
        Definition extra3 = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition, Guid.Parse("11111111-1111-4111-8111-222222222203"), "publisher.example.gamma", 1);
        context.Services.AddSingleton<IDefinitionStoreProvider>(
            TestDefinitionStoreProvider.FromIndex(
                [
                    demo,
                    BrowserDefinitionStoreTests.CreateProject(projectId: "alpha", name: "Alpha Service", extra1),
                    BrowserDefinitionStoreTests.CreateProject(projectId: "beta", name: "Beta Service", extra2),
                    BrowserDefinitionStoreTests.CreateProject(projectId: "gamma", name: "Gamma Service", extra3)
                ],
                ("demo", BrowserFixture.Definition.Revision, BrowserFixture.Definition),
                ("alpha", 1, extra1),
                ("beta", 1, extra2),
                ("gamma", 1, extra3)));

        var component = context.Render<Pages.Catalogue>();
        await Assert.That(component.FindAll("article")).Count().IsEqualTo(4);
        await Assert.That(component.FindAll("article").Count(card => card.TextContent.Contains("Demo Portal", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(component.FindAll("script")).IsEmpty();

        await component.Find("#catalogue-search").InputAsync(new ChangeEventArgs { Value = "Demo Portal" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("article")).Count().IsEqualTo(1);
        await component.Find("#catalogue-search").InputAsync(new ChangeEventArgs { Value = "identity" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("article")).Count().IsEqualTo(1);
        await component.Find("#catalogue-search").InputAsync(new ChangeEventArgs { Value = "<script>alert(1)</script>" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("article")).Count().IsEqualTo(1);
        await component.Find("#catalogue-search").InputAsync(new ChangeEventArgs { Value = "nomatch" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("article")).IsEmpty();
        await component.Find("#catalogue-search").InputAsync(new ChangeEventArgs { Value = "" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("article")).Count().IsEqualTo(4);
    }

    [Test]
    public async Task ConfigureAdmitsExactRevisionAndOpensWithOneAction()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        Definition other = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition,
            Guid.Parse("8e4db644-29d7-4f88-90b5-a8b8aa4f8d22"),
            "publisher.example.store",
            1);
        DefinitionStoreProject project = BrowserDefinitionStoreTests.CreateProject(projectId: "demo", name: "Demo Store", other);
        context.Services.AddSingleton<IDefinitionStoreProvider>(
            TestDefinitionStoreProvider.FromIndex([project], ("demo", other.Revision, other)));
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("store/demo");

        var component = context.Render<Pages.StoreProject>(parameters => parameters.Add(page => page.ProjectId, "demo"));
        await Assert.That(component.FindAll("button")).IsEmpty();
        await component.Find("#store-revision").ChangeAsync(new ChangeEventArgs { Value = other.ApplicationVersions[0] }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(navigation.Uri).EndsWith($"launch/{other.FamilyId:D}?digest={other.Digest.Value}");
        await Assert.That(context.Services.GetRequiredService<BrowserDefinitionRegistry>().Current.Definitions
            .Any(item => item.Digest == other.Digest)).IsTrue();
    }

    [Test]
    public async Task ApplicationGroupingRetainsDifferentFamiliesAndDoesNotGroupByTitle()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        Definition differentFamily = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition,
            Guid.Parse("d5c6dd9c-df05-40a2-b680-3265d4ea715d"),
            BrowserFixture.Definition.ApplicationId,
            1);
        Definition sameTitleDifferentApp = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition,
            Guid.Parse("ec8dc8d0-0ea5-4a48-90d8-cf40275e9a3d"),
            "other.application",
            1);
        DefinitionStoreProject sameApp = BrowserDefinitionStoreTests.CreateProject(projectId: "demo", name: BrowserFixture.Definition.Title, differentFamily);
        DefinitionStoreProject otherApp = BrowserDefinitionStoreTests.CreateProject(projectId: "other", name: BrowserFixture.Definition.Title, sameTitleDifferentApp);
        context.Services.AddSingleton<IDefinitionStoreProvider>(
            TestDefinitionStoreProvider.FromIndex(
                [sameApp, otherApp],
                ("demo", differentFamily.Revision, differentFamily),
                ("other", sameTitleDifferentApp.Revision, sameTitleDifferentApp)));

        IRenderedComponent<MudBlazor.MudDialogProvider> dialog = BrowserFixture.DialogSurface(context);
        var component = context.Render<Pages.Catalogue>();
        await Assert.That(component.FindAll("article")).Count().IsEqualTo(2);
        await Assert.That(component.FindAll("article a[href^='launch/']")).Count().IsEqualTo(1);
        await component.Find("article [data-action='open-project-details']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dialog.FindAll($"a[href='store/demo?appVersion={differentFamily.ApplicationVersions[0]}']")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments("en", "Requested software version")]
    [Arguments("ar", "إصدار البرنامج المطلوب")]
    public async Task StoreAliasReportsRequestedVersionAndLaunchesCanonicalDigest(string locale, string requestedLabel)
    {
        Definition definition = BrowserFixture.Definition;
        DefinitionStoreProject project = BrowserDefinitionStoreTests.CreateProject(projectId: "demo", name: "Demo", definition);
        project = project with
        {
            Revisions = [project.Revisions[0] with
            {
                CompatibleVersions = [.. definition.ApplicationVersions, "1.0-preview"]
            }]
        };
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IDefinitionStoreProvider>(
            TestDefinitionStoreProvider.FromIndex([project], ("demo", definition.Revision, definition)));
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("store/demo?appVersion=1.0-preview");

        var page = context.Render<Pages.StoreProject>(parameters => parameters
            .Add(item => item.ProjectId, "demo")
            .AddCascadingValue((locale, locale == "ar" ? "rtl" : "ltr")));
        await Assert.That(page.Find("#store-revision").GetAttribute("value")).IsEqualTo(definition.ApplicationVersions[0]);
        await Assert.That(page.FindAll("dt").Any(item => item.TextContent == requestedLabel)).IsTrue();
        await Assert.That(page.FindAll("dd").Any(item => item.TextContent.Contains("1.0-preview", StringComparison.Ordinal))).IsTrue();
        await page.Find("button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(navigation.Uri).EndsWith($"launch/{definition.FamilyId:D}?digest={definition.Digest.Value}");
    }

    [Test]
    public async Task InvalidRequestedVersionNeverFallsBackToAnotherCandidate()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        Definition second = Revision(BrowserFixture.Definition, 2);
        DefinitionStoreProject demo = BrowserDefinitionStoreTests.CreateProject(projectId: "demo", name: "Demo", BrowserFixture.Definition, second);
        context.Services.AddSingleton<IDefinitionStoreProvider>(
            TestDefinitionStoreProvider.FromIndex(
                [demo],
                ("demo", BrowserFixture.Definition.Revision, BrowserFixture.Definition),
                ("demo", second.Revision, second)));
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("store/demo?appVersion=99");

        var component = context.Render<Pages.StoreProject>(parameters => parameters.Add(page => page.ProjectId, "demo"));
        await Assert.That(component.FindAll("[data-code='store-revision-unavailable']")).Count().IsEqualTo(1);
        await Assert.That(component.Find("#store-revision").GetAttribute("value")).IsEmpty();
        await Assert.That(component.FindAll("button")).IsEmpty();
    }

    [Test]
    public async Task ClaimedDigestCannotHideConflictingDirectoryMetadataBehindLocalSource()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        Definition modified = BrowserDefinitionStoreTests.WithTitle(BrowserFixture.Definition, "Different title");
        DefinitionStoreProject demo = BrowserDefinitionStoreTests.CreateProject(projectId: "demo", name: "Demo", modified);
        demo = demo with { Revisions = [demo.Revisions[0] with { Digest = BrowserFixture.Definition.Digest.Value }] };
        context.Services.AddSingleton<IDefinitionStoreProvider>(
            TestDefinitionStoreProvider.FromIndex([demo], ("demo", modified.Revision, modified)));

        var navigation = context.Services.GetRequiredService<NavigationManager>();
        IRenderedComponent<MudBlazor.MudDialogProvider> dialog = BrowserFixture.DialogSurface(context);
        var component = context.Render<Pages.Catalogue>();
        await Assert.That(component.FindAll("article")).Count().IsEqualTo(1);
        await component.Find("article [data-action='open-project-details']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dialog.FindAll("[data-details-revision]")).Count().IsEqualTo(2);
        await Assert.That(dialog.FindAll($"a[href='store/demo?appVersion={modified.ApplicationVersions[0]}']")).Count().IsEqualTo(1);

        navigation.NavigateTo($"store/demo?appVersion={modified.ApplicationVersions[0]}");
        var projectPage = context.Render<Pages.StoreProject>(parameters => parameters.Add(page => page.ProjectId, "demo"));
        await projectPage.Find("button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(projectPage.FindAll("[data-code='store-snapshot-mismatch']")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ConflictingDirectoryClaimsRemainSeparateSelectableCandidates()
    {
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        Definition first = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition,
            Guid.Parse("2357b45a-43e1-49d0-94bd-fd41a8cf0011"),
            "shared.application",
            1);
        Definition second = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition,
            Guid.Parse("82964f9f-b865-4ec4-9e77-b84c714fb81c"),
            "shared.application",
            2);
        DefinitionStoreProject projectOne = BrowserDefinitionStoreTests.CreateProject(projectId: "claim-one", name: "Shared App", first);
        DefinitionStoreProject projectTwo = BrowserDefinitionStoreTests.CreateProject(projectId: "claim-two", name: "Shared App", second);
        context.Services.AddSingleton<IDefinitionStoreProvider>(
            TestDefinitionStoreProvider.FromIndex(
                [projectOne, projectTwo],
                ("claim-one", first.Revision, first),
                ("claim-two", second.Revision, second)));

        IRenderedComponent<MudBlazor.MudDialogProvider> dialog = BrowserFixture.DialogSurface(context);
        var component = context.Render<Pages.Catalogue>();
        await Assert.That(component.FindAll("article")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-action='open-directory']")).IsEmpty();
        await component.Find("article [data-action='open-project-details']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dialog.FindAll("[data-details-revision]")).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DirectoryActionAdmitsBeforeNavigationAndDisposalRejectsLateSnapshots(bool dispose)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<DefinitionStoreResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Definition storeDefinition = BrowserDefinitionStoreTests.WithIdentity(
            BrowserFixture.Definition,
            Guid.Parse("5df3b349-8ee2-4b02-b8df-40e557eb52f1"),
            "publisher.example.app",
            1);
        DefinitionStoreProject demo = BrowserDefinitionStoreTests.CreateProject(projectId: "demo", name: "Demo Store", storeDefinition);
        context.Services.AddSingleton<IDefinitionStoreProvider>(new TestDefinitionStoreProvider(
            _ => Task.FromResult<IReadOnlyList<DefinitionStoreProject>>([demo]),
            (_, _, _) =>
            {
                started.TrySetResult();
                return pending.Task;
            }));
        var registry = context.Services.GetRequiredService<BrowserDefinitionRegistry>();
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        var component = context.Render<Pages.Catalogue>();

        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task click = actions.Start(async () =>
            await component.InvokeAsync(() => component.Find("[data-action='open-directory']").ClickAsync(new MouseEventArgs())).ConfigureAwait(continueOnCapturedContext: true));
        await started.Task.ConfigureAwait(continueOnCapturedContext: true);
        if (dispose) await context.DisposeComponentsAsync().ConfigureAwait(continueOnCapturedContext: true);
        pending.SetResult(new DefinitionStoreSuccess(storeDefinition));
        await click.ConfigureAwait(continueOnCapturedContext: true);

        if (dispose)
        {
            await Assert.That(registry.Current.Definitions.Any(item => item.Digest == storeDefinition.Digest)).IsFalse();
            await Assert.That(navigation.Uri).DoesNotContain(storeDefinition.FamilyId.ToString("D"));
        }
        else
        {
            await Assert.That(registry.Current.Definitions.Any(item => item.Digest == storeDefinition.Digest)).IsTrue();
            await Assert.That(navigation.Uri).EndsWith($"launch/{storeDefinition.FamilyId:D}?digest={storeDefinition.Digest.Value}");
        }
    }

    [Test]
    public async Task EmbeddedStoreRendersInCatalogueAndOpensSelectedProjectRevision()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var navigation = context.Services.GetRequiredService<NavigationManager>();

        var catalogue = context.Render<Pages.Catalogue>();
        await Assert.That(catalogue.FindAll("article").Any(card => card.TextContent.Contains("Minimal self-hosted service", StringComparison.Ordinal))).IsTrue();
        await Assert.That(catalogue.FindAll("[data-project='islamu-event'] [data-project-logo]")).Count().IsEqualTo(1);
        await Assert.That(catalogue.Find("[data-project='islamu-event'] [data-project-logo]").GetAttribute("src")).StartsWith("data:image/png;base64,");
        await Assert.That(catalogue.FindAll("[data-project-monogram]")).IsNotEmpty();

        IRenderedComponent<MudBlazor.MudDialogProvider> dialog = BrowserFixture.DialogSurface(context);
        await catalogue.Find("[data-project='islamu-event'] [data-action='open-project-details']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dialog.FindAll("[data-project-details-dialog]")).Count().IsEqualTo(1);
        await Assert.That(dialog.Find("[data-icon-attribution]").TextContent).Contains("CC-BY-4.0");
        await Assert.That(dialog.FindAll("[data-details-outputs] li")).IsNotEmpty();

        navigation.NavigateTo("store/minimal-self-hosted");
        var projectPage = context.Render<Pages.StoreProject>(parameters => parameters.Add(page => page.ProjectId, "minimal-self-hosted"));
        await projectPage.Find("#store-revision").ChangeAsync(new ChangeEventArgs { Value = "1.0" }).ConfigureAwait(continueOnCapturedContext: true);
        await projectPage.Find("button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(navigation.Uri).Contains("launch/");
        await Assert.That(navigation.Uri).Contains("digest=");
    }

    [Test]
    public async Task CatalogueAndStoreProjectExposeReadOnlyExploreLinksAndBrowserExcludesArtifacts()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);

        var catalogue = context.Render<Pages.Catalogue>();
        await Assert.That(catalogue.FindAll("[data-action='explore-definition']").Count).IsGreaterThan(0);
        await Assert.That(catalogue.Find("[data-action='explore-definition']").GetAttribute("href")).StartsWith("explore/");

        var projectPage = context.Render<Pages.StoreProject>(parameters => parameters.Add(page => page.ProjectId, "minimal-self-hosted"));
        await Assert.That(projectPage.FindAll("[data-action='explore-definition']").Count).IsEqualTo(1);

        var referenced = typeof(ConfigurationEditor).Assembly.GetReferencedAssemblies().Select(name => name.Name);
        await Assert.That(referenced.Any(name => string.Equals(a: name, b: "Configurator.Artifacts", StringComparison.Ordinal))).IsFalse();
    }

    private static Definition Revision(Definition source, long revision)
    {
        JsonNode node = JsonNode.Parse(source.CanonicalBytes.Span)!;
        node["revision"] = revision;
        node["applicationVersions"] = new JsonArray("2.0");
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(node.ToJsonString()));
    }
}
