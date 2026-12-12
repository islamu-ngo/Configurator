namespace Configurator.Browser.Tests;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed class BrowserEventManifestWorkflowTests
{
    private static readonly Guid EventFamilyId = Guid.Parse("f79259e8-af23-49b0-8d8d-6e371cc96080");
    private static readonly Guid GrafanaFamilyId = Guid.Parse("c9091324-8fc2-42ed-a659-95b708d4c0a4");
    private static readonly Guid SecretGenerationFamilyId = Guid.Parse("b2bed5a4-def5-4818-8cfa-1a5bd0ffc43c");
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task CompleteEventManifestContainsExactlyTypedTenantRowsAndNoInactiveArtifacts(int count)
    {
        var definition = BrowserDefinitionRegistry.LoadBundled().Current.Resolve(Guid.Parse("f79259e8-af23-49b0-8d8d-6e371cc96080"));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var module = context.JSInterop.SetupModule("./js/browser-artifacts.js");
        module.Setup<bool>("copy", _ => true).SetResult(result: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "operation", value: "configuration-manifest").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "guided" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='configurationManifest.metadata.name'] input").InputAsync(new ChangeEventArgs { Value = "qa-config" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='configurationManifest.spec.instance.settings'] > fieldset > button[data-action='expand-optional']")
            .ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='configurationManifest.spec.instance.settings.modules.tech_enabled'] input").GetAttribute("type")).IsEqualTo("password");
        await component.Find("[data-field='configurationManifest.spec.instance.settings.modules.tech_enabled'] input").InputAsync(new ChangeEventArgs { Value = "true" }).ConfigureAwait(continueOnCapturedContext: true);
        var tenants = new JsonArray();
        if (count == 0) await component.Find("[data-field='configurationManifest.tenants'] > fieldset > button[data-action='supply-list']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        for (int index = 0; index < count; index++)
        {
            await component.Find("[data-field='configurationManifest.tenants'] > fieldset > button[data-action='add-item']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            string row = $"configurationManifest.tenants.{index}";
            await ExpandIfCollapsed($"{row}.metadata.name").ConfigureAwait(continueOnCapturedContext: true);
            await component.Find($"[data-field='{row}.metadata.name'] input").InputAsync(new ChangeEventArgs { Value = "tenant-" + index }).ConfigureAwait(continueOnCapturedContext: true);
            await ExpandIfCollapsed($"{row}.spec.displayName").ConfigureAwait(continueOnCapturedContext: true);
            await component.Find($"[data-field='{row}.spec.displayName'] input").InputAsync(new ChangeEventArgs { Value = "Tenant " + index }).ConfigureAwait(continueOnCapturedContext: true);
            foreach (string name in new[] { "settings", "documents", "legalDocuments" })
            {
                string path = $"{row}.spec.{name}";
                await ExpandIfCollapsed(path).ConfigureAwait(continueOnCapturedContext: true);
                await component.Find($"[data-field='{path}'] > fieldset > button[data-action='supply-object']")
                    .ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            }
            tenants.Add(new JsonObject
            {
                ["metadata"] = new JsonObject { ["name"] = "tenant-" + index },
                ["spec"] = new JsonObject
                {
                    ["displayName"] = "Tenant " + index,
                    ["settings"] = new JsonObject(),
                    ["documents"] = new JsonObject(),
                    ["legalDocuments"] = new JsonObject()
                }
            });
        }
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await Assert.That(component.Find(".configuration-editor__artifact .configuration-files__heading").TextContent).IsEqualTo("configuration-manifest.json");
        await component.Find(".configuration-editor__artifact [data-action='copy-file']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        byte[] bytes = (byte[])module.Invocations.Single(call => call.Identifier == "open").Arguments[2]!;
        using JsonDocument actual = JsonDocument.Parse(bytes);
        JsonNode expected = JsonNode.Parse("""
            {"$schema":"https://schemas.islamu.org/event/configuration-manifest/v1alpha2/schema.json",
             "apiVersion":"configuration.islamu.org/v1alpha2","kind":"ConfigurationManifest","metadata":{"name":"qa-config"},
             "spec":{"instance":{"settings":{"modules.tech_enabled":true},"documents":{},"legalDocuments":{}},"tenants":[]}}
            """)!;
        expected["spec"]!["tenants"] = tenants;
        await Assert.That(JsonElement.DeepEquals(element1: actual.RootElement, element2: JsonSerializer.SerializeToElement(expected))).IsTrue();

        async Task ExpandIfCollapsed(string path)
        {
            var expand = component.FindAll($"[data-field='{path}'] > div > button[data-action='expand-field']")
                .SingleOrDefault();
            if (expand is not null)
                await expand.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task EventDevelopmentBilingualWorkbenchExercisesGuidedCompactUndoDocumentReviewAndFiles(string locale)
    {
        Definition definition = LoadRepositoryDefinition("examples/islamu-event/definition.json");
        await Assert.That(definition.ApplicationVersions.Single()).IsEqualTo("v0.1");
        await Assert.That(definition.FamilyId).IsEqualTo(EventFamilyId);

        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([definition]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var developerBridge = new DeveloperBridge(context.JSInterop.JSRuntime);
        await using var developerBridgeLifetime = developerBridge.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(developerBridge);
        var artifacts = context.JSInterop.SetupModule("./js/browser-artifacts.js");
        artifacts.Setup<bool>("copy", _ => true).SetResult(result: true);

        var layout = BrowserFixture.RenderWorkspace(context, definition);
        var form = layout.FindComponents<ConfigurationField>()[0].Instance.Form;

        await layout.InvokeAsync(() => form.SelectLocale(locale)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Locale).IsEqualTo(locale);
        await Assert.That(layout.Find(".configuration-editor").GetAttribute("dir"))
            .IsEqualTo(locale == "ar" ? "rtl" : "ltr");

        // Verify canonical section and pointer-prefix ownership without Event-specific branching.
        IElement basicsTab = BrowserFixture.SectionNavigation(context, layout).Find("[data-section='basics']");
        await Assert.That(basicsTab.TextContent)
            .Contains(locale == "ar" ? "الإعدادات الأساسية" : "Essentials");
        DefinitionFormSection basicsSection = form.Projection.Sections.Single(section => section.Id == "basics");
        DefinitionFormSection manifestSection = form.Projection.Sections.Single(section => section.Id == "manifest");
        await Assert.That(basicsSection.Fields).Contains("apiEndpoint");
        await Assert.That(basicsSection.Fields).Contains("platform");
        await Assert.That(manifestSection.Fields).Contains("configurationManifest");

        // Guided editing + Undo / Redo across an active deployment context.
        await layout.Find("[data-context-pair='separate-images:all']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SectionNavigation(context, layout).Find("[data-section='basics']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await layout.Find("[data-field='apiEndpoint'] input").InputAsync(new ChangeEventArgs { Value = "https://api-one.example.org" }).ConfigureAwait(continueOnCapturedContext: true);
        await layout.Find("[data-field='apiEndpoint'] input").InputAsync(new ChangeEventArgs { Value = "https://api-two.example.org" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["apiEndpoint"].GetString()).IsEqualTo("https://api-two.example.org");

        await layout.Find("[data-action='undo']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["apiEndpoint"].GetString()).IsEqualTo("https://api-one.example.org");
        await layout.Find("[data-action='redo']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["apiEndpoint"].GetString()).IsEqualTo("https://api-two.example.org");

        // Compact continuous workspace round-trip without prematurely unlocking secrets.
        await layout.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(layout.FindAll("[data-layout-active='all-sections']").Count).IsEqualTo(1);
        await Assert.That(form.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
        await Assert.That(layout.FindAll("[data-field='apiEndpoint']").Count).IsEqualTo(1);

        await layout.Find("[data-layout-mode='section-by-section']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(layout.Find("[data-field='apiEndpoint'] input").GetAttribute("value"))
            .IsEqualTo("https://api-two.example.org");

        // Document (JSON) preview & apply inside developer mode.
        await BrowserFixture.SetSecretConsentAsync(layout, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(layout, "document").ConfigureAwait(continueOnCapturedContext: true);
        var developer = layout.FindComponent<ConfigurationDeveloper>();
        await developerBridge.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        JsonNode candidate = JsonNode.Parse(developerBridge.CurrentText)!;
        candidate["values"]!["apiEndpoint"] = "https://api-doc.example.org";
        await developer.InvokeAsync(() => developerBridge.ChangeAsync(candidate.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true);
        await developer.Find("[data-action='developer-preview']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await developer.Find("[data-action='developer-apply']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.CloseWorkspaceUtilityAsync(layout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["apiEndpoint"].GetString()).IsEqualTo("https://api-doc.example.org");

        // Switch to configuration-manifest, complete required manifest entries, review and prepare file.
        await BrowserFixture.NotifyChoiceAsync(layout, @field: "operation", value: "configuration-manifest").ConfigureAwait(continueOnCapturedContext: true);
        await layout.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "guided" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SectionNavigation(context, layout).Find("[data-section='manifest']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await layout.Find("[data-field='configurationManifest.metadata.name'] input")
            .InputAsync(new ChangeEventArgs { Value = "qa-development-" + locale }).ConfigureAwait(continueOnCapturedContext: true);
        await layout.Find("[data-field='configurationManifest.spec.instance.settings'] > fieldset > button")
            .ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await layout.Find("[data-field='configurationManifest.spec.instance.settings.modules.tech_enabled'] input")
            .InputAsync(new ChangeEventArgs { Value = "true" }).ConfigureAwait(continueOnCapturedContext: true);
        await layout.Find("[data-field='configurationManifest.tenants'] > fieldset > button[data-action='supply-list']")
            .ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(layout, "review").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(layout.FindAll("[data-workflow-panel='review']").Count).IsEqualTo(1);

        await BrowserFixture.PrepareAsync(layout, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(layout.FindAll(".configuration-editor__artifact").Count).IsEqualTo(1);
        await Assert.That(layout.Find(".configuration-editor__artifact .configuration-files__heading").TextContent)
            .IsEqualTo("configuration-manifest.json");
    }

    [Test]
    public async Task NonEventGrafanaAndSecretGenerationExamplesRunWithZeroEventBranches()
    {
        Definition grafana = LoadRepositoryDefinition("examples/grafana-13.2.2/setup-definition.json");
        await Assert.That(grafana.FamilyId).IsEqualTo(GrafanaFamilyId);
        await Assert.That(grafana.Preparation.Deployment).IsNull();

        var grafanaContext = BrowserFixture.Context(new BrowserDefinitionRegistry([grafana]));
        await using var grafanaContextLifetime = grafanaContext.ConfigureAwait(continueOnCapturedContext: true);
        var grafanaLayout = BrowserFixture.RenderWorkspace(grafanaContext, grafana);
        var grafanaForm = grafanaLayout.FindComponents<ConfigurationField>()[0].Instance.Form;

        var nav = BrowserFixture.SectionNavigation(grafanaContext, grafanaLayout);
        await Assert.That(nav.FindAll("[data-section='server']").Count).IsEqualTo(1);
        await Assert.That(nav.FindAll("[data-section='datasource']").Count).IsEqualTo(1);
        await Assert.That(nav.FindAll("[data-section='basics']")).IsEmpty();
        await Assert.That(grafanaLayout.FindAll("#configuration-output")).IsEmpty();
        await Assert.That(grafanaLayout.FindAll("[data-workspace-scope]")).IsEmpty();

        await grafanaLayout.Find("[data-field='server.domain'] input").InputAsync(new ChangeEventArgs { Value = "grafana-1.example.org" }).ConfigureAwait(continueOnCapturedContext: true);
        await grafanaLayout.Find("[data-field='server.domain'] input").InputAsync(new ChangeEventArgs { Value = "grafana-2.example.org" }).ConfigureAwait(continueOnCapturedContext: true);
        await grafanaLayout.Find("[data-action='undo']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(grafanaForm.Snapshot().Values["server"].GetProperty("domain").GetString()).IsEqualTo("grafana-1.example.org");
        await grafanaLayout.Find("[data-action='redo']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await grafanaLayout.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(grafanaLayout.FindAll("[data-layout-active='all-sections']").Count).IsEqualTo(1);
        await Assert.That(grafanaLayout.FindAll("[data-field='server.domain']").Count).IsEqualTo(1);
        await grafanaLayout.Find("[data-layout-mode='section-by-section']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await grafanaLayout.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "guided" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SectionNavigation(grafanaContext, grafanaLayout).Find("[data-section='datasource']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await grafanaLayout.Find("[data-field='datasource.name'] input").InputAsync(new ChangeEventArgs { Value = "Graphite" }).ConfigureAwait(continueOnCapturedContext: true);
        await grafanaLayout.Find("[data-field='datasource.url'] input").InputAsync(new ChangeEventArgs { Value = "https://graphite.example.org" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(grafanaLayout, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(grafanaLayout.FindAll("[data-prepared-file='environment']").Count).IsEqualTo(1);
        await Assert.That(grafanaLayout.FindAll("[data-prepared-file='datasource']").Count).IsEqualTo(1);

        // Modal secret generator runs generically for any definition declaring local generation policy.
        Definition secretGen = LoadRepositoryDefinition("examples/secret-generation/setup-definition.json");
        await Assert.That(secretGen.FamilyId).IsEqualTo(SecretGenerationFamilyId);
        var secretContext = BrowserFixture.Context(new BrowserDefinitionRegistry([secretGen]));
        await using var secretContextLifetime = secretContext.ConfigureAwait(continueOnCapturedContext: true);
        var secretLayout = BrowserFixture.RenderWorkspace(secretContext, secretGen);
        var secretForm = secretLayout.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.SetSecretConsentAsync(secretLayout, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await secretLayout.Find("[data-field='password'] [data-secret-action='open-generator']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(secretLayout.FindAll("[data-secret-generator-dialog]").Count).IsEqualTo(1);
        await secretLayout.Find("[data-secret-generator-generate]").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        string preview = secretLayout.Find("[data-secret-generator-preview]").GetAttribute("value")!;
        await Assert.That(preview.Length).IsEqualTo(32);
        await Assert.That(secretForm.Snapshot().Values.ContainsKey("password")).IsFalse();
        await secretLayout.Find("[data-secret-generator-apply]").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(secretForm.Snapshot().Values["password"].GetString()).IsEqualTo(preview);
        await Assert.That(secretForm.AnswerOrigin(["password"])).IsEqualTo(DefinitionAnswerOrigin.Generated);
    }

    private static Definition LoadRepositoryDefinition(string relativePath)
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(path1: current.FullName, path2: "Configurator.slnx")))
            current = current.Parent;
        if (current is null) throw new InvalidOperationException("Repository root not found.");
        string fullPath = Path.Combine(path1: current.FullName, path2: relativePath);
        return DefinitionCodec.ParseJson(File.ReadAllBytes(fullPath));
    }

    private sealed class DeveloperBridge(IJSRuntime fallback) : IJSRuntime, IJSInProcessObjectReference
    {
        private byte[] _source = [];
        private ConfigurationDeveloper? _owner;
        private long _generation;
        private long _version;
        private bool _active;

        internal TaskCompletionSource Mounted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string CurrentText => Encoding.UTF8.GetString(_source);

        internal Task ChangeAsync(string text)
        {
            if (!_active || _owner is null) throw new InvalidOperationException("editor-retired");
            CryptographicOperations.ZeroMemory(_source);
            _source = Encoding.UTF8.GetBytes(text);
            _version++;
            return _owner.OnEditorChangedAsync(generation: _generation, version: _version, dirty: true, historyLimited: false);
        }

        public TValue Invoke<TValue>(string identifier, params object?[]? args)
        {
            if (identifier == "retire" && args is not null && (long)args[0]! >= _generation) Retire();
            return default!;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import" && args?[0]?.ToString() is not ("./js/configuration-developer.js" or "./js/configuration-rendering.js"))
                return await fallback.InvokeAsync<TValue>(identifier, cancellationToken, args).ConfigureAwait(continueOnCapturedContext: true);

            object? result = null;
            if (identifier is "import" or "createBridge") result = this;
            else if (identifier == "mount")
            {
                _generation = (long)args![0]!;
                _owner = ((DotNetObjectReference<ConfigurationDeveloper>)args[2]!).Value;
                var options = (ConfigurationDeveloper.EditorOptions)args[3]!;
                CryptographicOperations.ZeroMemory(_source);
                _source = options.Source.ToArray();
                _version = 1;
                _active = true;
                result = _version;
                Mounted.TrySetResult();
            }
            else if (identifier == "read") result = _source.ToArray();
            else if (identifier == "markApplied" || identifier == "freeze" && args?[2] is true) result = true;
            else if (identifier == "replace")
            {
                byte[] replacement = (byte[])args![2]!;
                CryptographicOperations.ZeroMemory(_source);
                _source = replacement.ToArray();
                _version++;
                result = new ConfigurationDeveloper.EditorState(_version, Dirty: true, HistoryLimited: false);
            }
            else if (identifier == "retire" && args is not null && (long)args[0]! >= _generation) Retire();
            return result is null ? default! : (TValue)result;
        }

        private void Retire()
        {
            _active = false;
            _owner = null;
            CryptographicOperations.ZeroMemory(_source);
            _source = [];
        }

        public void Dispose() => Retire();
        public ValueTask DisposeAsync()
        {
            Retire();
            return ValueTask.CompletedTask;
        }
    }
}
