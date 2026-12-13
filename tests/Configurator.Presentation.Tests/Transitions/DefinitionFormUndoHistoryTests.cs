namespace Configurator.Presentation.Tests;

using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

internal sealed class DefinitionFormUndoHistoryTests
{
    [Test]
    public async Task NestedEditPublishesOneSettledRevisionAndOneUndoEntry()
    {
        using var form = new DefinitionFormModel(UndoDefinition().Preparation);
        form.AddListItem(["endpoints"]);
        long baseline = form.InputRevision;
        var observations = new List<(long Revision, bool CanUndo)>();
        form.InputChanged += (_, _) =>
        {
            // A second thread must be able to enter the form while the subscriber runs.
            observations.Add(Task.Run(() => (form.Snapshot().InputRevision, form.CanUndo))
                .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
        };

        await Assert.That(form.EditValue(["endpoints", "0"], "https://one.example")).IsTrue();
        await Assert.That(observations.Count).IsEqualTo(1);
        await Assert.That(observations[0]).IsEqualTo((baseline + 1, true));
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.GetListRowIdentities(["endpoints"]).Count).IsEqualTo(1);
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.GetListRowIdentities(["endpoints"])).IsEmpty();
        await Assert.That(form.CanUndo).IsFalse();
    }

    [Test]
    public async Task UndoRedoRestoresValuesOmissionsAndListRowIdentityWithBoundedCapacity()
    {
        using var form = new DefinitionFormModel(UndoDefinition().Preparation);

        await Assert.That(form.CanUndo).IsFalse();
        await Assert.That(form.CanRedo).IsFalse();

        form.EditValue(["appName"], "Event Alpha");
        form.AddListItem(["endpoints"]);
        form.EditValue(["endpoints", "0"], "https://one.example");
        form.AddListItem(["endpoints"]);
        form.EditValue(["endpoints", "1"], "https://two.example");

        long secondRowId = form.GetListRowIdentities(["endpoints"])[1];
        await Assert.That(form.RemoveListItem(["endpoints"], 1)).IsTrue();
        await Assert.That(form.CanUndo).IsTrue();
        await Assert.That(form.LastUndoLabel).IsNotNull();

        await Assert.That(form.Undo()).IsTrue();
        IReadOnlyList<long> restoredIds = form.GetListRowIdentities(["endpoints"]);
        await Assert.That(restoredIds.Count).IsEqualTo(2);
        await Assert.That(restoredIds[1]).IsEqualTo(secondRowId);
        await Assert.That(form.ReadValue(["endpoints", "1"])!.Value.GetString()).IsEqualTo("https://two.example");

        await Assert.That(form.CanRedo).IsTrue();
        await Assert.That(form.Redo()).IsTrue();
        await Assert.That(form.GetListRowIdentities(["endpoints"]).Count).IsEqualTo(1);

        // Enforce 32-entry bounded capacity.
        for (int index = 0; index < 45; index++)
            form.EditValue(["appName"], "Value-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture));

        int undoSteps = 0;
        while (form.Undo()) undoSteps++;
        await Assert.That(undoSteps).IsEqualTo(DefinitionFormUndoHistory.MaxCapacity);
        await Assert.That(DefinitionFormUndoHistory.MaxCapacity).IsEqualTo(32);
    }

    [Test]
    public async Task FullSequenceRetainsItsRowIdentityAcrossBoundedUndo()
    {
        using var form = new DefinitionFormModel(UndoDefinition().Preparation);
        const int count = CompositionLimits.DefaultSequenceEntries;
        JsonElement endpoints = JsonSerializer.SerializeToElement(Enumerable.Repeat("endpoint", count).ToArray());
        await Assert.That(form.SetValue(["endpoints"], endpoints)).IsTrue();
        await Assert.That(form.HasWorkspaceChanges).IsTrue();
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.HasWorkspaceChanges).IsFalse();
        await Assert.That(form.Redo()).IsTrue();

        IReadOnlyList<long> rows = form.GetListRowIdentities(["endpoints"]);
        await Assert.That(rows.Count).IsEqualTo(count);
        long lastRowId = rows[^1];
        string[] lastRowPath = ["endpoints", (count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)];
        for (int i = 0; i < 34; i++)
            form.EditValue(lastRowPath, i % 2 == 0 ? "first-edit" : "second-edit");

        int undoCount = 0;
        while (form.Undo()) undoCount++;
        await Assert.That(undoCount).IsEqualTo(32);
        await Assert.That(form.GetListRowIdentities(["endpoints"])[^1]).IsEqualTo(lastRowId);
        await Assert.That(form.ReadValue(lastRowPath)?.GetString()).IsEqualTo("second-edit");
        await Assert.That(form.HasWorkspaceChanges).IsTrue();
    }

    [Test]
    public async Task DisableSecretEntrySynchronouslyPurgesSecretUndoAndRedoHistory()
    {
        using var form = new DefinitionFormModel(UndoDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);

        form.EditValue(["appName"], "Public One");
        form.EditValue(["apiKey"], "very-secret-token-value-12345678");
        form.EditValue(["appName"], "Public Two");

        // Undo "Public Two" -> Secret step sits on Undo, Public Two sits on Redo; revoke consent while both exist.
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.ReadValue(["apiKey"])).IsNull();

        // Re-apply apiKey then keep another secret-bearing step on Redo as well before revoking.
        form.EditValue(["apiKey"], "super-secret-value-abcdef1234567890");
        form.EditValue(["appName"], "Public Three");

        // Now undo "Public Three", leaving it in Redo; then revoke consent!
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.CanRedo).IsTrue();

        form.SetSecretEntryEnabled(enabled: false);

        await Assert.That(form.ReadValue(["apiKey"])).IsNull();
        // Neither Redo nor Undo may ever resurrect "super-secret-value-abcdef1234567890".
        if (form.CanRedo)
        {
            form.Redo();
            await Assert.That(form.ReadValue(["apiKey"])).IsNull();
        }
        while (form.Undo())
            await Assert.That(form.ReadValue(["apiKey"])).IsNull();

        while (form.Redo())
            await Assert.That(form.ReadValue(["apiKey"])).IsNull();
    }

    [Test]
    public async Task ClearPrivateStateAndDisposePurgeSensitiveAndSecretHistory()
    {
        using var form = new DefinitionFormModel(UndoDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(["appName"], "Public Initial");
        form.EditValue(["apiKey"], "disposal-secret-token-1234567890");
        form.EditValue(["appName"], "Public Final");

        form.ClearPrivateState();
        while (form.Undo())
            await Assert.That(form.ReadValue(["apiKey"])).IsNull();

        form.SetSecretEntryEnabled(enabled: true);
        form.EditValue(["apiKey"], "another-secret-token-0987654321");
        form.Dispose();

        await Assert.That(() => form.Undo()).Throws<ObjectDisposedException>();
    }

    private static Definition UndoDefinition() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes("""
    {
      "schemaVersion": "0.0.1",
      "profile": "bounded-v0.0.1",
      "familyId": "a29150ab-2f25-445f-841e-d088df3a4f02",
      "revision": 1,
      "project": { "id": "undo-test", "publisher": "example", "name": "Undo Test" },
      "applicationVersions": ["1.0.0"],
      "entryPoints": ["setup"],
      "locales": ["en"],
      "configuration": {
        "type": "object",
        "additionalProperties": false,
        "x-configurator": { "sensitivity": "public" },
        "properties": {
          "appName": { "type": "string", "x-configurator": { "sensitivity": "public", "detail": "basic" } },
          "apiKey": {
            "type": "string",
            "minLength": 16,
            "x-configurator": {
              "sensitivity": "secret",
              "detail": "basic",
              "secret": { "kind": "password", "acquisition": "local" }
            }
          },
          "endpoints": {
            "type": "array",
            "x-configurator": { "sensitivity": "public", "detail": "standard" },
            "items": { "type": "string" }
          }
        }
      },
      "artifacts": [
        { "id": "out", "format": "json", "fileName": "out.json", "targetUpdateMode": "create", "restartRequirement": "none", "projection": { "op": "literal", "value": {} } }
      ],
      "requiredCapabilities": ["projection.literal", "schema.array", "schema.bounds", "schema.object", "schema.secret", "schema.string"]
    }
    """));
}
