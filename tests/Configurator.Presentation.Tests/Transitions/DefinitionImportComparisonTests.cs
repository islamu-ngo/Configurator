namespace Configurator.Presentation.Tests;

using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;

internal sealed class DefinitionImportComparisonTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BrowserRequiresRawInputConsentBeforeReadingEvenForPublicDefinitions(bool malformed)
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        int reads = 0;
        DefinitionImportResult result = await form.ImportAsync("config", _ =>
        {
            reads++;
            return Task.FromResult<ReadOnlyMemory<byte>>(malformed
                ? """{"synthetic-obsolete-credential":"synthetic-private-value" """u8.ToArray()
                : """{"name":"imported","synthetic-obsolete-credential":"synthetic-private-value"}"""u8.ToArray());
        }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(reads).IsEqualTo(0);
        await Assert.That(result.Code).IsEqualTo("import-secret-consent-required");
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Answers).IsNull();
        await Assert.That(form.InputRevision).IsEqualTo(0);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(result.ToString()).DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task AutofillCannotEraseAnInvalidDraftEvenWhenRecoveredValueEqualsCommittedValue()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        form.SetValue(["count"], JsonSerializer.SerializeToElement(7));
        form.EditValue(["count"], "synthetic-invalid-draft");
        AnswerSnapshot original = form.Snapshot();
        DefinitionImportResult result = await form.ImportAsync("config",
            _ => Task.FromResult<ReadOnlyMemory<byte>>("""{"count":7}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo("answer-conflict");
        await Assert.That(result.Answers).IsNull();
        await Assert.That(form.InputRevision).IsEqualTo(original.InputRevision);
        await Assert.That(form.ReadDraftText(["count"])).IsEqualTo("synthetic-invalid-draft");
        await Assert.That(form.HasInputError(["count"])).IsTrue();
        await Assert.That(form.Snapshot().Values["count"].GetInt32()).IsEqualTo(7);
    }

    [Test]
    public async Task CompareKeepsDirtyAnswersDraftsOriginsAndRevisionIndependentOfFileAssessment()
    {
        using var empty = new DefinitionFormModel(Definition().Preparation);
        using var dirty = new DefinitionFormModel(Definition().Preparation);
        dirty.SetValue(["name"], JsonSerializer.SerializeToElement("synthetic-workspace-private"));
        dirty.SetValue(["count"], JsonSerializer.SerializeToElement(7));
        dirty.EditValue(["count"], "synthetic-invalid-draft");
        AnswerSnapshot original = dirty.Snapshot();
        DefinitionAnswerOrigin origin = dirty.AnswerOrigin(["count"]);
        DefinitionImportComparisonResult first = await empty.CompareAsync("config", ReadValid).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionImportComparisonResult second = await dirty.CompareAsync("config", ReadValid).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(first.Succeeded).IsTrue();
        await Assert.That(second.Succeeded).IsTrue();
        await Assert.That(second.Report!.Compatibility).IsEqualTo(first.Report!.Compatibility);
        await Assert.That(JsonSerializer.Serialize(second.Report)).IsEqualTo(JsonSerializer.Serialize(first.Report));
        await Assert.That(dirty.InputRevision).IsEqualTo(original.InputRevision);
        await Assert.That(dirty.Snapshot().Values["name"].GetString()).IsEqualTo("synthetic-workspace-private");
        await Assert.That(dirty.Snapshot().Values["count"].GetInt32()).IsEqualTo(7);
        await Assert.That(dirty.ReadDraftText(["count"])).IsEqualTo("synthetic-invalid-draft");
        await Assert.That(dirty.AnswerOrigin(["count"])).IsEqualTo(origin);
        await Assert.That(dirty.AdoptImportComparison().Code).IsEqualTo("answer-conflict");
        await Assert.That(dirty.InputRevision).IsEqualTo(original.InputRevision);
    }

    [Test]
    public async Task ImportAutofillSchemaAndExplainImportSchemaSurfaceDeclaredNestedConflictWithoutPrivateKeys()
    {
        Definition nested = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"51cb4b24-1b7e-48db-9aa8-88f4d416a9f0","revision":1},
             "project":{"id":"nested-conflict","name":"Nested conflict"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "count":{"type":"integer","title":"Count","x-configurator":{"sensitivity":"public"}},
               "options":{"type":"object","title":"Options","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                 "db":{"type":"object","title":"Database","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                   "host":{"type":"string","title":"Database host","x-configurator":{"sensitivity":"public"}}}},
                 "labels":{"type":"object","title":"Labels","additionalProperties":{"type":"string","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}}}}}},
             "outputs":{"config.json":{"id":"config","format":"json",
               "projection":{"op":"object","members":{
                 "count":{"op":"copy","reference":{"scope":"root","path":"/count"}},
                 "options":{"op":"copy","reference":{"scope":"root","path":"/options"}}}}}}}
            """u8.ToArray());

        using var form = new DefinitionFormModel(nested.Preparation);
        form.SetValue(["options", "db", "host"], JsonSerializer.SerializeToElement("existing.example"));

        DefinitionImportComparisonResult compared = await form.CompareAsync(
            "config",
            _ => Task.FromResult<ReadOnlyMemory<byte>>("""{"options":{"db":{"host":"synthetic-canary-secret"}}}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(compared.Succeeded).IsTrue();
        await Assert.That(form.ImportAutofillCode).IsEqualTo("answer-conflict");
        await Assert.That(form.ImportAutofillSchema).IsNotNull();
        await Assert.That(form.ImportAutofillSchema!.FieldId.ToString()).IsEqualTo("options");
        await Assert.That(form.ImportAutofillSchema.RelativePath).IsEquivalentTo(["db", "host"]);

        DefinitionImportSchemaExplanation? explained = form.ExplainImportSchema(form.ImportAutofillSchema);
        await Assert.That(explained).IsNotNull();
        await Assert.That(explained!.Path).IsEquivalentTo(["options", "db", "host"]);

        DefinitionImportResult adopted = form.AdoptImportComparison();
        await Assert.That(adopted.Succeeded).IsFalse();
        await Assert.That(adopted.Schema).IsEqualTo(form.ImportAutofillSchema);

        // Dynamic map segments must stop strictly at the declared container.
        form.ResetValue(["options"]);
        form.SetValue(["options", "labels", "synthetic-private-map-key"], JsonSerializer.SerializeToElement("old"));
        await form.CompareAsync(
            "config",
            _ => Task.FromResult<ReadOnlyMemory<byte>>("""{"options":{"labels":{"synthetic-private-map-key":"synthetic-canary-secret"}}}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ImportAutofillCode).IsEqualTo("answer-conflict");
        await Assert.That(form.ImportAutofillSchema).IsNotNull();
        DefinitionImportSchemaExplanation? mapExplained = form.ExplainImportSchema(form.ImportAutofillSchema);
        await Assert.That(mapExplained).IsNotNull();
        await Assert.That(mapExplained!.Path).IsEquivalentTo(["options", "labels"]);
        await Assert.That(mapExplained.Path).DoesNotContain("synthetic-private-map-key");

        form.ClearImportComparison();
        await Assert.That(form.ImportAutofillSchema).IsNull();

        // Pending invalid draft in CheckAutofillStorage must also populate ImportAutofillSchema.
        form.ResetValue(["options"]);
        form.SetValue(["count"], JsonSerializer.SerializeToElement(4));
        form.EditValue(["count"], "not-an-integer");
        await form.CompareAsync(
            "config",
            _ => Task.FromResult<ReadOnlyMemory<byte>>("""{"count":4}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ImportAutofillCode).IsEqualTo("answer-conflict");
        await Assert.That(form.ImportAutofillSchema).IsNotNull();
        await Assert.That(form.ImportAutofillSchema!.FieldId.ToString()).IsEqualTo("count");
    }

    [Test]
    public async Task BrowserComparisonDeniesAcquisitionWithoutConsent()
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        bool consumed = false;
        DefinitionImportComparisonResult result = await form.CompareAsync("config", _ =>
        {
            consumed = true;
            return ReadValid(CancellationToken.None);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo("import-secret-consent-required");
        await Assert.That(consumed).IsFalse();
        await Assert.That(form.ImportComparison).IsNull();
    }

    [Test]
    [Arguments("revoke")]
    [Arguments("edit")]
    [Arguments("clear")]
    [Arguments("dispose")]
    [Arguments("cancel")]
    public async Task InvalidatingPendingReadPreventsLateComparisonPublicationAndClearsOwnedBytes(string action)
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportComparisonResult> pending = form.CompareAsync("config", _ =>
        {
            entered.SetResult();
            return release.Task;
        }, cancellationToken: cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        switch (action)
        {
            case "revoke": form.SetSecretEntryEnabled(enabled: false); break;
            case "edit": form.SetValue(["name"], JsonSerializer.SerializeToElement("later")); break;
            case "clear": form.ClearImportComparison(); break;
            case "dispose": form.Dispose(); break;
            case "cancel": await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true); break;
        }
        byte[] bytes = """{"count":7}"""u8.ToArray();
        release.SetResult(bytes);
        DefinitionImportComparisonResult result = await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Report).IsNull();
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(bytes.All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task ReplacingComparisonKeepsOnlyLatestProposalAndAdoptsOnceDeliberately()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        var release = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportComparisonResult> older = form.CompareAsync("config", _ =>
        {
            entered.SetResult();
            return release.Task;
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionImportComparisonResult current = await form.CompareAsync("config", ReadValid).ConfigureAwait(continueOnCapturedContext: true);
        release.SetResult("""{"count":9}"""u8.ToArray());
        DefinitionImportComparisonResult stale = await older.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(current.Succeeded).IsTrue();
        await Assert.That(stale.Succeeded).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(0);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        DefinitionImportResult adopted = form.AdoptImportComparison();
        await Assert.That(adopted.Succeeded).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(1);
        await Assert.That(form.Snapshot().Values["count"].GetInt32()).IsEqualTo(7);
        await Assert.That(form.AnswerOrigin(["count"])).IsEqualTo(DefinitionAnswerOrigin.Imported);
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(form.AdoptImportComparison().Succeeded).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(1);
    }

    private static Task<ReadOnlyMemory<byte>> ReadValid(CancellationToken _) =>
        Task.FromResult<ReadOnlyMemory<byte>>("""{"count":7}"""u8.ToArray());

    [Test]
    [Arguments(false, "edit")]
    [Arguments(false, "revoke")]
    [Arguments(false, "clear")]
    [Arguments(false, "dispose")]
    [Arguments(false, "cancel")]
    [Arguments(true, "edit")]
    [Arguments(true, "revoke")]
    [Arguments(true, "clear")]
    [Arguments(true, "dispose")]
    [Arguments(true, "cancel")]
    public async Task CooperativeSuspensionCannotPublishOrAdoptAfterInvalidation(bool adoption, string action)
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        using var cancellation = new CancellationTokenSource();
        if (adoption) await form.CompareAsync("config", ReadValid).ConfigureAwait(continueOnCapturedContext: true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] bytes = """{"count":7}"""u8.ToArray();
        Task pending = adoption
            ? form.AdoptImportComparisonAsync(Yield, cancellation.Token)
            : form.CompareAsync("config", _ => Task.FromResult<ReadOnlyMemory<byte>>(bytes), Yield, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        switch (action)
        {
            case "edit": form.SetValue(["name"], JsonSerializer.SerializeToElement("later")); break;
            case "revoke": form.SetSecretEntryEnabled(enabled: false); break;
            case "clear": form.ClearImportComparison(); break;
            case "dispose": form.Dispose(); break;
            case "cancel": await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true); break;
        }
        release.SetResult();
        if (adoption)
        {
            var result = await ((Task<DefinitionImportResult>)pending).WaitAsync(TimeSpan.FromSeconds(10))
                .ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.Succeeded).IsFalse();
        }
        else
        {
            var result = await ((Task<DefinitionImportComparisonResult>)pending).WaitAsync(TimeSpan.FromSeconds(10))
                .ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.Succeeded).IsFalse();
            await Assert.That(bytes.All(value => value == 0)).IsTrue();
        }
        if (action != "dispose") await Assert.That(form.Snapshot().Values.ContainsKey("count")).IsFalse();
        if (action != "cancel") await Assert.That(form.ImportComparison).IsNull();

        async ValueTask Yield(CancellationToken _)
        {
            entered.TrySetResult();
            await release.Task.ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task ImportedRowsAndMapEntriesExplainOnlySchemaWithoutSelectingCurrentEntities()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        form.SetValue(["rows"], JsonSerializer.SerializeToElement(new[]
        {
            new { count = 2 }, new { count = 1 }
        }));
        form.SetValue(["map"], JsonSerializer.SerializeToElement(
            new Dictionary<string, int> { ["synthetic-current-key"] = 8 }));
        AnswerSnapshot original = form.Snapshot();
        int inputChanges = 0;
        form.InputChanged += (_, _) => inputChanges++;
        DefinitionImportComparisonResult result = await form.CompareAsync("config", _ =>
            Task.FromResult<ReadOnlyMemory<byte>>("""
                {"rows":[{"count":"synthetic-private-value"}],
                 "map":{"synthetic-private-key":"synthetic-private-value"}}
                """u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Report!.Compatibility).IsEqualTo(DefinitionImportCompatibility.ChangesRequired);
        foreach (string field in new[] { "rows", "map" })
        {
            DefinitionImportFinding finding = result.Report.Findings.First(item => item.Schema?.FieldId.ToString() == field);
            DefinitionImportSchemaExplanation? explanation = form.ExplainImportFinding(finding);
            await Assert.That(explanation).IsNotNull();
            await Assert.That(explanation!.Path.SequenceEqual([field])).IsTrue();
        }
        await Assert.That(inputChanges).IsEqualTo(0);
        await Assert.That(form.InputRevision).IsEqualTo(original.InputRevision);
        await Assert.That(form.Snapshot().Values["rows"].GetRawText()).IsEqualTo(original.Values["rows"].GetRawText());
        await Assert.That(form.Snapshot().Values["map"].GetRawText()).IsEqualTo(original.Values["map"].GetRawText());
        await Assert.That(JsonSerializer.Serialize(result)).DoesNotContain("synthetic-private");
        await Assert.That(form.AdoptImportComparison().Succeeded).IsFalse();
    }

    [Test]
    public async Task ComparisonReadFailureIsValueFreeAndRetainsNoProposal()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        DefinitionImportComparisonResult result = await form.CompareAsync("config",
            _ => throw new IOException("synthetic-private-path")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo("import-read-failed");
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(form.InputRevision).IsEqualTo(0);
        await Assert.That(JsonSerializer.Serialize(result)).DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task AutofillRetainsDeclaredAndAdditionalRootEntriesInOwnedStorage()
    {
        Definition definition = DefinitionSourceCodec.ParseJson("""
            {
              "$schema":"urn:islamu:configurator:authoring:v0.0.1",
              "identity":{"familyId":"198d708d-caba-4e48-a00d-b06242151617","revision":1},
              "project":{"id":"root-map","name":"Root map"},
              "applicationVersions":["1"],
              "configuration":{"type":"object","properties":{"anchor":{"type":"string"}},
                "additionalProperties":{"type":"integer"}},
              "outputs":{"config.json":{"id":"config","format":"json",
                "projection":{"op":"copy","reference":{"scope":"root","path":""}}}}
            }
            """u8.ToArray());
        using var form = new DefinitionFormModel(definition.Preparation);
        DefinitionImportComparisonResult compared = await form.CompareAsync("config", _ =>
            Task.FromResult<ReadOnlyMemory<byte>>("""{"anchor":"known","private-entry":1}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(compared.Succeeded).IsTrue();
        await Assert.That(compared.Report!.Compatibility).IsEqualTo(DefinitionImportCompatibility.Compatible);
        await Assert.That(form.CanAdoptImportComparison).IsTrue();
        await Assert.That(form.AdoptImportComparison().Succeeded).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(1);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(2);
        await Assert.That(form.Snapshot().Values["anchor"].GetString()).IsEqualTo("known");
        await Assert.That(form.Snapshot().Values["private-entry"].GetInt32()).IsEqualTo(1);
    }

    [Test]
    public async Task ComparisonRetainsActualPreparedOutputAndWorkspaceGeneration()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        form.SetValue(["count"], JsonSerializer.SerializeToElement(7));
        using var session = new PresentationSession(new WeakReferenceMessenger());
        if (!WorkspaceId.TryCreate("comparison", out WorkspaceId id))
            throw new InvalidOperationException("workspace-id");
        using var workspace = session.CreateWorkspace(id,
            new DefinitionPresentationOperation(form.Definition, "config", form.Snapshot()));
        workspace.Activate();
        form.InputChanged += (_, _) =>
        {
            workspace.Deactivate();
            workspace.Activate();
        };
        await workspace.ExecuteAsync(Guid.NewGuid()).ConfigureAwait(continueOnCapturedContext: true);
        object? prepared = workspace.Result;
        OperationGeneration generation = workspace.Generation;
        await Assert.That(workspace.Output.Span.SequenceEqual("""{"count":7}"""u8)).IsTrue();
        DefinitionImportComparisonResult result = await form.CompareAsync("config", ReadValid).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(ReferenceEquals(objA: workspace.Result, objB: prepared)).IsTrue();
        await Assert.That(workspace.Generation).IsEqualTo(generation);
        await Assert.That(workspace.Output.Span.SequenceEqual("""{"count":7}"""u8)).IsTrue();
    }

    private static Definition Definition() => DefinitionSourceCodec.ParseJson("""
        {
          "$schema":"urn:islamu:configurator:authoring:v0.0.1",
          "identity":{"familyId":"198d708d-caba-4e48-a00d-b06242151617","revision":1},
          "project":{"id":"comparison","name":"Comparison"},
          "applicationVersions":["1"],
          "configuration":{
            "type":"object","additionalProperties":false,
            "properties":{
              "name":{"type":"string","x-configurator":{"sensitivity":"public"}},
              "count":{"type":"integer","x-configurator":{"sensitivity":"public"}},
              "rows":{"type":"array","items":{
                "type":"object","additionalProperties":false,"properties":{"count":{"type":"integer"}}
              }},
              "map":{"type":"object","additionalProperties":{"type":"integer"}}
            }
          },
          "outputs":{
            "config.json":{
              "id":"config","format":"json",
              "projection":{"op":"object","members":{
                "name":{"op":"copy","reference":{"scope":"root","path":"/name"}},
                "count":{"op":"copy","reference":{"scope":"root","path":"/count"}},
                "rows":{"op":"copy","reference":{"scope":"root","path":"/rows"}},
                "map":{"op":"copy","reference":{"scope":"root","path":"/map"}}
              }}
            }
          }
        }
        """u8.ToArray());
}
