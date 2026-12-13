using Configurator.Artifacts;
using Configurator.Core.Artifacts;

namespace Configurator.Artifacts.Tests;

internal sealed partial class ProtectedArtifactBundleTests
{
    [Test]
    public async Task ExistingLaterDestinationPreventsEveryCommit()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        DefinitionArtifact[] artifacts = Artifacts();
        string existing = Path.Combine(path1: directory.Path, path2: artifacts[1].FileName);
        await File.WriteAllTextAsync(path: existing, contents: "original").ConfigureAwait(continueOnCapturedContext: true);

        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
            new ProtectedArtifactWriter(), artifacts, directory.Path).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Outcomes[0].Result).IsNull();
        await Assert.That(result.Outcomes[1].Result?.Status).IsEqualTo(ProtectedArtifactStatus.TargetExists);
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: artifacts[0].FileName))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(existing).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("original");
    }

    [Test]
    public async Task DuplicateDestinationIsRejectedBeforePreparingAnything()
    {
        DefinitionArtifact[] artifacts = Artifacts();
        var writer = new ControlledWriter();
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            [artifacts[0], artifacts[0]], "/unused").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(writer.Prepared).IsEqualTo(0);
        await Assert.That(result.Outcomes.All(item => item.Result?.Status == ProtectedArtifactStatus.InvalidRequest)).IsTrue();
    }

    [Test]
    public async Task MixedInputRevisionsAreRejectedBeforePreparingAnything()
    {
        DefinitionArtifact[] artifacts = Artifacts();
        DefinitionArtifact second = Artifacts(2)[1];
        var writer = new ControlledWriter();
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            [artifacts[0], second], "/unused").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(writer.Prepared).IsEqualTo(0);
        await Assert.That(result.Outcomes.All(item => item.Result?.Status == ProtectedArtifactStatus.InvalidRequest)).IsTrue();
    }

    [Test]
    public async Task UnsafeLaterDestinationPreventsFirstPublication()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        DefinitionArtifact[] artifacts = Artifacts();
        string unsafeTarget = Path.Combine(path1: directory.Path, path2: artifacts[1].FileName);
        File.CreateSymbolicLink(path: unsafeTarget, pathToTarget: Path.Combine(path1: directory.Path, path2: "outside"));
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
            new ProtectedArtifactWriter(), artifacts, directory.Path).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Outcomes[1].Result?.Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: artifacts[0].FileName))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: "outside"))).IsFalse();
    }

    [Test]
    public async Task PreflightRejectionCleansPriorPreparationsAndCommitsNothing()
    {
        var writer = new ControlledWriter { RejectIndex = 1 };
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            Artifacts(), "/unused").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(writer.Prepared).IsEqualTo(2);
        await Assert.That(writer.Disposed).IsEqualTo(1);
        await Assert.That(writer.Committed).IsEqualTo(0);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
        await Assert.That(result.Outcomes[0].Result).IsNull();
        await Assert.That(result.Outcomes[1].Result?.Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
    }
}
