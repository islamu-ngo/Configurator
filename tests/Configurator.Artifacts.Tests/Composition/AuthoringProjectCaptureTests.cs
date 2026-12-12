using System.Text;
using System.Text.Json;
using Configurator.Artifacts.Composition;
using Configurator.Core.Composition;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Artifacts.Tests.Composition;

internal sealed class AuthoringProjectCaptureTests
{
    [Test]
    public async Task DeclaredDiamondRetainsSlotsAndOwnedBytesInFirstVisitOrder()
    {
        using var project = new Project();
        project.Root("./parts/left.yaml", "./right.json");
        project.Put(name: "parts/left.yaml", content: "includes:\n  - path: ./shared.json\n");
        project.Put(name: "right.json", content: Includes("./shared.json"));
        project.Put(name: "shared.json", content: """{"marker":"shared"}""");
        project.Put(name: "ignored.json", content: "not a declaration");
        string projection = await AuthoringProjectReader.CompileAsync(project.Entry, static (plan, _, _) =>
            string.Join(',', plan.Sources.Select(s => $"{s.Ordinal}:{s.Kind}")) + "|" +
            string.Join(',', plan.Edges.Select(e => $"{e.From}:{e.Slot}>{e.To}")) + "|" +
            Encoding.UTF8.GetString(plan.Sources[2].Bytes.AsSpan()), new Barrier(() => { }), default).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(projection).IsEqualTo(
            """0:Json,1:Yaml,2:Json,3:Json|0:0>1,1:0>2,0:1>3,3:0>2|{"marker":"shared"}""");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task NoCandidateOrDestinationChangeWhenBarrierCancelsOrDeclaredBytesChange(bool cancel)
    {
        using var project = new Project();
        project.Root("./part.json");
        project.Put(name: "part.json", content: """{"label":"before"}""");
        project.Put(name: "published.txt", content: "prior");
        using var cancellation = new CancellationTokenSource();
        var barrier = new Barrier(() =>
        {
            if (cancel) cancellation.Cancel();
            else project.Put(name: "part.json", content: """{"label":"second"}""");
        });
        string? published = null;
        try { published = await AuthoringProjectReader.CompileAsync(project.Entry, Count, barrier, cancellation.Token).ConfigureAwait(continueOnCapturedContext: true); }
        catch (OperationCanceledException ex) when (cancel)
        {
            await Assert.That(ex.CancellationToken).IsEqualTo(cancellation.Token);
            await Assert.That(ex.CancellationToken.IsCancellationRequested).IsTrue();
        }
        catch (AuthoringProjectException ex) when (!cancel)
        {
            await Assert.That(ex.Code).IsEqualTo(CompositionFailureCode.SourceChanged);
        }
        await Assert.That(published).IsNull();
        await Assert.That(barrier.Calls).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: project.Directory, path2: "published.txt")).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("prior");
    }

    [Test]
    [Arguments("part.json", CompositionFailureCode.UnsafePath)]
    [Arguments("./parts/./a.json", CompositionFailureCode.UnsafePath)]
    [Arguments("./*.json", CompositionFailureCode.UnsafePath)]
    [Arguments("./configurator.json", CompositionFailureCode.SourceConflict)]
    public async Task InvalidDeclarationHasOnlyLogicalSourceLocation(string path, CompositionFailureCode expected)
    {
        using var project = new Project();
        project.Root(path);
        var failure = await project.Refusal().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(failure.Code).IsEqualTo(expected);
        await Assert.That(failure.Span?.DocumentIndex).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiamondSelectionIsStructuralNotArrayInstanceIdentity(bool conflict)
    {
        using var project = new Project();
        project.Root("./left.json", "./right.json");
        foreach (var (file, pick) in new[] { ("left", new[] { "A", "B" }), ("right", conflict ? new[] { "A" } : ["B", "A"]) })
            project.Put(name: file + ".json", content: JsonSerializer.Serialize(new
            {
                includes = new[] { new { path = "./common.env.schema", format = "env-spec", output = "app.env", pick } }
            }));
        project.Put(name: "common.env.schema", content: "A=\nB=\n");
        if (conflict) await Assert.That((await project.Refusal().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(CompositionFailureCode.SourceConflict);
        else await Assert.That(await project.Count().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("4:4");
    }

    [Test]
    [Arguments(64, true)]
    [Arguments(65, false)]
    public async Task FileLimitIncludesRoot(int files, bool valid)
    {
        using var project = new Project();
        string[] names = Enumerable.Range(start: 1, count: files - 1).Select(i => $"./f{i}.json").ToArray();
        project.Root(names);
        foreach (string name in names) project.Put(name: name[2..], content: "{}");
        if (valid) await Assert.That(await project.Count().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("64:63");
        else await Assert.That((await project.Refusal().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(CompositionFailureCode.LimitExceeded);
    }

    [Test]
    [Arguments(256, true)]
    [Arguments(257, false)]
    public async Task EdgeLimitIncludesPreviouslyVisitedTargets(int edges, bool valid)
    {
        using var project = new Project();
        project.Root(Enumerable.Repeat("./one.json", edges).ToArray());
        project.Put(name: "one.json", content: "{}");
        if (valid) await Assert.That(await project.Count().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("2:256");
        else await Assert.That((await project.Refusal().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(CompositionFailureCode.LimitExceeded);
    }

    [Test]
    [Arguments(6, true)]
    [Arguments(7, false)]
    public async Task DepthIncludesPreviouslyCompletedSubtree(int chain, bool valid)
    {
        using var project = new Project();
        project.Root("./common.json", "./step1.json");
        project.Put(name: "common.json", content: Includes("./last.json"));
        project.Put(name: "last.json", content: "{}");
        for (int i = 1; i <= chain; i++)
            project.Put(name: $"step{i}.json", content: Includes(i == chain ? "./common.json" : $"./step{i + 1}.json"));
        if (valid) await Assert.That(await project.Count().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("9:9");
        else await Assert.That((await project.Refusal().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(CompositionFailureCode.LimitExceeded);
    }

    private static string Count(AuthoringProjectPlan plan, CompositionBudget budget, CancellationToken token) =>
        $"{plan.Sources.Length}:{plan.Edges.Length}";

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BudgetConsumedByPreflightContinuesIntoPrivateMerge(bool over)
    {
        using var project = new Project();
        project.Root("./data.yaml");
        project.Put(name: "data.yaml", content: "label: ordinary\n");
        var barrier = new Barrier(() => { });
        string? published = null;
        try
        {
            published = await AuthoringProjectReader.CompileAsync(project.Entry, (_, budget, _) =>
            {
                // root object, includes sequence, entry map, path string; YAML map and string.
                for (int i = 6; i < CompositionLimits.DefaultNormalizedNodes + (over ? 1 : 0); i++) budget.Node(1);
                return "checked";
            }, barrier, default).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (AuthoringProjectException ex)
        {
            await Assert.That(ex.Code).IsEqualTo(CompositionFailureCode.LimitExceeded);
        }
        await Assert.That(published).IsEqualTo(over ? null : "checked");
        await Assert.That(barrier.Calls).IsEqualTo(over ? 0 : 1);
    }

    [Test]
    public async Task DeclaredSizesConsumeOneAggregateBeforePrivateCompilation()
    {
        using var project = new Project();
        var paths = Enumerable.Range(start: 1, count: 8).Select(i => $"./f{i}.json").ToArray();
        project.Root(paths);
        string padded = "{}".PadRight(524_288);
        foreach (var path in paths) project.Put(name: path[2..], content: padded);
        await Assert.That((await project.Refusal().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(CompositionFailureCode.LimitExceeded);
    }

    [Test]
    public async Task AmbiguousDirectorySpellingRejectsEvenForDifferentLeaves()
    {
        using var project = new Project();
        project.Root("./parts/a.json", "./PARTS/b.json");
        project.Put(name: "parts/a.json", content: "{}");
        project.Put(name: "PARTS/b.json", content: "{}");
        await Assert.That((await project.Refusal().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(CompositionFailureCode.PathCollision);
    }

    [Test]
    public async Task DuplicateDecodedPropertyNamesDoNotDriveAcquisition()
    {
        using var project = new Project();
        project.Put(name: "configurator.json", content: """{"includes":[],"\u0069ncludes":[]}""");
        var failure = await project.Refusal().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(failure.Code).IsEqualTo(CompositionFailureCode.DuplicateKey);
        await Assert.That(failure.Span?.DocumentIndex).IsEqualTo(0);
    }

    private static string Includes(params string[] paths) =>
        JsonSerializer.Serialize(new { includes = paths.Select(path => new { path }) });

    private sealed class Barrier(Action atCommit) : ICompositionPublicationCommitBarrier
    {
        internal int Calls { get; private set; }
        public ValueTask AwaitPublicationCommitAsync(CancellationToken cancellationToken)
        {
            Calls++;
            atCommit();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Project : IDisposable
    {
        internal string Directory { get; } = System.IO.Directory.CreateTempSubdirectory().FullName;
        internal string Entry => Path.Combine(path1: Directory, path2: "configurator.json");
        internal void Root(params string[] paths) => Put(name: "configurator.json", content: Includes(paths));
        internal void Put(string name, string content)
        {
            string path = Path.Combine(path1: Directory, path2: name);
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path: path, contents: content);
        }
        internal ValueTask<string> Count() => AuthoringProjectReader.CompileAsync(
            Entry, AuthoringProjectCaptureTests.Count, new Barrier(() => { }), default);
        internal async Task<AuthoringProjectException> Refusal()
        {
            try { await Count().ConfigureAwait(continueOnCapturedContext: true); }
            catch (AuthoringProjectException ex) { return ex; }
            throw new InvalidOperationException("Expected project refusal.");
        }
        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
