namespace Configurator.Presentation.Tests;

using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

internal sealed class DefinitionWorkspaceChangeTests
{
    [Test]
    public async Task AdmittedProfileStartsCleanAndUndoReturnsToItsBaseline()
    {
        Definition packed = Definition();
        using var form = new DefinitionFormModel(packed.Preparation);
        await AdoptProfile(packed, form).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.HasWorkspaceChanges).IsFalse();
        await Assert.That(form.Projection.HasChanges).IsFalse();
        await Assert.That(form.Projection.ChangedSectionIds.Count).IsEqualTo(0);

        form.EditValue(["name"], "new-public-name");
        await Assert.That(form.HasWorkspaceChanges).IsTrue();
        await Assert.That(form.Projection.ChangedSectionIds.ToArray()).IsEquivalentTo(["identity"]);
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.ReadValue(["name"])?.GetString()).IsEqualTo("admitted-name");
        await Assert.That(form.HasWorkspaceChanges).IsFalse();
        await Assert.That(form.Redo()).IsTrue();
        await Assert.That(form.HasWorkspaceChanges).IsTrue();
    }

    [Test]
    public async Task CompareDoesNotRebaseAndUndoingFillKeepsEarlierChanges()
    {
        Definition packed = Definition();
        using var form = new DefinitionFormModel(packed.Preparation);
        await AdoptProfile(packed, form).ConfigureAwait(continueOnCapturedContext: true);
        form.EditValue(["name"], "earlier-edit");
        long editedRevision = form.InputRevision;

        DefinitionImportComparisonResult compared = await form.CompareAsync("config",
            _ => Task.FromResult<ReadOnlyMemory<byte>>("""{"port":8080}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(compared.Succeeded).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(editedRevision);
        await Assert.That(form.HasWorkspaceChanges).IsTrue();

        await Assert.That(form.AdoptImportComparison().Succeeded).IsTrue();
        await Assert.That(form.Projection.ChangedSectionIds.ToArray()).IsEquivalentTo(["identity", "network"]);
        await Assert.That(form.ReadValue(["port"])?.GetInt32()).IsEqualTo(8080);
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.ReadValue(["port"])).IsNull();
        await Assert.That(form.ReadValue(["name"])?.GetString()).IsEqualTo("earlier-edit");
        await Assert.That(form.HasWorkspaceChanges).IsTrue();
        await Assert.That(form.Projection.ChangedSectionIds.ToArray()).IsEquivalentTo(["identity"]);
    }

    [Test]
    public async Task FailedAndStaleComparisonsPreserveTheAdoptedBaselineAndLocalEdit()
    {
        Definition packed = Definition();
        using var form = new DefinitionFormModel(packed.Preparation);
        await AdoptProfile(packed, form).ConfigureAwait(continueOnCapturedContext: true);
        form.EditValue(["name"], "local-edit");
        long editedRevision = form.InputRevision;

        DefinitionImportComparisonResult failed = await form.CompareAsync("config",
            _ => Task.FromResult<ReadOnlyMemory<byte>>("{"u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(failed.Succeeded).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(editedRevision);
        await Assert.That(form.Projection.ChangedSectionIds.ToArray()).IsEquivalentTo(["identity"]);

        var heldRead = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportComparisonResult> pending = form.CompareAsync("config", _ => heldRead.Task);
        await Assert.That(form.SetValue(["port"], JsonSerializer.SerializeToElement(8443))).IsTrue();
        long winningRevision = form.InputRevision;
        heldRead.SetResult("""{"name":"late-source","port":8080}"""u8.ToArray());

        await Assert.That((await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo("import-stale");
        await Assert.That(form.InputRevision).IsEqualTo(winningRevision);
        await Assert.That(form.ReadValue(["name"])?.GetString()).IsEqualTo("local-edit");
        await Assert.That(form.ReadValue(["port"])?.GetInt32()).IsEqualTo(8443);
        await Assert.That(form.Projection.ChangedSectionIds.ToArray()).IsEquivalentTo(["identity", "network"]);
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.Projection.ChangedSectionIds.ToArray()).IsEquivalentTo(["identity"]);
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.ReadValue(["name"])?.GetString()).IsEqualTo("admitted-name");
        await Assert.That(form.HasWorkspaceChanges).IsFalse();
    }

    [Test]
    public async Task InvalidDraftAndOmissionCountUntilUndone()
    {
        Definition packed = Definition();
        using var form = new DefinitionFormModel(packed.Preparation);
        await AdoptProfile(packed, form).ConfigureAwait(continueOnCapturedContext: true);
        form.EditValue(["port"], "invalid-number");
        await Assert.That(form.HasWorkspaceChanges).IsTrue();
        await Assert.That(form.Projection.ChangedSectionIds.ToArray()).IsEquivalentTo(["network"]);
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.HasWorkspaceChanges).IsFalse();

        await Assert.That(form.SetValue(["name"], null)).IsTrue();
        await Assert.That(form.HasWorkspaceChanges).IsTrue();
        await Assert.That(form.Undo()).IsTrue();
        await Assert.That(form.HasWorkspaceChanges).IsFalse();
    }

    [Test]
    public async Task PrivateRetirementDoesNotRebaseOrDiscardPublicBaseline()
    {
        Definition packed = Definition();
        using var form = new DefinitionFormModel(packed.Preparation);
        await AdoptProfile(packed, form).ConfigureAwait(continueOnCapturedContext: true);
        form.EditValue(["password"], "synthetic-private-draft");

        await Assert.That(form.Projection.HasChanges).IsTrue();
        form.ClearPrivateState();

        await Assert.That(form.ReadValue(["password"])).IsNull();
        await Assert.That(form.Projection.HasChanges).IsFalse();
        form.EditValue(["name"], "other-name");
        await Assert.That(form.Projection.HasChanges).IsTrue();
        form.Dispose();
        await Assert.That(() => _ = form.Projection).Throws<ObjectDisposedException>();
    }

    private static async Task AdoptProfile(Definition packed, DefinitionFormModel form)
    {
        byte[] bytes = ProfilePayloadCodec.Serialize(packed,
            new AnswerSnapshot(0, new Dictionary<string, JsonElement>
            {
                ["name"] = JsonSerializer.SerializeToElement("admitted-name")
            }),
            ProfileProtectionMode.ImportUpgradeOnly,
            profileId: Guid.Parse("8aa6ab83-1c62-49b9-a209-0b7eb94b734f"),
            snapshotId: Guid.Parse("56d78672-2cac-489c-8b3d-ea2187b21faf"), definitionSource: "fixture", environmentContext: "fixture");
        try
        {
            await Assert.That(await new DefinitionProfileActions(packed, form).OpenAsync(_ => Task.FromResult(ProfilePayloadCodec.Admit(bytes))).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static Definition Definition() => DefinitionSourceCodec.ParseJson("""
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"5fdd3967-3826-4489-a15e-345f59485ca0","revision":1},
         "project":{"id":"workspace-changes","name":"Workspace changes"},
         "applicationVersions":["1"],
         "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
           "properties":{
             "name":{"type":"string","x-configurator":{"sensitivity":"public"}},
             "port":{"type":"integer","x-configurator":{"sensitivity":"public"}},
             "password":{"type":"string","writeOnly":true}}},
         "presentation":{"defaultJourney":"main","navigation":"sections","sections":[
           {"id":"identity","title":"Identity","pointers":["/name"]},
           {"id":"network","title":"Network","pointers":["/port","/password"]}],
           "journeys":[{"id":"main","title":"Main","sections":["identity","network"]}]},
         "outputs":{"config.json":{"id":"config","format":"json",
           "projection":{"op":"object","members":{
             "name":{"op":"copy","reference":{"scope":"root","path":"/name"}},
             "port":{"op":"copy","reference":{"scope":"root","path":"/port"}}}}}}}
        """u8.ToArray());
}
