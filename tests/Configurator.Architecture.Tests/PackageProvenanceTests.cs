using System.Text.Json.Nodes;

namespace Configurator.Architecture.Tests;

[NotInParallel]
internal sealed partial class PackageProvenanceTests
{
    [Test]
    [Arguments("malformed")]
    [Arguments("duplicate")]
    [Arguments("escaping")]
    [Arguments("cycle")]
    [Arguments("extra")]
    [Arguments("missing")]
    [Arguments("link")]
    [Arguments("tamper")]
    [Arguments("source")]
    [Arguments("build")]
    [Arguments("receipt")]
    [Arguments("expected")]
    [Arguments("scope")]
    [Arguments("binary")]
    [Arguments("report")]
    [Arguments("payload-binding")]
    [Arguments("special")]
    [Arguments("hardlink")]
    [Arguments("rid")]
    [Arguments("rehashed-payload")]
    [Arguments("required")]
    [Arguments("projection")]
    public async Task DetachedVerificationRejectsAlteredOrIncompleteInputs(string attack)
    {
        using var fixture = new Fixture();
        if (attack is "scope" or "binary" or "report" or "projection") fixture.BindSyntheticCheck();
        var written = await fixture.Run(write: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(written.ExitCode).IsEqualTo(0).Because(written.Output);
        string digest = ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(fixture.Manifest).ConfigureAwait(continueOnCapturedContext: true));
        switch (attack)
        {
            case "malformed": await File.WriteAllTextAsync(path: fixture.Manifest, contents: "{}").ConfigureAwait(continueOnCapturedContext: true); break;
            case "duplicate":
                var duplicate = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Manifest).ConfigureAwait(continueOnCapturedContext: true))!;
                duplicate["payload"]!.AsArray().Add(duplicate["payload"]![0]!.DeepClone());
                await File.WriteAllTextAsync(path: fixture.Manifest, contents: duplicate.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true); break;
            case "escaping":
                var escaping = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Manifest).ConfigureAwait(continueOnCapturedContext: true))!;
                escaping["payload"]![0]!["path"] = "../app.txt";
                await File.WriteAllTextAsync(path: fixture.Manifest, contents: escaping.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true); break;
            case "cycle": File.Copy(sourceFileName: fixture.Manifest, destFileName: Path.Combine(path1: fixture.Evidence, path2: "provenance.json")); break;
            case "extra": await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Package, path2: "extra"), contents: "extra").ConfigureAwait(continueOnCapturedContext: true); break;
            case "missing": File.Delete(Path.Combine(path1: fixture.Package, path2: "app.txt")); break;
            case "link": File.CreateSymbolicLink(path: Path.Combine(path1: fixture.Package, path2: "alias"), pathToTarget: "app.txt"); break;
            case "tamper": await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Package, path2: "app.txt"), contents: "changed").ConfigureAwait(continueOnCapturedContext: true); break;
            case "source": await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "frozen/repo/source.cs"), contents: "changed").ConfigureAwait(continueOnCapturedContext: true); break;
            case "build": await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "frozen/repo/build.props"), contents: "changed").ConfigureAwait(continueOnCapturedContext: true); break;
            case "receipt": await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Evidence, path2: "receipt.json"), contents: "{}").ConfigureAwait(continueOnCapturedContext: true); break;
            case "expected": digest = new string('0', 64); break;
            case "scope": fixture.AlterCheck("scope"); break;
            case "binary": fixture.AlterCheck("binary"); break;
            case "report": fixture.AlterCheck("report"); break;
            case "payload-binding": fixture.WrongReceiptPayload(); break;
            case "special":
                var fifo = await ReleaseTestPaths.Run("mkfifo", Path.Combine(path1: fixture.Package, path2: "pipe")).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(fifo.ExitCode).IsEqualTo(0); break;
            case "hardlink":
                var link = await ReleaseTestPaths.Run("ln", Path.Combine(path1: fixture.Package, path2: "app.txt"), Path.Combine(path1: fixture.Package, path2: "hardlink")).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(link.ExitCode).IsEqualTo(0); break;
            case "rid": fixture.Rid = "win-x64"; break;
            case "rehashed-payload": fixture.RehashPackage(); break;
            case "required": fixture.RequireMissingCheck(); break;
            case "projection": fixture.AlterCheck("projection"); break;
        }
        var result = await fixture.Run(write: false, digest).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(1).Because(attack + ": " + result.Output);
        await Assert.That(result.Output.Trim()).IsEqualTo("PACKAGE_PROVENANCE_REJECTED");
        if (attack is "scope" or "binary" or "report" or "payload-binding" or "cycle" or "source" or "build"
            or "projection" or "rehashed-payload" or "required")
        {
            File.Delete(fixture.Manifest);
            var regenerated = await fixture.Run(write: true).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(regenerated.ExitCode).IsEqualTo(1)
                .Because("Rehashing changed evidence must not bypass semantic or native capture verification: " + attack);
        }
    }

    [Test]
    public async Task CopiedDetachedRecordsVerifyAndOrdinaryDocumentationDoesNotChangeInputs()
    {
        using var fixture = new Fixture();
        var written = await fixture.Run(write: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(written.ExitCode).IsEqualTo(0).Because(written.Output);
        byte[] bytes = await File.ReadAllBytesAsync(fixture.Manifest).ConfigureAwait(continueOnCapturedContext: true);
        string digest = ReleaseTestPaths.Hash(bytes);
        string copied = Path.Combine(path1: fixture.Root, path2: "retrieved.json");
        await File.WriteAllBytesAsync(copied, bytes).ConfigureAwait(continueOnCapturedContext: true);
        fixture.Manifest = copied;
        string retrievedEvidence = Path.Combine(path1: fixture.Root, path2: "retrieved-evidence");
        Directory.CreateDirectory(retrievedEvidence);
        foreach (string path in Directory.GetFiles(fixture.Evidence))
            File.Copy(sourceFileName: path, destFileName: Path.Combine(path1: retrievedEvidence, path2: Path.GetFileName(path)));
        fixture.Evidence = retrievedEvidence;
        await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Root, path2: "operator-notes.md"), contents: "detached documentation").ConfigureAwait(continueOnCapturedContext: true);
        var verified = await fixture.Run(write: false, digest).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
        await Assert.That(verified.Output).Contains("PACKAGE_PROVENANCE_VALID");
        await Assert.That(verified.Output).Contains("\"unexecuted\":1");
        var overwrite = await fixture.Run(write: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(overwrite.ExitCode).IsEqualTo(1);
    }

    [Test]
    public async Task NativeSchemaAndCanonicalizationSelfChecksPass()
    {
        foreach (string mode in new[] { "--self-test", "--schema-check" })
        {
            var result = await ReleaseTestPaths.Run("dotnet", "run", "--file",
                "eng/configurator/VerifyPackageProvenance.cs", "--", mode).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        }
    }

    [Test]
    public async Task ControlledCheckBindingUsesIndependentTestAndPublicationGraphs()
    {
        using var fixture = new Fixture();
        fixture.BindSyntheticCheck();
        var result = await fixture.Run(write: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var verified = await fixture.Run(write: false, ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(fixture.Manifest).ConfigureAwait(continueOnCapturedContext: true))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
    }

    [Test]
    public async Task FailedEvidenceRemainsRetainedWithoutSatisfyingRequiredChecks()
    {
        using var fixture = new Fixture();
        fixture.RetainFailedEvidence();
        var result = await fixture.Run(write: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        await Assert.That(result.Output).Contains("\"failed\":1");
        var verified = await fixture.Run(write: false, ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(fixture.Manifest).ConfigureAwait(continueOnCapturedContext: true))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
        fixture.RequireMissingCheck();
        File.Delete(fixture.Manifest);
        var required = await fixture.Run(write: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(required.ExitCode).IsEqualTo(1);
    }
}
