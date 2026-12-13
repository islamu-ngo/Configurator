using System.Text;

namespace Configurator.Cli.Tests;

internal sealed class DefinitionSourceFileTests
{
    [Test]
    [Arguments(0)]
    [Arguments(4 * 1024 * 1024 + 1)]
    public async Task NativeSourceBoundsKeepClosedDiagnosticWithoutPrivatePath(int length)
    {
        using var files = new DefinitionTestDirectory();
        string path = files.Path("synthetic-private-source.yaml");
        await File.WriteAllBytesAsync(path, new byte[length]).ConfigureAwait(continueOnCapturedContext: true);
        var authority = new PublicDefinitionFiles();
        try
        {
            using CliInputBuffer input = await authority.ReadAsync(path, 4 * 1024 * 1024, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            throw new InvalidOperationException("out-of-bound-source-admitted");
        }
        catch (DefinitionFileException exception)
        {
            await Assert.That(exception.Code).IsEqualTo("definition-source-bound");
            await Assert.That(exception.Message).DoesNotContain(path);
        }
    }

    [Test]
    public async Task NativeSourceAtExactBoundRetainsByteOrderAndCallerOwnership()
    {
        using var files = new DefinitionTestDirectory();
        string path = files.Path("configurator.yaml");
        byte[] expected = new byte[4 * 1024 * 1024];
        expected[0] = 7;
        expected[1] = 3;
        expected[^1] = 9;
        await File.WriteAllBytesAsync(path, expected).ConfigureAwait(continueOnCapturedContext: true);
        var authority = new PublicDefinitionFiles();
        using CliInputBuffer actual = await authority.ReadAsync(path, 4 * 1024 * 1024, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        ReadOnlyMemory<byte> borrowed = actual.Bytes;
        await Assert.That(borrowed.Span.SequenceEqual(expected)).IsTrue();
        actual.Dispose();
        await Assert.That(borrowed.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That((await File.ReadAllBytesAsync(path).ConfigureAwait(continueOnCapturedContext: true))[0]).IsEqualTo((byte)7);
    }

    [Test]
    public async Task DiscoveryRejectsAmbiguityAndExplicitSelectionWins()
    {
        using var files = new DefinitionTestDirectory();
        await File.WriteAllTextAsync(path: files.Path("configurator.yaml"), contents: "first").ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: files.Path("configurator.json"), contents: "second").ConfigureAwait(continueOnCapturedContext: true);
        var authority = new PublicDefinitionFiles();
        await Assert.That(async () =>
        {
            await authority.DiscoverSourceAsync(root: files.Root, source: null, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        }).Throws<DefinitionFileException>();
        await Assert.That(await authority.DiscoverSourceAsync(root: files.Root, source: files.Path("configurator.json"), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(files.Path("configurator.json"));
    }

    [Test]
    public async Task ImmutableOutputAcceptsIdenticalBytesAndRejectsConflicts()
    {
        using var work = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var files = new DefinitionTestDirectory();
        string destination = files.Path("releases/1.json");
        var authority = new PublicDefinitionFiles();
        using (ICliPublicFilePreparation first = authority.PrepareCreate(destination, "original"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: true))
        {
            await first.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(await first.CommitAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        }
        using (ICliPublicFilePreparation identical = authority.PrepareCreate(destination, "original"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: true))
        {
            await identical.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(await File.ReadAllTextAsync(destination).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("original");
            await Assert.That(await identical.CommitAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        }
        await Assert.That(Directory.GetFiles(files.Path("releases")).Length).IsEqualTo(1);
        using (ICliPublicFilePreparation conflicting = authority.PrepareCreate(destination, "replacement"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: true))
        {
            await conflicting.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(() => conflicting.CommitAsync(work.Token).AsTask()).Throws<DefinitionFileException>();
        }
        await Assert.That(await File.ReadAllTextAsync(destination).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("original");
        await Assert.That(Directory.GetFiles(files.Path("releases")).Length).IsEqualTo(1);
    }

    [Test]
    public async Task StagingDoesNotPublishAndLateConflictDoesNotOverwrite()
    {
        using var work = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var files = new DefinitionTestDirectory();
        string destination = files.Path("releases/1.json");
        var authority = new PublicDefinitionFiles();
        using ICliPublicFilePreparation prepared = authority.PrepareCreate(destination, "candidate"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: true);
        await prepared.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(File.Exists(destination)).IsFalse();
        await File.WriteAllTextAsync(path: destination, contents: "editor-owned").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(() => prepared.CommitAsync(work.Token).AsTask()).Throws<DefinitionFileException>();
        await Assert.That(await File.ReadAllTextAsync(destination).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("editor-owned");
    }

    [Test]
    public async Task AbandonedStagingRemovesTemporaryFilesWithoutPublishing()
    {
        using var work = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var files = new DefinitionTestDirectory();
        string destination = files.Path("releases/1.json");
        var authority = new PublicDefinitionFiles();
        using (ICliPublicFilePreparation prepared = authority.PrepareCreate(destination, "candidate"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: true))
        {
            await prepared.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(File.Exists(destination)).IsFalse();
        }
        await Assert.That(Directory.GetFiles(files.Path("releases"))).IsEmpty();
    }

    [Test]
    public async Task CandidatePublicationPreservesConcurrentSourceChangesWithoutMutationLocks()
    {
        using var work = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var files = new DefinitionTestDirectory();
        string source = files.Path("configurator.yaml");
        string candidate = files.Path("candidate.yaml");
        await File.WriteAllTextAsync(path: source, contents: "original").ConfigureAwait(continueOnCapturedContext: true);
        var authority = new PublicDefinitionFiles();
        using ICliPublicFilePreparation prepared = authority.PrepareCreate(candidate, "replacement"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: false);
        await prepared.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: source, contents: "editor change").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await prepared.CommitAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("editor change");
        await Assert.That(await File.ReadAllTextAsync(candidate).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("replacement");
        await Assert.That(File.Exists(source + ".configurator.lock")).IsFalse();
    }

    [Test]
    public async Task SourceAndParentSymlinksReject()
    {
        using var work = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var files = new DefinitionTestDirectory();
        string target = files.Path("target.yaml");
        await File.WriteAllTextAsync(path: target, contents: "original").ConfigureAwait(continueOnCapturedContext: true);
        File.CreateSymbolicLink(path: files.Path("configurator.yaml"), pathToTarget: target);
        var authority = new PublicDefinitionFiles();
        await Assert.That(async () =>
        {
            using CliInputBuffer input = await authority.ReadAsync(files.Path("configurator.yaml"), 4 * 1024 * 1024, work.Token).ConfigureAwait(continueOnCapturedContext: true);
        }).Throws<DefinitionFileException>();
        Directory.CreateDirectory(files.Path("real"));
        Directory.CreateSymbolicLink(path: files.Path("linked"), pathToTarget: files.Path("real"));
        await Assert.That(() =>
        {
            using ICliPublicFilePreparation prepared = authority.PrepareCreate(files.Path("linked/new.yaml"), Encoding.UTF8.GetBytes("new"), 4 * 1024 * 1024, acceptIdentical: false);
        }).Throws<DefinitionFileException>();
        await Assert.That(await File.ReadAllTextAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("original");
    }

    [Test]
    public async Task CancelledWorkDoesNotReadOrStageAndStagedCandidateIsCleanedWithoutCommit()
    {
        using var work = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var files = new DefinitionTestDirectory();
        string source = files.Path("configurator.yaml");
        await File.WriteAllTextAsync(path: source, contents: "original").ConfigureAwait(continueOnCapturedContext: true);
        var authority = new PublicDefinitionFiles();
        using (ICliPublicFilePreparation prepared = authority.PrepareCreate(files.Path("candidate.yaml"), "replacement"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: false))
        {
            await prepared.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
            await work.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(async () =>
            {
                using CliInputBuffer input = await authority.ReadAsync(files.Path("missing.yaml"), 4 * 1024 * 1024, work.Token).ConfigureAwait(continueOnCapturedContext: true);
            })
                .Throws<OperationCanceledException>();
            using ICliPublicFilePreparation cancelled = authority.PrepareCreate(files.Path("new/source.yaml"), "new"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: false);
            await Assert.That(() => cancelled.StageAsync(work.Token).AsTask()).Throws<OperationCanceledException>();
            await Assert.That(() => prepared.CommitAsync(work.Token).AsTask()).Throws<OperationCanceledException>();
        }
        await Assert.That(await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("original");
        await Assert.That(Directory.Exists(files.Path("new"))).IsFalse();
        await Assert.That(Directory.GetFiles(files.Root)).IsEquivalentTo(new[] { source });
    }

    [Test]
    public async Task CancellationAfterFirstCommitRetainsPrefixAndCleansUncommittedStaging()
    {
        using var work = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var files = new DefinitionTestDirectory();
        string first = files.Path("definition.json");
        string second = files.Path("id-map.json");
        var authority = new PublicDefinitionFiles();
        using (ICliPublicFilePreparation canonical = authority.PrepareCreate(first, "canonical"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: false))
        using (ICliPublicFilePreparation mapping = authority.PrepareCreate(second, "mapping"u8.ToArray(), 4 * 1024 * 1024, acceptIdentical: false))
        {
            await canonical.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
            await mapping.StageAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(await canonical.CommitAsync(work.Token).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            await work.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(() => mapping.CommitAsync(work.Token).AsTask()).Throws<OperationCanceledException>();
        }
        await Assert.That(await File.ReadAllTextAsync(first).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("canonical");
        await Assert.That(File.Exists(second)).IsFalse();
        await Assert.That(Directory.GetFiles(files.Root)).IsEquivalentTo(new[] { first });
    }
}

internal sealed class DefinitionTestDirectory : IDisposable
{
    internal string Root { get; } = System.IO.Path.Combine(path1: System.IO.Path.GetTempPath(), path2: "configurator-definition-" + Guid.NewGuid().ToString("N"));
    internal DefinitionTestDirectory() => Directory.CreateDirectory(Root);
    internal string Path(string relative) => System.IO.Path.Combine(path1: Root, path2: relative);
    public void Dispose() => Directory.Delete(Root, recursive: true);
}
