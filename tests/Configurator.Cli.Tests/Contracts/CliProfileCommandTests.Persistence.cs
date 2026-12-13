using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Profiles;

namespace Configurator.Cli.Tests;

internal sealed partial class CliProfileCommandTests
{
    [Test]
    public async Task NativeImmutableSaveListRecoveryAndResealUseExactSnapshotsWithoutKeyring()
    {
        string root = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-cli-profile-" + Guid.NewGuid().ToString("N"));
        var io = new CliFixture();
        io.Files["-"] = "synthetic-portable-passphrase"u8.ToArray();
        io.Files["confirmation"] = "synthetic-portable-passphrase"u8.ToArray();
        io.Files["new-passphrase"] = "different-portable-passphrase"u8.ToArray();
        var error = new CliFixture();
        try
        {
            CliExitCode saved = await Run(output: io, error: error, io, "profile", "save", "--store", root,
                "--definition", "definition.json", "--input", "answers.json", "--mode", "import-upgrade-only",
                "--environment-context", "synthetic-environment", "--passphrase-stdin",
                "--confirm-passphrase-file", "confirmation", "--machine").ConfigureAwait(continueOnCapturedContext: true);
            if (!OperatingSystem.IsLinux())
            {
                await Assert.That(saved).IsEqualTo(CliExitCode.Blocked);
                return;
            }
            await Assert.That(saved).IsEqualTo(CliExitCode.Success);
            var store = new LocalProfileVaultStore(root);
            ProfileRevisionDescriptor first = (await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
            byte[] original = await store.ReadAsync(first).ConfigureAwait(continueOnCapturedContext: true);
            string digest = ArtifactDigest.Compute(original).Value;
            string[] identity = ["--store", root, "--profile-id", first.ProfileId.ToString(), "--snapshot-id", first.SnapshotId.ToString()];
            await Assert.That(await Run(output: io, error: error, io, "profile", "list", "--store", root, "--machine").ConfigureAwait(continueOnCapturedContext: true))
                .IsEqualTo(CliExitCode.Success);
            await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains(first.SnapshotId.ToString("N"));
            byte[] discoveryReceipt = io.StandardOutput.ToArray();
            await Assert.That(await Run(output: io, error: error, io, ["profile", "recovery-check", .. identity,
                "--passphrase-stdin", "--expected-digest", digest, "--machine"]).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
            await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("profile-recovery-verified-for-snapshot");
            await Assert.That(await Run(output: io, error: error, io, ["profile", "recovery-check", .. identity,
                "--passphrase-stdin", "--expected-digest", new string('0', 64), "--machine"]).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Blocked);
            await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain("profile-recovery-verified-for-snapshot");
            await Assert.That(await Run(output: io, error: error, io, ["profile", "slots", .. identity,
                "--action", "reseal", "--passphrase-stdin", "--new-passphrase-file", "new-passphrase",
                "--confirm-passphrase-file", "new-passphrase", "--machine"]).ConfigureAwait(continueOnCapturedContext: true))
                .IsEqualTo(CliExitCode.Success);
            ProfileRevisionDescriptor[] revisions = (await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).ToArray();
            await Assert.That(revisions.Length).IsEqualTo(2);
            await Assert.That(await store.ReadAsync(first).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(original);
            ProfileRevisionDescriptor second = revisions.Single(item => item.SnapshotId != first.SnapshotId);
            using var codec = new NativeProfileContainerCodec();
            using UnlockedProfile reopened = await codec.OpenStoredAsync(store, second, 0, io.Files["new-passphrase"]).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(reopened.ProfileId).IsEqualTo(first.ProfileId);
            await Assert.That(reopened.Mode).IsEqualTo(ProfileProtectionMode.ImportUpgradeOnly);
            await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(root);
            await Assert.That(CliMachineContractVerifier.Validate(discoveryReceipt)).IsEmpty();
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Test]
    [Arguments("compare-only")]
    [Arguments("inspectable-encrypted")]
    public async Task OtherPersistenceModesKeepTheirDistinctRestoreContracts(string mode)
    {
        string root = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-cli-modes-" + Guid.NewGuid().ToString("N"));
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        var error = new CliFixture();
        try
        {
            string[] credentials = mode == "compare-only" ? [] : ["--passphrase-file", "private-passphrase-path-sentinel",
                "--confirm-passphrase-file", "private-passphrase-path-sentinel"];
            CliExitCode exit = await Run(output: io, error: error, io, ["profile", "save", "--mode", mode, "--store", root,
                "--definition", "definition.json", "--input", "answers.json",
                "--environment-context", "synthetic-environment", .. credentials, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
            if (!OperatingSystem.IsLinux())
            {
                await Assert.That(exit).IsEqualTo(CliExitCode.Blocked);
                return;
            }
            await Assert.That(exit).IsEqualTo(CliExitCode.Success);
            var store = new LocalProfileVaultStore(root);
            ProfileRevisionDescriptor revision = (await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
            byte[] saved = await store.ReadAsync(revision).ConfigureAwait(continueOnCapturedContext: true);
            if (mode == "compare-only")
            {
                await Assert.That(revision.Kind).IsEqualTo(ProfileFileKind.Comparison);
                await Assert.That(Encoding.UTF8.GetString(saved)).DoesNotContain("private-answer-marker");
                string[] identity = ["--store", root, "--profile-id", revision.ProfileId.ToString(),
                    "--snapshot-id", revision.SnapshotId.ToString()];
                await Assert.That(await Run(output: io, error: error, io, ["profile", "diff", .. identity,
                    "--comparison", "--definition", "definition.json", "--source-definition", "definition.json", "--machine"]).ConfigureAwait(continueOnCapturedContext: true))
                    .IsEqualTo(CliExitCode.Success);
            }
            else
            {
                using var codec = new NativeProfileContainerCodec();
                using UnlockedProfile profile = await codec.OpenStoredAsync(store, revision, 0,
                    io.Files["private-passphrase-path-sentinel"]).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(profile.Mode).IsEqualTo(ProfileProtectionMode.InspectableEncrypted);
            }
            await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Test]
    [Arguments("diff")]
    [Arguments("upgrade-plan")]
    [Arguments("adopt")]
    public async Task EncryptedDayTwoOperationsUseAuthenticatedEmbeddedHistoryWithoutExternalSource(string operation)
    {
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        JsonNode targetDocument = JsonNode.Parse(io.Files["definition.json"])!;
        targetDocument["identity"]!["revision"] = 2;
        targetDocument["project"]!["name"] = "Synthetic Day Two";
        io.Files["target-definition.json"] = Encoding.UTF8.GetBytes(targetDocument.ToJsonString());
        Definition target = DefinitionSourceCodec.ParseJson(io.Files["target-definition.json"]);
        using (var codec = new NativeProfileContainerCodec())
        using (UnlockedProfile profile = await codec.OpenAsync(io.Files["profile.cfgvault"], 0,
            io.Files["private-passphrase-path-sentinel"]).ConfigureAwait(continueOnCapturedContext: true))
        {
            await Assert.That(profile.DefinitionRevision).IsEqualTo(1L);
            await Assert.That(target.Revision).IsEqualTo(2L);
            await Assert.That(ProfileUpgradePlanner.Plan(profile, target).SourceSchemaAvailable).IsTrue();
        }
        var error = new CliFixture();
        string[] destination = operation == "adopt" ? ["--artifact", "config", "--output", "day-two-target.json"] : [];
        CliExitCode exit = await Run(output: io, error: error, io, ["profile", operation, "--input", "profile.cfgvault",
            "--definition", "target-definition.json", "--passphrase-file", "private-passphrase-path-sentinel",
            .. destination, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        if (operation == "adopt")
        {
            using JsonDocument artifact = JsonDocument.Parse(io.Files["day-two-target.json"]);
            await Assert.That(artifact.RootElement.GetProperty("name").GetString()).IsEqualTo("private-answer-marker");
        }
        else
            await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("profile-revalidation-required");
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BeforeBaselineEvidenceIsIndependentOfCurrentEncryptedProfileHistory(bool provideBeforeSource)
    {
        var io = await EncryptedFixture(2).ConfigureAwait(continueOnCapturedContext: true);
        JsonNode beforeDocument = JsonNode.Parse(io.Files["definition.json"])!;
        beforeDocument["identity"]!["revision"] = 1;
        io.Files["before-definition.json"] = Encoding.UTF8.GetBytes(beforeDocument.ToJsonString());
        Definition beforeDefinition = DefinitionSourceCodec.ParseJson(io.Files["before-definition.json"]);
        Definition target = DefinitionSourceCodec.ParseJson(io.Files["definition.json"]);
        AnswerSnapshot answers = AnswerSnapshotCodec.ParseJson(io.Files["answers.json"], 0);
        CompareBaselineSnapshot before = CompareBaselineCodec.Create(beforeDefinition, answers,
            profileId: Guid.NewGuid(), snapshotId: Guid.NewGuid(), "synthetic-environment");
        io.Files["before.cfgcompare.json"] = CompareBaselineCodec.Serialize(before);
        using (var codec = new NativeProfileContainerCodec())
        using (UnlockedProfile profile = await codec.OpenAsync(io.Files["profile.cfgvault"], 0,
            io.Files["private-passphrase-path-sentinel"]).ConfigureAwait(continueOnCapturedContext: true))
        {
            await Assert.That(profile.DefinitionRevision).IsEqualTo(2L);
            await Assert.That(before.DefinitionRevision).IsEqualTo(1L);
            ProfileUpgradePlan control = ProfileUpgradePlanner.Compare(before: before, after: CompareBaselineCodec.Create(profile),
                source: provideBeforeSource ? beforeDefinition : null, target: target, "synthetic-environment");
            await Assert.That(control.SourceSchemaAvailable).IsEqualTo(provideBeforeSource);
        }
        var error = new CliFixture();
        string[] evidence = provideBeforeSource ? ["--source-definition", "before-definition.json"] : [];
        CliExitCode exit = await Run(output: io, error: error, io, ["profile", "diff", "--input", "profile.cfgvault",
            "--definition", "definition.json", "--baseline", "before.cfgcompare.json", .. evidence,
            "--passphrase-file", "private-passphrase-path-sentinel", "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains(provideBeforeSource
            ? "profile-source-schema-available" : "profile-source-schema-unavailable");
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments("missing")]
    [Arguments("newline")]
    [Arguments("unicode-normalization")]
    [Arguments("oversized")]
    public async Task CreatingPortableRecipientRejectsMissingOrMismatchedConfirmationBeforeNativeSideEffects(string scenario)
    {
        bool missing = scenario == "missing";
        var io = new CliFixture();
        io.Files["primary"] = scenario == "unicode-normalization"
            ? Encoding.UTF8.GetBytes("synthetic-portable-\u00e9") : "synthetic-portable-passphrase"u8.ToArray();
        io.Files["confirmation"] = scenario switch
        {
            "unicode-normalization" => Encoding.UTF8.GetBytes("synthetic-portable-e\u0301"),
            "oversized" => new byte[1025],
            _ => "synthetic-portable-passphrase\n"u8.ToArray()
        };
        var input = new TrackingInput(io);
        var error = new CliFixture();
        var store = new CountingStore(Path.Combine(path1: Path.GetTempPath(), path2: "unused-cli-profile-" + Guid.NewGuid().ToString("N")));
        var keyring = new CountingKeyring();
        string[] confirmation = missing ? [] : ["--confirm-passphrase-file", "confirmation"];
        CliExitCode exit = await new CliApplication(_ => store, () => keyring).RunAsync(new(
            ["profile", "save", "--store", "/synthetic/store", "--definition", "definition.json",
                "--input", "answers.json", "--mode", "import-upgrade-only", "--environment-context", "synthetic-environment",
                "--device", "--passphrase-file", "primary", .. confirmation, "--machine"],
            CliMode.Text, new(input, output: io, error: error, io.AuthoringFiles, maximumOutputBytes: 65_536, maximumBytes: io.MaximumBytes))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(store.Writes).IsEqualTo(0);
        await Assert.That(keyring.Creations).IsEqualTo(0);
        await Assert.That(exit).IsEqualTo(missing ? CliExitCode.Usage : CliExitCode.Data);
        await Assert.That(Code(io)).IsEqualTo(missing ? "passphrase-confirmation-required"
            : scenario == "oversized" ? "profile-invalid-passphrase" : "passphrase-confirmation-mismatch");
        if (!missing) await Assert.That(input.Bounds["confirmation"]).IsEqualTo(1024);
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments("missing")]
    [Arguments("empty")]
    [Arguments("oversized")]
    public async Task EncryptedSaveRequiresExplicitBoundedEnvironmentBeforeInput(string scenario)
    {
        var io = new CliFixture();
        string[] context = scenario == "missing" ? []
            : ["--environment-context", scenario == "empty" ? "" : new string('x', 257)];
        CliExitCode exit = await io.RunAsync(["profile", "save", "--store", "/synthetic/store",
            "--definition", "definition.json", "--input", "answers.json", "--mode", "import-upgrade-only",
            "--passphrase-file", "primary", "--confirm-passphrase-file", "confirmation", .. context, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Code(io)).IsEqualTo(scenario == "missing"
            ? "environment-context-required" : "environment-context-invalid");
        await Assert.That(io.MaximumRead).IsEqualTo(0);
    }

    [Test]
    [Arguments("save")]
    [Arguments("slots")]
    public async Task CreatingRecipientCannotShareConfirmationStdinWithAnotherInput(string operation)
    {
        var io = new CliFixture();
        string[] arguments = operation == "save"
            ? ["profile", "save", "--store", "/synthetic/store", "--definition", "definition.json",
                "--input", "-", "--mode", "import-upgrade-only", "--environment-context", "synthetic-environment",
                "--passphrase-file", "primary", "--confirm-passphrase-stdin", "--machine"]
            : ["profile", "slots", "--store", "/synthetic/store",
                "--profile-id", "3b781cb4-a04b-482c-9b14-5c44cbdb4d94",
                "--snapshot-id", "bd940986-793e-465c-9ae8-f68a4792f485",
                "--action", "reseal", "--passphrase-file", "old-credential",
                "--new-passphrase-stdin", "--confirm-passphrase-stdin", "--machine"];
        await Assert.That(await io.RunAsync(arguments).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Code(io)).IsEqualTo("stdin-conflict");
        await Assert.That(io.MaximumRead).IsEqualTo(0);
    }

    [Test]
    public async Task MatchingPortableConfirmationEnablesLegitimateCreation()
    {
        string root = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-cli-confirmed-" + Guid.NewGuid().ToString("N"));
        var io = new CliFixture();
        io.Files["primary"] = "synthetic-portable-passphrase"u8.ToArray();
        io.Files["confirmation"] = "synthetic-portable-passphrase"u8.ToArray();
        var error = new CliFixture();
        try
        {
            CliExitCode exit = await Run(output: io, error: error, io, "profile", "save", "--store", root,
                "--definition", "definition.json", "--input", "answers.json", "--mode", "import-upgrade-only",
                "--environment-context", "synthetic-environment", "--passphrase-file", "primary",
                "--confirm-passphrase-file", "confirmation", "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(exit).IsEqualTo(OperatingSystem.IsLinux() ? CliExitCode.Success : CliExitCode.Blocked);
            if (OperatingSystem.IsLinux())
                await Assert.That((await new LocalProfileVaultStore(root).ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Count).IsEqualTo(1);
            await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Test]
    public async Task ResealConfirmationMismatchPreservesExistingSnapshotWithoutStoreWriteOrKeyCreation()
    {
        string root = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-cli-confirm-reseal-" + Guid.NewGuid().ToString("N"));
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        var error = new CliFixture();
        try
        {
            using var codec = new NativeProfileContainerCodec();
            using UnlockedProfile profile = await codec.OpenAsync(io.Files["profile.cfgvault"], 0,
                io.Files["private-passphrase-path-sentinel"]).ConfigureAwait(continueOnCapturedContext: true);
            var native = new LocalProfileVaultStore(root);
            var initial = await native.SaveAsync(profileId: profile.ProfileId, snapshotId: profile.SnapshotId, ProfileFileKind.Encrypted,
                io.Files["profile.cfgvault"]).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(initial.Succeeded).IsEqualTo(OperatingSystem.IsLinux());
            if (!OperatingSystem.IsLinux()) return;
            var store = new CountingStore(root);
            var keyring = new CountingKeyring();
            io.Files["new-primary"] = "different-portable-passphrase"u8.ToArray();
            io.Files["confirmation"] = "different-portable-passphrase\n"u8.ToArray();
            CliExitCode exit = await new CliApplication(_ => store, () => keyring).RunAsync(new(
                ["profile", "slots", "--store", root, "--profile-id", profile.ProfileId.ToString(),
                    "--snapshot-id", profile.SnapshotId.ToString(), "--action", "reseal",
                    "--passphrase-file", "private-passphrase-path-sentinel", "--new-passphrase-file", "new-primary",
                    "--confirm-passphrase-file", "confirmation", "--machine"], CliMode.Text,
                new(io, output: io, error: error, io.AuthoringFiles, maximumOutputBytes: 65_536, maximumBytes: io.MaximumBytes))).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(store.Writes).IsEqualTo(0);
            await Assert.That(keyring.Creations).IsEqualTo(0);
            await Assert.That(exit).IsEqualTo(CliExitCode.Data);
            await Assert.That(Code(io)).IsEqualTo("passphrase-confirmation-mismatch");
            ProfileRevisionDescriptor revision = (await native.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
            await Assert.That(await native.ReadAsync(revision).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(io.Files["profile.cfgvault"]);
            await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
