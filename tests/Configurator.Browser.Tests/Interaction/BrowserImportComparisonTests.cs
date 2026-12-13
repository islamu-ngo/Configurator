namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;

internal sealed class BrowserImportComparisonTests
{
    [Test]
    public async Task AmbiguousOutputRequiresFormatSelectionBeforeReading()
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        JsonNode second = source["artifacts"]![0]!.DeepClone();
        second["id"] = "second";
        second["fileName"] = "second.json";
        source["artifacts"]!.AsArray().Add(second);
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition,
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()))));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#import-artifact").GetAttribute("value")).IsEqualTo("");
        using var stream = new MemoryStream("{}"u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(stream.Position).IsEqualTo(0);
        await Assert.That(component.Find("#artifact-import").HasAttribute("disabled")).IsTrue();
    }

    [Test]
    [Arguments("""{"obsolete-private-name":"synthetic-unknown-secret"}""")]
    [Arguments("""{"obsolete-private-name":"synthetic-malformed-secret""")]
    public async Task PublicOnlyDefinitionCannotConsumeUnknownOrMalformedInputWithoutConsent(string text)
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        source["configuration"]!["properties"]!["credential"]!["x-configurator"]!["sensitivity"] = "public";
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));

        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(stream.Position).IsEqualTo(0);
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("import-secret-consent-required");
        await Assert.That(component.Markup).DoesNotContain("obsolete-private-name");
        await Assert.That(component.Markup).DoesNotContain("synthetic-");
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ExplicitComparisonPreservesAnswersRevisionAndPreparedOutput()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "workspace.test" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        using var stream = new MemoryStream("""{"mode":"single","hostname":"file.test","credential":"synthetic-compared-secret"}"""u8.ToArray());

        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(form.ImportComparison).IsNotNull();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("workspace.test");
        await Assert.That(form.Snapshot().Values.ContainsKey("credential")).IsFalse();
        var comparison = form.ImportComparison;
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ImportComparison).IsSameReferenceAs(comparison!);
        await Assert.That(component.FindAll(".configuration-editor__artifact").Count).IsEqualTo(1);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ImportComparison).IsSameReferenceAs(comparison!);
        await Assert.That(component.Markup).DoesNotContain("synthetic-compared-secret");
        await Assert.That(component.Markup).DoesNotContain("file.test");
        await Assert.That(context.JSInterop.Invocations.Any(call =>
            call.Arguments.Any(argument => argument is byte[]))).IsFalse();
    }

    [Test]
    public async Task ExplicitComparisonDoesNotCommitInvalidDraftOrRefreshItsControl()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "invalid draft" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        string[] diagnostics = form.InputDiagnostics.Select(item => item.Code).ToArray();
        using var stream = new MemoryStream("""{"mode":"single","hostname":"file.test"}"""u8.ToArray());

        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(form.ImportComparison).IsNotNull();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("invalid draft");
        await Assert.That(form.InputDiagnostics.Select(item => item.Code).SequenceEqual(diagnostics)).IsTrue();
    }

    [Test]
    [Arguments("compare")]
    [Arguments("fill")]
    public async Task FillingRequiresAnExplicitPurposeOrAdoptionAndUsesOneMutation(string purpose)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#import-purpose").GetAttribute("value")).IsEqualTo("fill");
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        if (purpose == "compare")
            await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = purpose }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        using var stream = new MemoryStream("""{"mode":"single","hostname":"adopted.test","credential":"synthetic-adopted-secret"}"""u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        if (purpose == "compare")
        {
            await Assert.That(form.InputRevision).IsEqualTo(revision);
            await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
            await component.Find("[data-action='adopt-import-comparison']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        }
        await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("adopted.test");
        await Assert.That(form.Projection.Entries.Single(entry => entry.FieldId == "hostname").Origin)
            .IsEqualTo(Configurator.Presentation.DefinitionAnswerOrigin.Imported);
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("imported");
    }

    [Test]
    public async Task NestedImportConflictSurfacesLocalizedDeclaredPathInCompareAndAutofillWithoutPrivateLeakage()
    {
        Definition nested = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"5f240342-9eb6-441f-a9c4-3fa6b0fd2694","revision":1},
             "project":{"id":"nested-browser-import","name":"Nested browser import"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "options":{"type":"object","title":"Options","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                 "db":{"type":"object","title":"Database","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                   "host":{"type":"string","title":"Database host","x-configurator":{"sensitivity":"public"}}}},
                 "labels":{"type":"object","title":"Labels","additionalProperties":{"type":"string","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}}}}}},
             "outputs":{"config.json":{"id":"config","format":"json",
               "projection":{"op":"object","members":{"options":{"op":"copy","reference":{"scope":"root","path":"/options"}}}}}}}
            """u8.ToArray());

        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([nested]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, nested));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SetValue(["options", "db", "host"], JsonSerializer.SerializeToElement("existing.test"))).ConfigureAwait(continueOnCapturedContext: true);

        // Compare mode surfaces declared nested conflict location in ConfigurationImportReview.
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        using (var compareStream = new MemoryStream("""{"options":{"db":{"host":"synthetic-canary-secret"}}}"""u8.ToArray()))
            await component.InvokeAsync(() => component.Instance.LoadAsync(compareStream)).ConfigureAwait(continueOnCapturedContext: true);

        string compareLocation = component.Find("[data-import-conflict-location]").TextContent;
        await Assert.That(compareLocation).Contains("Database host");
        await Assert.That(compareLocation).Contains("options / db / host");
        await Assert.That(component.Markup).DoesNotContain("synthetic-canary-secret");

        // Autofill mode surfaces the same declared nested conflict path in status without echoing values.
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "fill" }).ConfigureAwait(continueOnCapturedContext: true);
        using (var fillStream = new MemoryStream("""{"options":{"db":{"host":"synthetic-canary-secret"}}}"""u8.ToArray()))
            await component.InvokeAsync(() => component.Instance.LoadAsync(fillStream)).ConfigureAwait(continueOnCapturedContext: true);

        string fillStatus = component.Find("[role=status]").TextContent;
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("answer-conflict");
        await Assert.That(fillStatus).Contains("Database host");
        await Assert.That(fillStatus).Contains("options / db / host");
        await Assert.That(component.Markup).DoesNotContain("synthetic-canary-secret");

        // Dynamic map conflict stops before private map key and leaks zero private keys or values.
        await component.InvokeAsync(() =>
        {
            form.ResetValue(["options"]);
            form.SetValue(["options", "labels", "workspace-existing-key"], JsonSerializer.SerializeToElement("old"));
        }).ConfigureAwait(continueOnCapturedContext: true);
        using (var mapStream = new MemoryStream("""{"options":{"labels":{"synthetic-private-map-key":"synthetic-canary-secret"}}}"""u8.ToArray()))
            await component.InvokeAsync(() => component.Instance.LoadAsync(mapStream)).ConfigureAwait(continueOnCapturedContext: true);

        string mapStatus = component.Find("[role=status]").TextContent;
        string mapReview = component.Find("[data-import-comparison]").TextContent;
        await Assert.That(mapStatus).Contains("options / labels");
        await Assert.That(mapStatus).DoesNotContain("workspace-existing-key");
        await Assert.That(mapStatus).DoesNotContain("synthetic-private-map-key");
        await Assert.That(mapReview).Contains("options / labels");
        await Assert.That(mapReview).DoesNotContain("workspace-existing-key");
        await Assert.That(mapReview).DoesNotContain("synthetic-private-map-key");
        await Assert.That(component.Markup).DoesNotContain("synthetic-private-map-key");
        await Assert.That(component.Markup).DoesNotContain("synthetic-canary-secret");
    }

    [Test]
    public async Task ComparisonPublicationAndRetirementUseOnlyDedicatedNotifications()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        int inputs = 0, views = 0, comparisons = 0;
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        form.InputChanged += (_, _) => inputs++;
        form.ViewChanged += (_, _) => views++;
        form.ImportComparisonChanged += (_, _) => comparisons++;
        using var stream = new MemoryStream("""{"mode":"single","hostname":"compared.test"}"""u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-import-comparison]").Count).IsEqualTo(1);
        await component.Find("[data-action='clear-import-comparison']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-import-comparison]")).IsEmpty();
        await Assert.That(inputs).IsEqualTo(0);
        await Assert.That(views).IsEqualTo(0);
        await Assert.That(comparisons).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnknownContentOrStructuralMismatchRefusesWholeFileWithoutLeakingPrivateNames(bool structural)
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        source["artifacts"]![0]!["projection"]!["members"]!["version"] = JsonNode.Parse("""{"op":"literal","value":2}""");
        BrowserFixture.SetCapabilities(source, source["requiredCapabilities"]!.AsArray()
            .Select(item => item!.GetValue<string>()).Append("projection.literal").ToArray());
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        string text = structural
            ? """{"version":1,"mode":"single","hostname":"compared.test","credential":"synthetic-private-value"}"""
            : """{"version":2,"mode":"single","hostname":"compared.test","credential":"synthetic-private-value","obsolete-private-name":{"token":"synthetic-unknown-value"}}""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ImportComparison!.Compatibility).IsEqualTo(DefinitionImportCompatibility.ChangesRequired);
        await Assert.That(form.ImportComparison.AutofillEligible).IsFalse();
        await Assert.That(component.Find("[data-action='adopt-import-comparison']").HasAttribute("disabled")).IsTrue();
        await Assert.That(component.FindAll("[data-import-severity='Blocking']").Count).IsGreaterThan(0);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(component.Find("[data-import-comparison]").QuerySelectorAll("[aria-invalid='true']").Length).IsEqualTo(0);
        await Assert.That(component.Markup).DoesNotContain("obsolete-private-name");
        await Assert.That(component.Markup).DoesNotContain("synthetic-private-value");
        await Assert.That(component.Markup).DoesNotContain("synthetic-unknown-value");
        await Assert.That(context.JSInterop.Invocations.Any(call => call.Arguments.Any(argument => argument is byte[]))).IsFalse();
    }

    [Test]
    public async Task RepeatedAndMapFindingsExplainOnlySchemaWhileRetainingDirtyWorkspaceIdentity()
    {
        Definition definition = Definition(configuration: """
            {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
              "rows":{"type":"array","title":"Rows","x-configurator":{"sensitivity":"public","detail":"basic"},
                "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                  "name":{"type":"string","title":"Name","x-configurator":{"sensitivity":"public"}},
                  "port":{"type":"integer","title":"Port","x-configurator":{"sensitivity":"public"}}}}},
              "settings":{"type":"object","title":"Settings","x-configurator":{"sensitivity":"public","detail":"basic"},
                "additionalProperties":{"type":"string","x-configurator":{"sensitivity":"public"}}}}}
            """, projection: """
            {"op":"object","members":{"rows":{"op":"copy","reference":{"scope":"root","path":"/rows"}},
             "settings":{"op":"copy","reference":{"scope":"root","path":"/settings"}}}}
            """, "schema.object", "schema.array", "schema.string", "schema.integer", "schema.map", "projection.object", "projection.copy");
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponent<ConfigurationImportReview>().Instance.Form;
        using var rows = JsonDocument.Parse("""[{"name":"workspace-B","port":2},{"name":"workspace-A","port":1}]""");
        using var map = JsonDocument.Parse("""{"current.key":"workspace"}""");
        await component.InvokeAsync(() =>
        {
            form.SetValue(["rows"], rows.RootElement);
            form.SetValue(["settings"], map.RootElement);
            form.EditValue(["rows", "0", "port"], "invalid draft");
            form.SetDiscovery("retained-query");
        }).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        string rowIdentity = form.GetEditorIdentity(["rows", "0", "name"]);
        string mapIdentity = form.GetEditorIdentity(["settings", "current.key"]);
        string before = form.Snapshot().Values["rows"].GetRawText();
        using var input = new MemoryStream("""{"rows":[{"name":42,"port":1}],"settings":{"imported-private-name":false}}"""u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(input)).ConfigureAwait(continueOnCapturedContext: true);
        int javascriptCalls = context.JSInterop.Invocations.Count;
        await component.Find("[data-import-schema='rows']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-import-schema='settings']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#import-schema-explanation").TextContent).DoesNotContain("imported-private-name");
        await Assert.That(form.GetEditorIdentity(["rows", "0", "name"])).IsEqualTo(rowIdentity);
        await Assert.That(form.GetEditorIdentity(["settings", "current.key"])).IsEqualTo(mapIdentity);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["rows"].GetRawText()).IsEqualTo(before);
        await Assert.That(form.HasInputErrors).IsTrue();
        await Assert.That(form.DiscoveryQuery).IsEqualTo("retained-query");
        await Assert.That(context.JSInterop.Invocations.Count).IsEqualTo(javascriptCalls);
        await Assert.That(component.Find("[data-import-comparison]").TextContent).DoesNotContain("imported-private-name");
        await Assert.That(component.Find("[data-import-comparison]").TextContent).DoesNotContain("workspace-B");
    }

    [Test]
    public async Task ThreeThousandFindingsRemainReachableThroughBoundedRenderingPages()
    {
        Definition definition = Definition(configuration: """
            {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
              "items":{"type":"array","title":"Items","x-configurator":{"sensitivity":"public","detail":"basic"},
                "items":{"type":"string","maxLength":1,"x-configurator":{"sensitivity":"public"}}}}}
            """, projection: """{"op":"object","members":{"items":{"op":"copy","reference":{"scope":"root","path":"/items"}}}}""",
            "schema.object", "schema.array", "schema.string", "schema.bounds", "projection.object", "projection.copy");
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        string input = new JsonObject
        {
            ["items"] = new JsonArray(Enumerable.Range(start: 0, count: 3000)
            .Select(_ => (JsonNode?)JsonValue.Create("xx")).ToArray())
        }.ToJsonString();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(input));
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        var report = component.FindComponent<ConfigurationImportReview>().Instance.Form.ImportComparison!;
        await Assert.That(report.InventoryComplete).IsTrue();
        await Assert.That(report.TotalFindingCount).IsEqualTo(3000);
        int rendered = 0;
        for (int page = 1; page <= 60; page++)
        {
            await Assert.That(component.Find("[data-import-page]").GetAttribute("data-import-page")).IsEqualTo(page.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await Assert.That(component.FindAll("[data-import-finding]").Count).IsEqualTo(50);
            rendered += component.FindAll("[data-import-finding]").Count;
            if (page < 60)
                await component.Find("[data-action='import-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        }
        await Assert.That(rendered).IsEqualTo(3000);
        await Assert.That(component.Find("[data-action='import-next']").HasAttribute("disabled")).IsTrue();
        await Assert.That(ReferenceEquals(objA: component.FindComponent<ConfigurationImportReview>().Instance.Form.ImportComparison, objB: report)).IsTrue();
    }

    [Test]
    public async Task ActualFileHandlerChecksConsentBeforeOpeningAndRetiresDisposalFailure()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        using var stream = new CapturingStream("""{"mode":"single","hostname":"file.test","credential":"synthetic-disposal-secret"}"""u8.ToArray())
        {
            FailDisposal = true
        };
        var file = new LocalFile(stream);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.FindComponents<InputFile>().Single(input => input.Instance.AdditionalAttributes?["id"] as string == "artifact-import").Instance.OnChange
            .InvokeAsync(new InputFileChangeEventArgs([file]))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(file.Opened).IsFalse();
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.FindComponents<InputFile>().Single(input => input.Instance.AdditionalAttributes?["id"] as string == "artifact-import").Instance.OnChange
            .InvokeAsync(new InputFileChangeEventArgs([file]))).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponent<ConfigurationImportReview>().Instance.Form;
        await Assert.That(file.Opened).IsTrue();
        await Assert.That(stream.Disposed).IsTrue();
        await Assert.That(stream.Captured.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("import-read-failed");
        await Assert.That(component.Markup).DoesNotContain("synthetic-disposal-secret");
    }

    [Test]
    public async Task DeniedImportNeverAcquiresTheStreamOrPublishesItsValues()
    {
        var context = BrowserFixture.Context();
        await using var lifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        using var stream = new CapturingStream("""{"credential":"synthetic-denied-credential"}"""u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(stream.Captured.IsEmpty).IsTrue();
        await Assert.That(component.FindComponent<ConfigurationField>().Instance.Form.ImportComparison).IsNull();
        await Assert.That(component.Markup).DoesNotContain("synthetic-denied-credential");
    }

    [Test]
    public async Task AcquisitionStopsAtOneMiBPlusSentinelAndClearsItsOwnedBuffer()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        using var stream = new CapturingStream(Enumerable.Repeat((byte)'x', 1024 * 1024 + 2).ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(stream.Position).IsEqualTo(1024 * 1024 + 1);
        await Assert.That(stream.Captured.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("import-too-large");
        await Assert.That(component.FindComponent<ConfigurationImportReview>().Instance.Form.ImportComparison).IsNull();
    }

    [Test]
    public async Task ReturningImportEntryAndComparisonReviewSeparateInspectionFromDeliberateAdoption()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await Assert.That(component.FindAll("[data-import-panel]")).IsEmpty();

        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-import-panel]")).Count().IsEqualTo(1);
        await Assert.That(component.Find("[data-workspace-consent-chip]").GetAttribute("data-consent-active")).IsEqualTo("false");

        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        using var stream = new MemoryStream("""{"mode":"single","hostname":"adopted.test","credential":"synthetic-adopted-secret"}"""u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);

        var review = component.Find("[data-import-comparison]");
        await Assert.That(review.QuerySelector("[data-import-stage='comparison']")).IsNotNull();
        await Assert.That(review.QuerySelector("[data-import-stage='adoption']")).IsNotNull();
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);

        await component.Find("[data-action='adopt-import-comparison']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("adopted.test");
    }

    private static Definition Definition(string configuration, string projection, params string[] capabilities)
    {
        JsonObject source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse(configuration);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse(projection);
        source.Remove("presentation");
        BrowserFixture.SetCapabilities(source, capabilities);
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }

    private sealed class CapturingStream(byte[] bytes) : MemoryStream(bytes)
    {
        internal Memory<byte> Captured { get; private set; }
        internal bool FailDisposal { get; init; }
        internal bool Disposed { get; private set; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Captured.IsEmpty) Captured = buffer;
            return base.ReadAsync(buffer, cancellationToken);
        }
        public override async ValueTask DisposeAsync()
        {
            Disposed = true;
            await base.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (FailDisposal) throw new IOException("synthetic-disposal-secret");
        }
    }

    private sealed class LocalFile(CapturingStream stream) : IBrowserFile
    {
        internal bool Opened { get; private set; }
        public string Name => "synthetic-private-file-name.json";
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => stream.Length;
        public string ContentType => "application/json";
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
        {
            Opened = true;
            return stream;
        }
    }
}
