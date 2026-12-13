namespace Configurator.Terminal.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal sealed partial class TerminalOfflineWorkflowTests
{
    [Test]
    [Arguments("config", """{"name":"sample","token":"privateValue"}""")]
    [Arguments("environment", "NAME=sample\nTOKEN=privateValue\n")]
    [Arguments("yaml", "\"name\": \"sample\"\n\"token\": \"privateValue\"\n")]
    [Arguments("legal", "Operator: privateValue")]
    [Arguments("identity", """{"legalName":"privateValue"}""")]
    public async Task EveryDeclaredArtifactUsesProtectedCreateOnlyOutput(string id, string expected)
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-terminal-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            using var form = TerminalDefinitionFixture.Form();
            using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), directory);
            if (id != operation.ArtifactId)
            {
                operation.ToggleCurrentArtifact();
                operation.ArtifactId = id;
                operation.ToggleCurrentArtifact();
            }
            using var session = new PresentationSession(new StrongReferenceMessenger());
            WorkspaceId.TryCreate("definition", out var workspaceId);
            using var workspace = session.CreateWorkspace(workspaceId, operation);
            workspace.Activate();
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            await Assert.That(operation.Preparation!.ToString()).DoesNotContain("privateValue");
            await workspace.ExecuteAsync(Guid.NewGuid()).ConfigureAwait(continueOnCapturedContext: true);
            var result = (ProtectedArtifactPublicationReceipt)workspace.Result!;
            await Assert.That(result.Outcomes[0].Result?.Succeeded).IsEqualTo(expected: true);
            string path = Path.Combine(path1: directory, path2: form.Definition.Artifacts.Single(item => item.Id == id).FileName);
            await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(expected);
            await Assert.That(File.GetUnixFileMode(path)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            await Assert.That(operation.IsPrepared).IsFalse();
            await Assert.That(workspace.Output).IsEmpty();
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            var repeated = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(((ProtectedArtifactPublicationReceipt)repeated.CoreResult).Outcomes[0].Result?.Status)
                .IsEqualTo(ProtectedArtifactStatus.TargetExists);
            await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(expected);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task AnswerAndSelectionChangesInvalidatePreparationWhileInspectionPreservesIt()
    {
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), Path.GetTempPath());
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        form.GetFieldEditor("name").Input.Text = "changed";
        await Assert.That(operation.IsPrepared).IsFalse();
        var result = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(((ProtectedArtifactPublicationReceipt)result.CoreResult).Outcomes[0].Result?.Status)
            .IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        operation.ArtifactId = "legal";
        await Assert.That(operation.IsPrepared).IsTrue();
        await Assert.That(form.Definition.Artifacts.Single(item => item.Id == operation.ArtifactId).FileName)
            .IsEqualTo("legal.md");
        operation.ToggleCurrentArtifact();
        await Assert.That(operation.IsPrepared).IsFalse();
    }

    [Test]
    public async Task ActiveRequiredAndMalformedTypedInputsBlockPreparation()
    {
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), Path.GetTempPath());
        form.GetFieldEditor("count").Input.Text = "not an integer";
        await Assert.That((await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(TerminalPreparationCode.Invalid);
        form.GetFieldEditor("count").Input.Text = "2";
        form.GetFieldEditor("mode").Input.Text = "external";
        await Assert.That((await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(TerminalPreparationCode.Invalid);
        form.GetFieldEditor("endpoint").Input.Text = "example.test";
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
    }

    [Test]
    [Arguments("enabled", "false", JsonValueKind.False)]
    [Arguments("count", "27", JsonValueKind.Number)]
    [Arguments("ratio", "2.75", JsonValueKind.Number)]
    [Arguments("mode", "external", JsonValueKind.String)]
    public async Task ScalarFieldsRetainDeclaredTypes(string id, string text, JsonValueKind kind)
    {
        using var form = TerminalDefinitionFixture.Form();
        DefinitionFieldId fieldId = DefinitionFieldId.Parse(id);
        var slot = new TerminalFieldEditor(form).Slots.Single(item => item.Input.Definition.Id == fieldId);
        await Assert.That(TerminalFieldEditor.Write(slot, text)).IsTrue();
        await Assert.That(form.Snapshot().Values[id].ValueKind).IsEqualTo(kind);
        await Assert.That(TerminalFieldEditor.Read(slot)).IsEqualTo(text);
    }

    [Test]
    public async Task NestedObjectLeavesAndListItemsAreEditedWithoutRawJson()
    {
        using var form = TerminalDefinitionFixture.Form();
        form.SetAllSectionsExpanded(expanded: true);
        form.SupplyObject(["profile"]);
        var slots = new TerminalFieldEditor(form).Slots;
        var display = slots.Single(item => item.Title == "Display");
        var password = slots.Single(item => item.Title == "Password");
        var tags = slots.Single(item => item.Title == "Tags");
        await Assert.That(display.RequiresMasking).IsFalse();
        await Assert.That(password.RequiresMasking).IsTrue();
        await Assert.That(TerminalFieldEditor.Write(display, "Operator")).IsTrue();
        await Assert.That(TerminalFieldEditor.Write(password, "opaque")).IsTrue();
        await Assert.That(TerminalFieldEditor.Write(tags, "first", 0)).IsTrue();
        await Assert.That(TerminalFieldEditor.Write(tags, "second", 1)).IsTrue();
        var values = form.Snapshot().Values;
        await Assert.That(values["profile"].GetProperty("display").GetString()).IsEqualTo("Operator");
        await Assert.That(values["profile"].GetProperty("password").GetString()).IsEqualTo("opaque");
        await Assert.That(values["tags"].GetArrayLength()).IsEqualTo(2);
        TerminalFieldEditor.Remove(tags, 0);
        await Assert.That(TerminalFieldEditor.Read(tags)).IsEqualTo("second");
    }

    [Test]
    [NotInParallel]
    public async Task AuthoredExperiencesAndDisclosurePreserveAnswersAndPreparation()
    {
        using var form = ExperienceForm();
        using var harness = new ExperienceHarness(form);
        await Assert.That(harness.Operation.AdoptPreparation(await harness.Operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        var preparation = harness.Operation.Preparation;
        long revision = form.InputRevision;
        int answerChanges = 0;
        form.InputChanged += (_, _) => answerChanges++;
        await Assert.That(form.SelectedExperienceId).IsEqualTo("guided");
        await Assert.That(form.IsEditorVisible(["advanced"])).IsFalse();
        await Assert.That(form.IsEditorVisible(["token"])).IsTrue();
        await Assert.That(form.IsEditorVisible(["profile", "password"])).IsFalse();
        await Assert.That(form.IsEditorVisible(["endpoint"])).IsFalse();

        harness.Window.CycleExperience();

        await Assert.That(form.SelectedExperienceId).IsEqualTo("complete");
        // Journeys select layout; optional detail is an explicit view action.
        harness.Window.ToggleOptionalEditors();
        await Assert.That(harness.Window.SubViews.OfType<global::Terminal.Gui.Views.Button>()
            .Any(button => button.Text == "All settings")).IsTrue();
        await Assert.That(form.IsEditorVisible(["advanced"])).IsTrue();
        await Assert.That(form.IsEditorVisible(["profile", "password"])).IsTrue();
        await Assert.That(new TerminalFieldEditor(form).Slots
            .Single(slot => slot.Input.Definition.Id == DefinitionFieldId.Parse("token")).RequiresMasking).IsTrue();
        harness.Window.CycleExperience();
        await Assert.That(form.SelectedExperienceId).IsEqualTo("guided");
        harness.Window.ToggleOptionalEditors();
        await Assert.That(form.OptionalEditorsExpanded).IsTrue();
        await Assert.That(form.IsEditorVisible(["advanced"])).IsTrue();
        harness.Window.ToggleOptionalEditors();
        await Assert.That(form.OptionalEditorsExpanded).IsFalse();
        await Assert.That(form.IsEditorVisible(["advanced"])).IsFalse();
        await Assert.That(form.SelectExperience("unknown")).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(answerChanges).IsEqualTo(0);
        await Assert.That(form.Snapshot().Values["name"].GetString()).IsEqualTo("sample");
        await Assert.That(form.Snapshot().Values["token"].GetString()).IsEqualTo("privateValue");
        await Assert.That(harness.Operation.IsPrepared).IsTrue();
        await Assert.That(ReferenceEquals(objA: harness.Operation.Preparation, objB: preparation)).IsTrue();
        await Assert.That(harness.Window.PublicInput.Text).DoesNotContain("privateValue");
        await Assert.That(harness.Window.StatusText).DoesNotContain("privateValue");

        form.GetFieldEditor("mode").Input.Text = "external";
        await Assert.That(form.IsEditorVisible(["endpoint"])).IsTrue();
        await Assert.That(harness.Operation.IsPrepared).IsFalse();
        form.EditValue(["token"], null);
        await Assert.That(form.IsEditorVisible(["token"])).IsTrue();
        await Assert.That((await harness.Operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(TerminalPreparationCode.Invalid);
    }

    [Test]
    [NotInParallel]
    public async Task UnauthoredDefinitionHasOneNeutralExperienceWithoutChangingAnswers()
    {
        JsonObject source = JsonNode.Parse(TerminalDefinitionFixture.Json)!.AsObject();
        source.Remove("presentation");
        using var form = new DefinitionFormModel(DefinitionCodec.ParseJson(
            Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.EditValue(["name"], "sample");
        form.EditValue(["token"], "privateValue");
        using var harness = new ExperienceHarness(form);
        long revision = form.InputRevision;
        await Assert.That(form.Experiences.Count).IsEqualTo(1);
        await Assert.That(form.Experiences.Single().Id).IsEqualTo("configure");
        await Assert.That(form.Experiences.Single().Title).IsEqualTo("Configure");

        harness.Window.CycleExperience();

        await Assert.That(form.SelectedExperienceId).IsEqualTo("configure");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["token"].GetString()).IsEqualTo("privateValue");
    }

    [Test]
    [NotInParallel]
    public async Task ValidationDisplaysLiteralNestedDiagnosticSegmentsWithoutPrivateAnswers()
    {
        JsonObject source = JsonNode.Parse(TerminalDefinitionFixture.Json)!.AsObject();
        source["configuration"]!["properties"]!["literal.root.field"] = JsonNode.Parse("""
            {"title":"Literal root","type":"object","additionalProperties":false,
             "x-configurator":{"sensitivity":"public","detail":"basic"},"required":["child.with.dot"],
             "properties":{"child.with.dot":{"title":"Child","type":"string",
               "x-configurator":{"sensitivity":"public","detail":"basic"}}}}
            """);
        using var form = new DefinitionFormModel(DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.EditValue(["name"], "sample");
        form.EditValue(["token"], "privateValue");
        form.SupplyObject(["literal.root.field"]);
        using var harness = new ExperienceHarness(form);

        harness.Window.Validate();

        await Assert.That(harness.Window.StatusText)
            .Contains("""["literal.root.field","child.with.dot"]""");
        await Assert.That(harness.Window.StatusText).DoesNotContain("privateValue");
    }

    [Test]
    public async Task DefinitionLoadAndRegistrySelectionHaveNoImplicitTarget()
    {
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-registry-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(path1: directory, path2: "neutral.json");
            await File.WriteAllTextAsync(path: path, contents: TerminalDefinitionFixture.Json).ConfigureAwait(continueOnCapturedContext: true);
            var selected = await new TerminalDefinitionSelection(path).LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(selected.ApplicationId).IsEqualTo("neutral.service");
            var registry = await new TerminalDefinitionSelection(directory, selected.FamilyId, "1.0").LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(registry.Digest).IsEqualTo(selected.Digest);
            await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: "revision.json"),
                contents: TerminalDefinitionFixture.Json.Replace(oldValue: "\"revision\":1", newValue: "\"revision\":2", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(async () => await new TerminalDefinitionSelection(directory, selected.FamilyId).LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true))
                .Throws<DefinitionException>();
            await Assert.That((await new TerminalDefinitionSelection(directory, selected.FamilyId, "1.0").LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true)).Revision)
                .IsEqualTo(2);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task UnavailableProtectedWriterFailsClosedForGenericArtifacts()
    {
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new UnavailableWriter(), Path.GetTempPath());
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        await Assert.That(operation.ProtectedOutputAvailable).IsFalse();
        var outcome = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(((ProtectedArtifactPublicationReceipt)outcome.CoreResult).Outcomes[0].Result?.Status)
            .IsEqualTo(ProtectedArtifactStatus.UnsupportedPlatform);
        await Assert.That(operation.IsPrepared).IsFalse();
    }

    [Test]
    public async Task CompactLocalSourceSelectsExplicitIdentityAndPreparesRestrictedOutput()
    {
        string directory = Directory.CreateTempSubdirectory("configurator-terminal-authoring-").FullName;
        try
        {
            string path = Path.Combine(path1: directory, path2: "source.json");
            await File.WriteAllTextAsync(path: path, contents: """
                {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
                 "identity":{"familyId":"f93a6b9f-c210-47a9-b90b-434954040282","revision":1},
                 "project":{"id":"local.service","name":"Local Service"},"applicationVersions":["1.0"],
                 "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
                   "properties":{"HOST":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":"example.test"}}}},
                 "outputs":{"settings.json":{"format":"json"}}}
                """).ConfigureAwait(continueOnCapturedContext: true);
            var definition = await new TerminalDefinitionSelection(path).LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(definition.ApplicationId).IsEqualTo("local.service");
            await Assert.That(definition.EntryPoints[0]).IsEqualTo("setup");
            await Assert.That(definition.Preparation.Locales[0]).IsEqualTo("en");
            var selected = await new TerminalDefinitionSelection(directory, definition.FamilyId, "1.0").LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(selected.Digest).IsEqualTo(definition.Digest);
            string yamlPath = Path.Combine(path1: directory, path2: "source.yaml");
            await File.WriteAllTextAsync(path: yamlPath, contents: """
                $schema: urn:islamu:configurator:authoring:v0.0.1
                identity:
                  familyId: f93a6b9f-c210-47a9-b90b-434954040282
                  revision: 1
                project:
                  id: local.service
                  name: Local Service
                applicationVersions: ["1.0"]
                configuration:
                  type: object
                  additionalProperties: false
                  x-configurator:
                    sensitivity: public
                  properties:
                    HOST:
                      type: string
                      x-configurator:
                        sensitivity: public
                        initialValue: example.test
                outputs:
                  settings.json:
                    format: json
                """).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That((await new TerminalDefinitionSelection(yamlPath).LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true)).Digest)
                .IsEqualTo(definition.Digest);
            await File.AppendAllTextAsync(path: yamlPath, contents: "\nschemaVersion: \"0.0.1\"\n").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(async () => await new TerminalDefinitionSelection(directory, definition.FamilyId, "1.0")
                .LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true)).Throws<DefinitionException>();
            using var form = new DefinitionFormModel(definition.Preparation);
            using var artifact = Configurator.Core.Artifacts.DefinitionArtifactComposer.Compose(
                definition.Preparation, definition.Preparation.Artifacts[0].Id, form.Snapshot()).Artifact;
            await Assert.That(artifact).IsNotNull();
            await Assert.That(System.Text.Encoding.UTF8.GetString(artifact!.Bytes.Span)).IsEqualTo("""{"HOST":"example.test"}""");
            await Assert.That(artifact!.Sensitivity).IsEqualTo(Configurator.Core.ArtifactSensitivity.Restricted);
            using var operation = new TerminalArtifactOperation(form, new UnavailableWriter(), directory);
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            await Assert.That(operation.ProtectedOutputAvailable).IsFalse();
            var outcome = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(((ProtectedArtifactPublicationReceipt)outcome.CoreResult).Outcomes[0].Result?.Status)
                .IsEqualTo(ProtectedArtifactStatus.UnsupportedPlatform);
            await Assert.That(Directory.GetFiles(directory)).Count().IsEqualTo(2);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static DefinitionFormModel ExperienceForm()
    {
        JsonObject source = JsonNode.Parse(TerminalDefinitionFixture.Json)!.AsObject();
        source["presentation"] = JsonNode.Parse("""
            {"defaultJourney":"guided","navigation":"sections","sections":[
               {"id":"settings","title":"Settings","pointers":["/name","/token","/enabled","/count","/ratio",
                 "/mode","/endpoint","/tags","/profile","/advanced"]}],
             "journeys":[
               {"id":"guided","title":"Get started","sections":["settings"]},
               {"id":"complete","title":"All settings","sections":["settings"]}]}
            """);
        var form = new DefinitionFormModel(DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.EditValue(["name"], "sample");
        form.EditValue(["token"], "privateValue");
        form.SupplyObject(["profile"]);
        // Seeding required answers is edit intent and promotes corrected editors.
        // Start the navigation scenario from the authored disclosure instead.
        form.SelectExperience("complete");
        form.SelectExperience("guided");
        return form;
    }

    private sealed class ExperienceHarness : IDisposable
    {
        private readonly global::Terminal.Gui.App.IApplication _application = global::Terminal.Gui.App.Application.Create();
        private readonly PresentationSession _session = new(new StrongReferenceMessenger());
        private readonly PresentationWorkspace _workspace;
        private readonly TerminalSecretBuffer _secret = new(262144, urlSafeOnly: false);

        internal ExperienceHarness(DefinitionFormModel form, bool initialize = false)
        {
            if (initialize) _application.Init("dotnet");
            Operation = new(form, new ProtectedArtifactWriter(), Path.GetTempPath());
            WorkspaceId.TryCreate("definition", out var id);
            _workspace = _session.CreateWorkspace(id, Operation);
            _workspace.Activate();
            Window = new(_application, _workspace, Operation, _secret, dispatch: callback => callback(),
                cooperativeYield: _ => ValueTask.CompletedTask);
            Window.Frame = new System.Drawing.Rectangle(x: 0, y: 0, width: 100, height: 30);
            Window.ApplyViewportPolicy(Window.Frame.Size);
        }

        internal TerminalArtifactOperation Operation { get; }
        internal TerminalWindow Window { get; }

        public void Dispose()
        {
            Window.Dispose();
            _workspace.Dispose();
            _session.Dispose();
            Operation.Dispose();
            _secret.Dispose();
            _application.Dispose();
        }
    }

    private sealed class UnavailableWriter : IProtectedArtifactWriter
    {
        public bool IsAvailable => false;
        public Task<ProtectedArtifactPreparation> PrepareAsync(Configurator.Core.ArtifactKind kind,
            string targetPath, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("protected-output-unavailable");
    }
}
