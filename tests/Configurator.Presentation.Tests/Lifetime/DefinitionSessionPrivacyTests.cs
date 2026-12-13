namespace Configurator.Presentation.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

internal sealed class DefinitionSessionPrivacyTests
{
    [Test]
    public async Task TypedSecretWithoutSensitivityRequiresConsentAndRevocationRemovesIt()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!["properties"]!["settings"]!["properties"]!["password"]!["x-configurator"] =
            JsonNode.Parse("""{"secret":{"kind":"password","acquisition":"local"}}""");
        source["requiredCapabilities"]!.AsArray().Insert(3, "schema.secret");
        using var form = new DefinitionFormModel(DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation,
            DefinitionSessionPrivacy.BrowserNoSecrets);
        string[] path = [form.Fields.Single().Definition.Id.ToString(), "password"];
        await Assert.That(form.CanEdit(path)).IsFalse();
        form.SetSecretEntryEnabled(enabled: true);
        await Assert.That(form.EditValue(path, "synthetic-secret")).IsTrue();
        form.SetSecretEntryEnabled(enabled: false);
        await Assert.That(form.ReadValue(path)).IsNull();
    }

    [Test]
    public async Task ProviderSwitchPreservesInactiveAnswersButExcludesExportsAndRevocationClearsThem()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!["properties"]!["provider"] = JsonNode.Parse("""
            {"type":"string","x-configurator":{"sensitivity":"public","detail":"standard"}}
            """);
        source["configuration"]!["properties"]!["settings"]!["properties"]!["password"]!["x-configurator"]!["applicableWhen"] = JsonNode.Parse("""
            {"op":"equals","reference":{"scope":"root","path":"/provider"},"value":"external"}
            """);
        source["requiredCapabilities"]!.AsArray().Insert(0, "predicate.root");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        using var form = new DefinitionFormModel(definition.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        DefinitionFieldInput provider = form.Fields.Single(field => field.Definition.Name == "provider");
        provider.Text = "external";
        form.Fields.Single(field => field.Definition.Name == "settings").Text =
            """{"name":"safe","password":"synthetic-switch-back-secret"}""";
        var pending = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportResult> import = form.ImportAsync("config", _ => pending.Task);
        provider.Text = "local";
        pending.SetResult("""{"settings":{"name":"late","password":"synthetic-late-secret"}}"""u8.ToArray());
        await Assert.That((await import.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsFalse();
        await Assert.That(form.Snapshot().Values["settings"].GetProperty("password").GetString())
            .IsEqualTo("synthetic-switch-back-secret");
        DefinitionArtifactResult complete = DefinitionArtifactComposer.Compose(definition.Preparation, "config", form.Snapshot());
        using DefinitionArtifact? completeArtifact = complete.Artifact;
        using DefinitionDraftArtifactResult draft = DefinitionDraftArtifactComposer.Compose(definition.Preparation, "config", form.Snapshot());
        await Assert.That(complete.Succeeded).IsTrue();
        await Assert.That(draft.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(complete.Artifact!.Bytes.Span)).IsEqualTo("""{"settings":{"name":"safe"}}""");
        await Assert.That(Encoding.UTF8.GetString(draft.Artifact!.Bytes.Span)).IsEqualTo("""{"settings":{"name":"safe"}}""");
        await Assert.That(draft.Completions).IsEmpty();
        provider.Text = "external";
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/settings/password"), out JsonElement secret)).IsTrue();
        await Assert.That(secret.GetString()).IsEqualTo("synthetic-switch-back-secret");
        provider.Text = "local";
        form.SetSecretEntryEnabled(enabled: false);
        await Assert.That(form.Snapshot().Values["settings"].TryGetProperty("password", out _)).IsFalse();
        await Assert.That(form.Snapshot().Values["settings"].GetProperty("name").GetString()).IsEqualTo("safe");
    }

    [Test]
    public async Task BrowserRejectsNestedSecretButKeepsNonsecretSiblingEditable()
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        form.Fields.Single().Text = """{"name":"safe","password":"synthetic-secret"}""";
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        form.Fields.Single().Text = """{"name":"safe"}""";
        await Assert.That(form.Snapshot().Values["settings"].GetProperty("name").GetString()).IsEqualTo("safe");
    }

    [Test]
    public async Task RejectedContainerDraftsPreserveTheAcceptedAnswerAndRetireTheBudgetDiagnostic()
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        DefinitionFieldInput field = form.Fields.Single();
        const string accepted = """{"name":"accepted"}""";
        field.Text = accepted;
        long revision = form.InputRevision;

        field.Text = new string('x', 65_537);
        await Assert.That(field.InputDiagnosticCode).IsEqualTo("answer-budget-exceeded");
        await Assert.That(field.Text).IsEqualTo(accepted);
        await Assert.That(form.InputRevision).IsEqualTo(revision + 1);

        // A malformed draft has no parsed replacement. Its raw text still requires a consent check.
        field.Text = """{"password":"synthetic-private-draft" """;
        await Assert.That(field.InputDiagnosticCode).IsEqualTo("input-type-invalid");
        await Assert.That(field.Text).IsEqualTo(accepted);
        await Assert.That(form.Snapshot().Values["settings"].GetRawText()).IsEqualTo(accepted);
        await Assert.That(form.InputRevision).IsEqualTo(revision + 2);

        field.Text = """{"name":"corrected"}""";
        await Assert.That(field.InputDiagnosticCode).IsNull();
        await Assert.That(form.Snapshot().Values["settings"].GetProperty("name").GetString()).IsEqualTo("corrected");
        await Assert.That(form.InputRevision).IsEqualTo(revision + 3);
    }

    [Test]
    public async Task RegrantCannotAuthorizeAnImportStartedBeforeRevocation()
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        var read = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportResult> import = form.ImportAsync("config", _ =>
        {
            entered.SetResult();
            return read.Task;
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        form.SetSecretEntryEnabled(enabled: false);
        form.SetSecretEntryEnabled(enabled: true);
        byte[] bytes = """{"settings":{"name":"late","password":"synthetic-retired"}}"""u8.ToArray();
        read.SetResult(bytes);
        DefinitionImportResult result = await import.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(2);
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await Assert.That(bytes.All(value => value == 0)).IsTrue();
        await Assert.That(form.CanUndo).IsFalse();
    }

    [Test]
    public async Task RevocationClearsOnlySecretLeavesAndFencesPendingImport()
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.Fields.Single().Text = """{"name":"safe","password":"synthetic-secret"}""";
        var pending = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportResult> import = form.ImportAsync("config", _ => pending.Task);
        form.SetSecretEntryEnabled(enabled: false);
        pending.SetResult("""{"settings":{"name":"late","password":"late-secret"}}"""u8.ToArray());
        await Assert.That((await import.ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsFalse();
        JsonElement value = form.Snapshot().Values["settings"];
        await Assert.That(value.GetProperty("name").GetString()).IsEqualTo("safe");
        await Assert.That(value.TryGetProperty("password", out _)).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(2);
    }

    [Test]
    public async Task CorrectedAdvancedInputRemainsVisibleUntilDeliberateCollapse()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!["properties"] = JsonNode.Parse("""
        {"f0":{"type":"integer","title":"Advanced number","x-configurator":{"sensitivity":"public","detail":"advanced"}}}
        """);
        source["requiredCapabilities"] = new JsonArray("projection.copy", "projection.object", "schema.integer", "schema.object");
        source["artifacts"]![0]!["projection"]!["members"]!["settings"]!["reference"]!["path"] = "/f0";
        using var form = new DefinitionFormModel(DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.SetAllSectionsExpanded(expanded: true);
        form.Fields.Single().Text = "not-an-integer";
        form.SetAllSectionsExpanded(expanded: false);
        await Assert.That(form.HasInputErrors).IsTrue();
        await Assert.That(form.VisibleFields.Count).IsEqualTo(1);
        form.Fields.Single().Text = "42";
        await Assert.That(form.HasInputErrors).IsFalse();
        await Assert.That(form.VisibleFields.Count).IsEqualTo(1);
        form.SetAllSectionsExpanded(expanded: false);
        await Assert.That(form.VisibleFields.Count).IsEqualTo(0);
    }

    [Test]
    public async Task AggregateBudgetRejectsEditsWithoutBreakingValidationAndCanBeCorrected()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!["properties"] = new JsonObject(Enumerable.Range(start: 0, count: 17).Select(index =>
            new KeyValuePair<string, JsonNode?>($"f{index}", JsonNode.Parse($$"""
            {
                "type":"string",
                "title":"Field {{index}}",
                "x-configurator":{"sensitivity":"public","detail":"standard"}
            }
            """))));
        source["artifacts"]![0]!["projection"]!["members"]!["settings"]!["reference"]!["path"] = "/f0";
        using var form = new DefinitionFormModel(DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation,
            DefinitionSessionPrivacy.BrowserNoSecrets);
        // Sixteen values plus their configuration-tree keys fit the aggregate bound; seventeen do not.
        foreach (DefinitionFieldInput field in form.Fields) field.Text = new string('a', 65_520);
        await Assert.That(form.HasAnswerBudgetError).IsTrue();
        await Assert.That(form.HasInputErrors).IsTrue();
        await Assert.That(form.Fields[^1].HasAnswerBudgetError).IsTrue();
        await Assert.That(form.VisibleFields.Count).IsEqualTo(17);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(16);
        _ = form.Validate();
        form.Fields[15].Text = "corrected";
        form.Fields[16].Text = "corrected";
        await Assert.That(form.HasAnswerBudgetError).IsFalse();
        await Assert.That(form.HasInputErrors).IsFalse();
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(17);
    }

    [Test]
    public async Task DraftPreparationDefersSecretLeavesWhileDefaultCompletePreparationStaysStrict()
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        form.Fields.Single().Text = """{"name":"safe"}""";
        using PresentationOutcome strict = await new DefinitionPresentationOperation(Definition().Preparation, "config", form.Snapshot())
            .ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(((DefinitionPreparationMetadata)strict.CoreResult).Succeeded).IsFalse();
        using PresentationOutcome draft = await new DefinitionPresentationOperation(Definition().Preparation, "config", form.Snapshot(), prepareDraft: true)
            .ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        var metadata = (DefinitionPreparationMetadata)draft.CoreResult;
        await Assert.That(metadata.Succeeded).IsTrue();
        await Assert.That(metadata.IsDraft).IsTrue();
        await Assert.That(metadata.Completions.Count).IsEqualTo(1);
        await Assert.That(metadata.Completions.Single().FieldPath).IsEqualTo("/settings/password");
    }

    [Test]
    public async Task SecretConsentDoesNotExposePrivateValuesInPreparationMetadata()
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.Fields.Single().Text = """{"name":"safe","password":"synthetic-vault-marker-729"}""";
        using PresentationOutcome outcome = await new DefinitionPresentationOperation(Definition().Preparation, "config", form.Snapshot())
            .ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(JsonSerializer.Serialize(outcome.CoreResult)).DoesNotContain("synthetic-vault-marker-729");
    }

    [Test]
    public async Task NoSecretImportRejectsSecretMaterialWithoutEchoAndNativeDefaultRemainsComplete()
    {
        byte[] bytes = """{"settings":{"name":"safe","password":"synthetic-vault-marker-729"}}"""u8.ToArray();
        using var browser = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        bool consumed = false;
        DefinitionImportResult result = await browser.ImportAsync("config", _ =>
        {
            consumed = true;
            return Task.FromResult<ReadOnlyMemory<byte>>(bytes);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo("import-secret-consent-required");
        await Assert.That(consumed).IsFalse();
        await Assert.That(result.ToString()).DoesNotContain("synthetic-vault-marker-729");
        await Assert.That(bytes.AsSpan().SequenceEqual(
            """{"settings":{"name":"safe","password":"synthetic-vault-marker-729"}}"""u8)).IsTrue();
        await Assert.That(browser.InputRevision).IsEqualTo(0);
        using var native = new DefinitionFormModel(Definition().Preparation);
        native.Fields.Single().Text = """{"name":"safe","password":"native-secret"}""";
        await Assert.That(native.Validate().IsReady).IsTrue();
    }

    [Test]
    public async Task ConsentedImportClearsConsumedPrivateBytesAfterRejection()
    {
        byte[] bytes = """{"settings":{"synthetic-obsolete-key":"synthetic-private-value"}}"""u8.ToArray();
        using var browser = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        DefinitionImportResult result = await browser.ImportAsync("config",
            _ => Task.FromResult<ReadOnlyMemory<byte>>(bytes)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(bytes.All(item => item == 0)).IsTrue();
        await Assert.That(result.ToString()).DoesNotContain("synthetic-private");
        await Assert.That(browser.InputRevision).IsEqualTo(0);
    }

    private static Definition Definition() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes("""
    {
      "schemaVersion":"0.0.1","profile":"bounded-v0.0.1","familyId":"eba722b7-f132-444b-8c44-21cece008ca7","revision":1,
      "project":{"id":"example","name":"Example","publisher":"example"},"applicationVersions":["1"],
      "entryPoints":["setup"],"locales":["en"],
      "requiredCapabilities":["projection.copy","projection.object","schema.object","schema.string"],
      "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
        "settings":{"type":"object","additionalProperties":false,"required":["name","password"],"title":"Settings","x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
          "name":{"type":"string","title":"Name","x-configurator":{"sensitivity":"sensitive","detail":"standard"}},
          "password":{"type":"string","title":"Password","x-configurator":{"sensitivity":"secret","detail":"standard"}}}}}},
      "artifacts":[{"id":"config","format":"json","fileName":"config.json","targetUpdateMode":"create","restartRequirement":"process",
        "projection":{"op":"object","members":{"settings":{"op":"copy","reference":{"scope":"root","path":"/settings"}}}}}]
    }
    """));
}
