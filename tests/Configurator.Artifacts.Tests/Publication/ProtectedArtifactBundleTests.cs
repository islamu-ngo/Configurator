using System.Text;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Artifacts.Tests;

internal sealed partial class ProtectedArtifactBundleTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LostSecondConfirmationNeverDeniesAnInstallationOrAttemptsTheThirdFile(bool cancel)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        using var cancellation = new CancellationTokenSource();
        DefinitionArtifact[] artifacts = Artifacts(count: 3);
        var observed = new List<ProtectedArtifactBundleOutcome>();
        try
        {
            var writer = new LostConfirmationWriter(cancel ? cancellation : null);
            ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
                writer, artifacts, directory.Path, observed.Add, cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(Directory.GetFiles(directory.Path).Select(path => Path.GetFileName(path)))
                .IsEquivalentTo(["one.json", "two.yaml"]);
            await Assert.That(result.Succeeded).IsFalse();
            await Assert.That(result.Outcomes[0].Result!.Succeeded).IsTrue();
            await Assert.That(result.Outcomes[1].Result).IsNull();
            await Assert.That(result.Outcomes[1].IsUnknown).IsTrue();
            await Assert.That(result.Outcomes[2].Result).IsNull();
            await Assert.That(result.Outcomes[2].IsUnknown).IsFalse();
            await Assert.That(result.CompletionCode == ProtectedArtifactBundleCompletionCode.Cancelled).IsEqualTo(cancel);
            await Assert.That(observed.Select(item => item.ArtifactId)).IsEquivalentTo(["one", "two"]);
            await Assert.That(observed[1].IsUnknown).IsTrue();
            await Assert.That(result.ToString()).DoesNotContain(directory.Path);
        }
        finally { foreach (DefinitionArtifact artifact in artifacts) artifact.Dispose(); }
    }

    [Test]
    public async Task PostPublicationInspectionFailureRetainsInstallationAndStopsTheNextOutput()
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("actual-linux-required");
        using var directory = new TestDirectory();
        DefinitionArtifact[] artifacts = Artifacts();
        string first = Path.Combine(path1: directory.Path, path2: artifacts[0].FileName);
        string retained = Path.Combine(path1: directory.Path, path2: "installed");
        var writer = new ProtectedArtifactWriter(() => File.Move(sourceFileName: first, destFileName: retained));
        try
        {
            ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer, artifacts, directory.Path).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(File.Exists(retained)).IsTrue();
            await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: artifacts[1].FileName))).IsFalse();
            await Assert.That(result.Outcomes[0].Result!.InstallationEstablished).IsTrue();
            await Assert.That(result.Outcomes[0].Result!.VerificationSucceeded).IsFalse();
            await Assert.That(result.Outcomes[1].Result).IsNull();
            await Assert.That(result.CleanupFailed).IsFalse();
            await Assert.That(result.Succeeded).IsFalse();
        }
        finally { foreach (DefinitionArtifact artifact in artifacts) artifact.Dispose(); }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PostPublicationExceptionOrCancellationPreservesTheObservedPrefix(bool cancel)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("actual-linux-required");
        using var directory = new TestDirectory();
        using var cancellation = new CancellationTokenSource();
        DefinitionArtifact[] artifacts = Artifacts();
        var observed = new List<ProtectedArtifactBundleOutcome>();
        var writer = new ProtectedArtifactWriter(() =>
        {
            if (cancel)
            {
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
            }
            throw new InvalidOperationException("synthetic-inspection-fault");
        });
        try
        {
            ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
                artifacts, directory.Path, observed.Add, cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: artifacts[0].FileName))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: artifacts[1].FileName))).IsFalse();
            await Assert.That(observed.Single().Result!.InstallationEstablished).IsTrue();
            await Assert.That(observed.Single().Result!.VerificationSucceeded).IsFalse();
            await Assert.That(result.Outcomes[0]).IsEqualTo(observed.Single());
            await Assert.That(result.Outcomes[1].Result).IsNull();
            await Assert.That(result.CompletionCode).IsEqualTo(cancel
                ? ProtectedArtifactBundleCompletionCode.Cancelled : ProtectedArtifactBundleCompletionCode.Completed);
            await Assert.That(result.CleanupFailed).IsFalse();
            await Assert.That(result.Succeeded).IsFalse();
        }
        finally { foreach (DefinitionArtifact artifact in artifacts) artifact.Dispose(); }
    }

    [Test]
    public async Task SuccessfulBundlePublishesOnlyOwnerPrivateDeclaredFiles()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        DefinitionArtifact[] artifacts = Artifacts();
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
            new ProtectedArtifactWriter(), artifacts, directory.Path).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(string.Join(',', result.Outcomes.Select(item => item.ArtifactId))).IsEqualTo("one,two");
        foreach (DefinitionArtifact artifact in artifacts)
        {
            string target = Path.Combine(path1: directory.Path, path2: artifact.FileName);
            await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(artifact.Bytes.ToArray());
            await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        await Assert.That(Directory.GetFileSystemEntries(directory.Path).Length).IsEqualTo(2);
    }

    [Test]
    public async Task PublisherKeepsPayloadUntilCommitThenClearsEveryClone()
    {
        var writer = new ControlledWriter();
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            Artifacts(), "/unused").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(writer.NonzeroAtCommit).IsEqualTo(2);
        await Assert.That(writer.Payloads.Count).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task CleanupFailurePreservesWrittenAndStillClearsEveryPayloadClone()
    {
        var writer = new ControlledWriter { ThrowOnCleanupIndex = 0 };
        var observed = new List<ProtectedArtifactBundleOutcome>();
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            Artifacts(), "/unused", observed.Add).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Outcomes[0].Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(result.Outcomes[1].Result).IsNull();
        await Assert.That(observed.Single().Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(writer.Committed).IsEqualTo(1);
        await Assert.That(writer.Payloads.Count).IsEqualTo(2);
        await Assert.That(writer.Disposed).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task ThrowingFirstPreparationStillDisposesSecondAndClearsPayloads()
    {
        using var cancellation = new CancellationTokenSource();
        var writer = new ControlledWriter
        {
            ThrowOnCleanupIndex = 0,
            AfterPrepare = index =>
            {
                if (index == 1) cancellation.Cancel();
            }
        };
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            Artifacts(), "/unused", cancellationToken: cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.Cancelled);
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(writer.Committed).IsEqualTo(0);
        await Assert.That(writer.Disposed).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task DisposedLaterArtifactPreventsAnyCommitAndClearsEarlierClone()
    {
        DefinitionArtifact[] artifacts = Artifacts();
        var writer = new ControlledWriter
        {
            AfterPrepare = index =>
        {
            if (index == 0) artifacts[1].Dispose();
        }
        };
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            artifacts, "/unused").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(writer.Committed).IsEqualTo(0);
        await Assert.That(result.Outcomes[0].Result).IsNull();
        await Assert.That(result.Outcomes[1].Result?.Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task LaterRaceReportsCommittedPrefixWithoutClaimingRollback()
    {
        var writer = new ControlledWriter { FailCommitIndex = 1 };
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            Artifacts(), "/unused").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(writer.Prepared).IsEqualTo(2);
        await Assert.That(writer.Committed).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
        await Assert.That(result.Outcomes[0].Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(result.Outcomes[1].Result?.Status).IsEqualTo(ProtectedArtifactStatus.TargetChanged);
        await Assert.That(result.ToString()!.Contains("/unused", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task CancellationAfterCommittedPrefixReportsPrefix()
    {
        using var cancellation = new CancellationTokenSource();
        var writer = new ControlledWriter { CancelAfterFirstCommit = cancellation };
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            Artifacts(), "/unused", cancellationToken: cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(writer.Committed).IsEqualTo(1);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
        await Assert.That(result.Outcomes[0].Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(result.Outcomes[1].Result).IsNull();
    }

    [Test]
    [Arguments(-1)]
    [Arguments(0)]
    [Arguments(1)]
    public async Task ObserverFailureStopsLaterCommitsWithoutLosingWrittenOrCleanup(int cleanupIndex)
    {
        var writer = new ControlledWriter { ThrowOnCleanupIndex = cleanupIndex };
        var observed = new List<ProtectedArtifactBundleOutcome>();
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(writer,
            Artifacts(), "/unused", outcome =>
            {
                observed.Add(outcome);
                throw new InvalidOperationException("synthetic-private-observer-detail");
            }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.ObserverFailed);
        await Assert.That(result.CleanupFailed).IsEqualTo(cleanupIndex >= 0);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Outcomes[0].Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(result.Outcomes[1].Result).IsNull();
        await Assert.That(observed.Single().Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(writer.Committed).IsEqualTo(1);
        await Assert.That(writer.Disposed).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
        await Assert.That(result.ToString().Contains("synthetic-private", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    public async Task RealWriterCancellationRetainsEveryEstablishedPrefix(int prefix)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        using var cancellation = new CancellationTokenSource();
        DefinitionArtifact[] artifacts = Artifacts();
        var observed = new List<ProtectedArtifactBundleOutcome>();
        if (prefix == 0) await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
            new ProtectedArtifactWriter(), artifacts, directory.Path, outcome =>
            {
                observed.Add(outcome);
                if (observed.Count == prefix) cancellation.Cancel();
            }, cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.Count).IsEqualTo(prefix);
        await Assert.That(result.Outcomes.Count(outcome => outcome.Result?.Status == ProtectedArtifactStatus.Written))
            .IsEqualTo(prefix);
        for (int index = 0; index < artifacts.Length; index++)
        {
            string target = Path.Combine(path1: directory.Path, path2: artifacts[index].FileName);
            await Assert.That(File.Exists(target)).IsEqualTo(index < prefix);
            if (index >= prefix) continue;
            await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(artifacts[index].Bytes.ToArray());
            await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        await Assert.That(Directory.GetFileSystemEntries(directory.Path).Length).IsEqualTo(prefix);
    }

    [Test]
    public async Task RealWriterCleanupFailureRetainsProtectedFileAndObservedWritten()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        DefinitionArtifact[] artifacts = Artifacts();
        var observed = new List<ProtectedArtifactBundleOutcome>();
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
            new CleanupFailingWriter(), artifacts, directory.Path, observed.Add).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(observed.Single().Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(result.Outcomes[0].Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(result.Outcomes[1].Result).IsNull();
        string target = Path.Combine(path1: directory.Path, path2: artifacts[0].FileName);
        await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(artifacts[0].Bytes.ToArray());
        await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path).Length).IsEqualTo(1);
    }

    [Test]
    public async Task CleanupAfterFinalCommitPreservesEveryWrittenWithoutClaimingSuccess()
    {
        var writer = new ControlledWriter { ThrowOnCleanupIndex = 1 };
        var observed = new List<ProtectedArtifactBundleOutcome>();
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
            writer, Artifacts(), "/unused", observed.Add).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Outcomes.All(outcome => outcome.Result?.Status == ProtectedArtifactStatus.Written)).IsTrue();
        await Assert.That(observed.Count).IsEqualTo(2);
        await Assert.That(writer.Disposed).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnexpectedCommitFaultPreservesPrimaryExceptionAndObservedPrefixAfterCleanup(bool cleanupFails)
    {
        var expected = new InvalidOperationException("synthetic-programming-fault");
        var writer = new ControlledWriter
        {
            ThrowOnCommitIndex = 1,
            CommitException = expected,
            ThrowOnCleanupIndex = cleanupFails ? 1 : -1
        };
        var observed = new List<ProtectedArtifactBundleOutcome>();
        Exception? actual = null;
        try
        {
            await ProtectedArtifactBundlePublisher.PublishAsync(writer, Artifacts(), "/unused", observed.Add).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (InvalidOperationException exception) { actual = exception; }
        await Assert.That(ReferenceEquals(objA: actual, objB: expected)).IsTrue();
        await Assert.That(observed.Single(item => item.Result is not null).Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(observed.Single(item => item.IsUnknown).ArtifactId).IsEqualTo("two");
        await Assert.That(writer.Disposed).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task UnrequestedCancellationRemainsAnObservedFaultAfterCleanup()
    {
        var writer = new ControlledWriter { ThrowOnCommitIndex = 1, CommitException = new OperationCanceledException() };
        var observed = new List<ProtectedArtifactBundleOutcome>();
        await Assert.That(async () => await ProtectedArtifactBundlePublisher.PublishAsync(
            writer, Artifacts(), "/unused", observed.Add).ConfigureAwait(continueOnCapturedContext: true)).Throws<OperationCanceledException>();
        await Assert.That(observed.Single(item => item.Result is not null).Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(observed.Single(item => item.IsUnknown).ArtifactId).IsEqualTo("two");
        await Assert.That(writer.Disposed).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task FatalObserverFaultStopsPublicationAndStillClearsEveryPreparedPayload()
    {
        var writer = new ControlledWriter();
        await Assert.That(async () => await ProtectedArtifactBundlePublisher.PublishAsync(
            writer, Artifacts(), "/unused", _ => throw new InsufficientMemoryException()).ConfigureAwait(continueOnCapturedContext: true))
            .Throws<InsufficientMemoryException>();
        await Assert.That(writer.Committed).IsEqualTo(1);
        await Assert.That(writer.Disposed).IsEqualTo(2);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task ObserverFailureDuringPreflightRetainsEstablishedRejectionWithoutCommitting()
    {
        var writer = new ControlledWriter { RejectIndex = 1 };
        ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
            writer, Artifacts(), "/unused", _ => throw new IOException("synthetic-observer-io-fault")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.ObserverFailed);
        await Assert.That(result.Outcomes[0].Result).IsNull();
        await Assert.That(result.Outcomes[1].Result?.Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(writer.Committed).IsEqualTo(0);
        await Assert.That(writer.Disposed).IsEqualTo(1);
        await Assert.That(writer.Payloads.All(memory => memory.Span.ToArray().All(value => value == 0))).IsTrue();
    }

    [Test]
    public async Task BundleResultCopiesKnownOutcomesBeforeExposingThem()
    {
        ProtectedArtifactBundleOutcome[] outcomes = [new("one", ProtectedArtifactCommitResult.InstalledVerified())];
        var result = new ProtectedArtifactBundleResult(outcomes);
        outcomes[0] = new("one", null);
        await Assert.That(result.Outcomes.Single().Result?.Status).IsEqualTo(ProtectedArtifactStatus.Written);
        await Assert.That(() => ((IList<ProtectedArtifactBundleOutcome>)result.Outcomes)[0] = outcomes[0])
            .Throws<NotSupportedException>();
        await Assert.That(result.Succeeded).IsTrue();
    }

    private static DefinitionArtifact[] Artifacts(long inputRevision = 1, int count = 2)
    {
        const string json = """
            {"schemaVersion":"0.0.1","profile":"bounded-v0.0.1","familyId":"69cdb122-41d2-4fab-9b82-7929a889c726","revision":1,
             "project":{"id":"example.service","name":"Example","publisher":"example"},
             "applicationVersions":["1.0"],"entryPoints":["setup"],"locales":["en"],
             "requiredCapabilities":["projection.copy","projection.object","schema.object","schema.string"],
             "configuration":{"type":"object","additionalProperties":false,"required":["service.name"],
              "properties":{"service.name":{"type":"string","title":"Service name",
               "x-configurator":{"sensitivity":"public","detail":"standard"}}}},
             "artifacts":[
              {"id":"one","format":"json","fileName":"one.json","targetUpdateMode":"create",
               "restartRequirement":"none","projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/service.name"}}}}},
              {"id":"two","format":"yaml","fileName":"two.yaml","targetUpdateMode":"create",
               "restartRequirement":"none","projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/service.name"}}}}},
              {"id":"three","format":"json","fileName":"three.json","targetUpdateMode":"create",
               "restartRequirement":"none","projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/service.name"}}}}}]}
            """;
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(json));
        using var document = System.Text.Json.JsonDocument.Parse("""{"service.name":"sample"}""");
        var answers = new AnswerSnapshot(inputRevision, document.RootElement.EnumerateObject()
            .ToDictionary(item => item.Name, item => item.Value.Clone()));
        return DefinitionBundleComposer.Compose(definition.Preparation, definition.Preparation.Artifacts.Take(count).Select(item => item.Id), answers).Artifacts.ToArray();
    }

    private sealed class LostConfirmationWriter(CancellationTokenSource? cancellation) : IProtectedArtifactWriter
    {
        private readonly ProtectedArtifactWriter _writer = new();
        public bool IsAvailable => _writer.IsAvailable;

        public async Task<ProtectedArtifactPreparation> PrepareAsync(ArtifactKind kind, string targetPath,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            ProtectedArtifactPreparation preparation = await _writer.PrepareAsync(kind, targetPath, bytes, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: true);
            if (Path.GetFileName(targetPath) != "two.yaml") return preparation;
            return new ProtectedArtifactPreparation(async (token, _) =>
            {
                ProtectedArtifactCommitResult installed = await preparation.CommitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
                if (!installed.Succeeded) return installed;
                if (cancellation is not null) await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
                token.ThrowIfCancellationRequested();
                throw new IOException("synthetic-lost-confirmation");
            }, preparation.Dispose, preparation.RejectionStatus);
        }
    }

    private sealed class ControlledWriter : IProtectedArtifactWriter
    {
        public bool IsAvailable => true;
        public int Prepared { get; private set; }
        public int Disposed { get; private set; }
        public int Committed { get; private set; }
        public int NonzeroAtCommit { get; private set; }
        public List<ReadOnlyMemory<byte>> Payloads { get; } = [];
        public int RejectIndex { get; init; } = -1;
        public int FailCommitIndex { get; init; } = -1;
        public int ThrowOnCleanupIndex { get; init; } = -1;
        public int ThrowOnCommitIndex { get; init; } = -1;
        public Exception? CommitException { get; init; }
        public CancellationTokenSource? CancelAfterFirstCommit { get; init; }
        public Action<int>? AfterPrepare { get; init; }

        public Task<ProtectedArtifactPreparation> PrepareAsync(ArtifactKind kind, string targetPath,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            int index = Prepared++;
            Payloads.Add(bytes);
            AfterPrepare?.Invoke(index);
            if (index == RejectIndex)
                return Task.FromResult(ProtectedArtifactPreparation.Rejected(ProtectedArtifactStatus.UnsafeTarget));
            return Task.FromResult(new ProtectedArtifactPreparation(async (_, _) =>
            {
                Committed++;
                if (index == ThrowOnCommitIndex) throw CommitException!;
                if (bytes.Span.ContainsAnyExcept((byte)0)) NonzeroAtCommit++;
                if (Committed == 1 && CancelAfterFirstCommit is not null)
                    await CancelAfterFirstCommit.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
                return index == FailCommitIndex
                    ? ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.TargetChanged)
                    : ProtectedArtifactCommitResult.InstalledVerified();
            }, () =>
            {
                Disposed++;
                if (index == ThrowOnCleanupIndex) throw new InvalidOperationException("synthetic-cleanup-failure");
            }));
        }
    }

    private sealed class CleanupFailingWriter : IProtectedArtifactWriter
    {
        private readonly ProtectedArtifactWriter _writer = new();
        public bool IsAvailable => _writer.IsAvailable;

        public async Task<ProtectedArtifactPreparation> PrepareAsync(ArtifactKind kind, string targetPath,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            ProtectedArtifactPreparation preparation = await _writer.PrepareAsync(kind, targetPath, bytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            return new ProtectedArtifactPreparation(async (token, _) => await preparation.CommitAsync(token).ConfigureAwait(continueOnCapturedContext: true), () =>
            {
                preparation.Dispose();
                throw new IOException("synthetic-cleanup-failure");
            }, preparation.RejectionStatus);
        }
    }
}
