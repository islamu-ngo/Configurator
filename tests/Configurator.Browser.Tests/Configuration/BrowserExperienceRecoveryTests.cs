namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Components.Configuration;
using Configurator.Browser.Pages;
using Configurator.Browser.Resources;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Presentation.Store;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserExperienceRecoveryTests
{
    private static Definition CreateRecoveryDefinition(bool multiArtifact = false, bool withGeneratedSecret = false)
    {
        var properties = new JsonObject
        {
            ["hostname"] = JsonNode.Parse("""{"type":"string","title":"Hostname","x-configurator":{"sensitivity":"public","detail":"basic"}}""")!,
            ["port"] = JsonNode.Parse("""{"type":"integer","title":"Port","minimum":1,"maximum":65535,"x-configurator":{"sensitivity":"public","detail":"basic"}}""")!,
            ["token"] = JsonNode.Parse(withGeneratedSecret
                ? """{"type":"string","title":"API token","minLength":16,"x-configurator":{"sensitivity":"secret","detail":"basic","secret":{"kind":"password","acquisition":"local","generation":{"length":24}}}}"""
                : """{"type":"string","title":"API token","x-configurator":{"sensitivity":"secret","detail":"basic"}}""")!
        };

        var sectionPointers = new JsonArray("/hostname", "/port", "/token");
        for (int index = 0; index < 8; index++)
        {
            string name = $"setting{index}";
            properties[name] = new JsonObject
            {
                ["type"] = "string",
                ["title"] = $"Setting {index}",
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public", ["detail"] = "basic" }
            };
            sectionPointers.Add("/" + name);
        }

        var outputs = new JsonObject
        {
            ["config.json"] = new JsonObject { ["format"] = "json" }
        };
        if (multiArtifact)
        {
            outputs["env.dotenv"] = new JsonObject
            {
                ["format"] = "dotenv",
                ["bindings"] = new JsonObject
                {
                    ["HOST"] = "/hostname",
                    ["PORT"] = "/port"
                }
            };
        }

        var root = new JsonObject
        {
            ["$schema"] = "urn:islamu:configurator:authoring:v0.0.1",
            ["identity"] = new JsonObject
            {
                ["familyId"] = Guid.NewGuid().ToString("D"),
                ["revision"] = 1
            },
            ["project"] = new JsonObject
            {
                ["id"] = "recovery.test",
                ["name"] = "Recovery Test App"
            },
            ["applicationVersions"] = new JsonArray("1.0"),
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("hostname", "port"),
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = properties
            },
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "core",
                ["sections"] = new JsonArray
                {
                    new JsonObject { ["id"] = "general", ["title"] = "General", ["pointers"] = sectionPointers }
                },
                ["journeys"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "core",
                        ["title"] = "Standard setup",
                        ["description"] = "Essential host settings",
                        ["sections"] = new JsonArray("general")
                    }
                }
            },
            ["outputs"] = outputs
        };

        return DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(root.ToJsonString()));
    }

    [Test]
    public async Task ImportRenderingFailurePreservesAnswersAndOffersRetry()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var js = new RecoveryJsBoundary(context.JSInterop.JSRuntime);
        await using var jsLifetime = js.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(js);
        var editor = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, CreateRecoveryDefinition()));
        await js.ReleaseStartupFrameAsync(editor).ConfigureAwait(continueOnCapturedContext: true);
        await js.DrainAllMountsAsync(editor).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(editor, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "kept.example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;

        js.FailComparisonYield = true;
        await editor.InvokeAsync(() => editor.Instance.LoadAsync(new MemoryStream("{}"u8.ToArray()))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[role='status'][data-code='import-read-failed']")).IsNotNull();
        await Assert.That(editor.Find("[data-action='recover-status']").GetAttribute("data-recovery-target")).IsEqualTo("import");
        await editor.Find("[data-action='recover-status']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("#import-artifact")).IsNotNull();
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("kept.example.test");
    }

    [Test]
    [Arguments(ConfigureLayoutMode.SectionBySection)]
    [Arguments(ConfigureLayoutMode.AllSections)]
    public async Task FailedAndCanceledPrivateOperationsPreserveInputAndOfferReachableRecovery(ConfigureLayoutMode mode)
    {
        Definition definition = CreateRecoveryDefinition(multiArtifact: true, withGeneratedSecret: true);
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var artifactsModule = context.JSInterop.SetupModule("./js/browser-artifacts.js");
        artifactsModule.Setup<bool>("copy", _ => true).SetResult(result: false);

        var editor = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, definition));
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;
        if (mode == ConfigureLayoutMode.AllSections)
            await editor.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await editor.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "preserved.example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("[data-field='port'] input").InputAsync(new ChangeEventArgs { Value = "not-a-number" }).ConfigureAwait(continueOnCapturedContext: true);

        // 1. Preparation failure (`input-type-invalid`): preserves input and offers direct correction recovery.
        await BrowserFixture.SelectPanelAsync(editor, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("#prepare-complete").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[role='status'][data-code='input-type-invalid']")).IsNotNull();
        var correctionRecovery = editor.Find("[data-action='recover-status']");
        await Assert.That(correctionRecovery.GetAttribute("data-recovery-target")).IsEqualTo("correction");
        await correctionRecovery.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[data-layout-active]").GetAttribute("data-layout-active"))
            .IsEqualTo(mode == ConfigureLayoutMode.AllSections ? "all-sections" : "section-by-section");
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("preserved.example.test");

        // Fix port so valid preparation succeeds.
        await editor.Find("[data-field='port'] input").InputAsync(new ChangeEventArgs { Value = "443" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[role='status']").GetAttribute("data-code")).IsEqualTo("answers-changed");
        await Assert.That(editor.FindAll("[data-action='recover-status']")).IsEmpty();

        // 2. Import consent refusal then oversized import file: both preserve hostname and offer reachable recovery.
        await BrowserFixture.OpenWorkspaceUtilityAsync(editor, "import").ConfigureAwait(continueOnCapturedContext: true);
        var importFile = editor.FindComponent<InputFile>();
        await editor.InvokeAsync(() => importFile.UploadFiles(
            InputFileContent.CreateFromBinary(Encoding.UTF8.GetBytes("{}"), "small.json"))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[role='status'][data-code='import-secret-consent-required']")).IsNotNull();
        var consentRecovery = editor.Find("[data-action='recover-status']");
        await Assert.That(consentRecovery.GetAttribute("data-recovery-target")).IsEqualTo("consent");
        await consentRecovery.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("#secret-consent").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);

        await BrowserFixture.OpenWorkspaceUtilityAsync(editor, "import").ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("#import-artifact").ChangeAsync(new ChangeEventArgs { Value = "out-config.json" }).ConfigureAwait(continueOnCapturedContext: true);
        importFile = editor.FindComponent<InputFile>();
        await editor.InvokeAsync(() => importFile.UploadFiles(
            InputFileContent.CreateFromBinary(new byte[1024 * 1024 + 16], "too-large.json"))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[role='status'][data-code='import-too-large']")).IsNotNull();
        await Assert.That(editor.Find("[data-action='recover-status']").GetAttribute("data-recovery-target")).IsEqualTo("import");
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("preserved.example.test");

        // 3. Aggregate export failure: preserves prepared artifacts and offers direct retry action without losing answers.
        await BrowserFixture.SelectPanelAsync(editor, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("#prepare-draft").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("[data-action='copy-all-files']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[role='status'][data-code='aggregate-export-unavailable']")).IsNotNull();
        var retryExport = editor.Find("[data-action='recover-status']");
        await Assert.That(retryExport.GetAttribute("data-recovery-target")).IsEqualTo("retry-aggregate-export");
        artifactsModule.Setup<bool>("copy", _ => true).SetResult(result: true);
        await retryExport.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[role='status']").GetAttribute("data-code")).IsEqualTo("aggregate-copied");
        await Assert.That(editor.FindAll("[data-action='recover-status']")).IsEmpty();

        // 4. Secret value preservation across recovery.
        await BrowserFixture.SelectPanelAsync(editor, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("[data-field='token'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-existing-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("preserved.example.test");
        await Assert.That(form.Snapshot().Values["token"].GetString()).IsEqualTo("synthetic-existing-secret");
    }

    [Test]
    public async Task CanceledSecretGenerationPreservesExistingSecretAndOffersRetryWithoutFalseFailure()
    {
        Definition definition = CreateRecoveryDefinition(withGeneratedSecret: true);
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var boundary = new RecoveryJsBoundary(context.JSInterop.JSRuntime);
        await using var boundaryLifetime = boundary.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(boundary);

        using var form = new DefinitionFormModel(definition.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(["hostname"], "secret-test.example");
        form.EditValue(["token"], "synthetic-existing-secret");

        var component = context.Render<ConfigurationSecretActions>(parameters => parameters
            .Add(item => item.Form, form)
            .Add(item => item.Schema, definition.Preparation.Configuration.Properties["token"])
            .Add(item => item.Location, DefinitionPath.FromSegments(["token"]))
            .Add(item => item.ControlId, form.GetEditorIdentity(["token"]))
            .Add(item => item.Title, "API token")
            .Add(item => item.Value, "synthetic-existing-secret"));

        boundary.HoldMountSteps = true;
        Task generating = component.Find("[data-secret-action='generate']").ClickAsync(new MouseEventArgs());
        await boundary.MountStepEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-secret-action='cancel']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        boundary.ReleaseAllHeldSteps();
        await generating.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        var status = component.Find("[data-secret-status='secret-cancelled']");
        await Assert.That(status.TextContent).IsEqualTo(BrowserStrings.Get(key: "SecretCancelled", locale: "en"));
        await Assert.That(form.Snapshot().Values["token"].GetString()).IsEqualTo("synthetic-existing-secret");
        await Assert.That(component.Find("[data-secret-action='retry']")).IsNotNull();
        await Assert.That(component.Find("[data-operation-phase='private-secret']")).IsNotNull();
    }

    [Test]
    public async Task HeldStartupImportAndExportCannotPublishAfterCancellationOrReplacement()
    {
        Definition first = CreateRecoveryDefinition();
        Definition second = CreateRecoveryDefinition();
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var boundary = new RecoveryJsBoundary(context.JSInterop.JSRuntime);
        await using var boundaryLifetime = boundary.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(boundary);

        // Held startup before replacement cannot mutate or leave old form active.
        var component = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, first));
        await boundary.StartupRenderEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        component.Render(parameters => parameters.Add(item => item.Definition, second));
        await boundary.ReleaseStartupFrameAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await boundary.DrainAllMountsAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionFormModel currentForm = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(currentForm.Definition).IsSameReferenceAs(second.Preparation);

        // Held import stream cancelled by leaving Configure cannot alter typed answers.
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "kept.example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        long revision = currentForm.InputRevision;
        using var heldStream = new HeldReadStream();
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task importing = actions.Start(async () =>
            await component.InvokeAsync(() => component.Instance.LoadAsync(heldStream)).ConfigureAwait(continueOnCapturedContext: true));
        await heldStream.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        heldStream.Release.TrySetResult();
        await importing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(currentForm.Snapshot().Values["hostname"].GetString()).IsEqualTo("kept.example.test");
        await Assert.That(currentForm.InputRevision).IsEqualTo(revision);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);

        // Held export after edit invalidation cannot publish stale copied state.
        await component.Find("[data-field='port'] input").InputAsync(new ChangeEventArgs { Value = "8080" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#prepare-draft").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        var copyStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var copyRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        boundary.OnCopy = () =>
        {
            copyStarted.TrySetResult();
            return copyRelease.Task;
        };
        Task copying = component.Find("[data-action='copy-file']").ClickAsync(new MouseEventArgs());
        await copyStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "changed.example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        copyRelease.SetResult(result: true);
        await copying.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[role='status']").GetAttribute("data-code")).IsEqualTo("answers-changed");
        await Assert.That(currentForm.OutputWorkflow.Tasks.SelectMany(task => task.Deliveries)).IsEmpty();
    }

    [Test]
    public async Task WaitingServiceWorkerUpdateNeverInterruptsOrReloadsActiveWorkspace()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        module.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = true, UpdateWaiting = true });
        module.Setup<long>("subscribeConnectivity", _ => true).SetResult(1L);
        module.SetupVoid("unsubscribeConnectivity", 1L).SetVoidResult();
        module.Setup<bool>("beginWorkspace", 1L).SetResult(result: true);
        module.SetupVoid("endWorkspace", 2L).SetVoidResult();

        var policy = new BrowserOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        await policy.InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(policy.UpdateWaiting).IsTrue();
        await Assert.That(await policy.BeginWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(policy.IsWorkspaceActive).IsTrue();
        await Assert.That(context.JSInterop.Invocations.Any(call =>
            call.Identifier.Contains("skipWaiting", StringComparison.OrdinalIgnoreCase) ||
            call.Identifier.Contains("reload", StringComparison.OrdinalIgnoreCase))).IsFalse();
        await policy.EndWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task DirectoryUnavailableOffersKeyboardRetryAndRecoversWithoutLosingBundledDefinitions()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        bool shouldFail = true;
        Definition recoveryProject = CreateRecoveryDefinition();
        var storeProject = new DefinitionStoreProject
        {
            ProjectId = "recovery.app",
            Name = "Recovery Store Project",
            Description = "Public metadata",
            SourceRepository = "https://publisher.example/recovery.app",
            License = "MIT",
            Tags = ["directory"],
            ApplicationId = recoveryProject.ApplicationId,
            FamilyId = recoveryProject.FamilyId,
            Revisions =
            [
                new DefinitionStoreRevision
                {
                    Revision = recoveryProject.Revision,
                    Digest = recoveryProject.Digest.Value,
                    Publisher = recoveryProject.Publisher,
                    Title = recoveryProject.Title,
                    SoftwareVersion = recoveryProject.ApplicationVersions[0],
                    CompatibleVersions = recoveryProject.ApplicationVersions,
                    ApplicationVersions = recoveryProject.ApplicationVersions,
                    EntryPoints = recoveryProject.EntryPoints,
                    Locales = recoveryProject.Preparation.Locales,
                    OutputNames = recoveryProject.Preparation.Artifacts.Select(artifact => artifact.FileName).ToArray(),
                    SnapshotPath = $"definitions/recovery.app/recovery.app-{recoveryProject.ApplicationVersions[0]}.json"
                }
            ]
        };

        context.Services.AddSingleton<IDefinitionStoreProvider>(new TestDefinitionStoreProvider(
            _ => shouldFail
                ? Task.FromException<IReadOnlyList<DefinitionStoreProject>>(new DefinitionStoreException("store-unavailable"))
                : Task.FromResult<IReadOnlyList<DefinitionStoreProject>>([storeProject])));

        var page = context.Render<Catalogue>();
        await Assert.That(page.Find("[data-directory-state]").GetAttribute("data-directory-state")).IsEqualTo("unavailable");
        await Assert.That(page.FindAll("[data-task-card='fresh']")).Count().IsGreaterThan(0);
        await Assert.That(page.FindAll("[data-action='open-card-menu']")).Count().IsGreaterThan(0);

        shouldFail = false;
        await page.Find("[data-action='retry-directory']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.Find("[data-directory-state]").GetAttribute("data-directory-state")).IsEqualTo("ready");
        await Assert.That(page.Find("[data-project='recovery.app']")).IsNotNull();
    }
}
