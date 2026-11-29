namespace Configurator.Desktop.Tests;

using Configurator.Core.Definitions;
using Configurator.Presentation.Intake;

public sealed class DesktopDefinitionAdmissionTests
{
    [Test]
    public async Task HeldReplacementDoesNotRetirePreparedWorkspaceAndCannotWinAfterNewerAdmission()
    {
        using var fetcher = new HeldFetcher();
        using var shell = DesktopTestContext.Root(remoteFetcher: fetcher);
        await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.DefinitionWithExperiences())).IsTrue();
        var original = shell.Workspace.Form!;
        await shell.Publisher.PrepareSelectionAsync();
        var prepared = shell.Publisher.Preparation;
        await Assert.That(prepared).IsNotNull();

        shell.Loader.DefinitionUrl = "https://public.example/definition.json";
        Task<bool> pending = shell.Loader.FetchDefinitionAsync();
        await fetcher.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        bool sameFormWhileHeld = ReferenceEquals(shell.Workspace.Form, original);
        bool samePreparationWhileHeld = ReferenceEquals(shell.Publisher.Preparation, prepared);

        bool winner;
        try { winner = shell.Loader.LoadDefinition(DesktopApplicationTests.Definition(3)); }
        finally
        {
            fetcher.Result.TrySetResult(new DefinitionRemoteResult.Success(
                DefinitionSourceCodec.ParseJson(DesktopApplicationTests.Definition(4))));
        }
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5))).IsFalse();
        await Assert.That(sameFormWhileHeld).IsTrue();
        await Assert.That(samePreparationWhileHeld).IsTrue();
        await Assert.That(winner).IsTrue();
        await Assert.That(shell.Workspace.Form?.Definition.Revision).IsEqualTo(3);
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(original.Snapshot).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task ConflictingCanonicalIdentityDoesNotReplaceTheActiveWorkspace()
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.Definition(2))).IsTrue();
        var original = shell.Workspace.Form;
        bool accepted = shell.Loader.LoadDefinition(DesktopApplicationTests.DefinitionWithExperiences());

        await Assert.That(accepted).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
    }

    [Test]
    public async Task ANewEditInvalidatesOutstandingDiscardConsent()
    {
        using var shell = DesktopTestContext.Root(openDefinition: _ =>
            new MemoryStream(DesktopApplicationTests.Definition(3)));
        await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.Definition(2))).IsTrue();
        var original = shell.Workspace.Form!;
        original.EditValue(["name"], "first-unsaved-name");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var choice = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.ConfirmWorkspaceDiscard = _ => { asked.TrySetResult(); return choice.Task; };
        shell.Loader.DefinitionPath = "synthetic.json";
        Task<bool> replacement = shell.Loader.LoadDefinitionAsync();
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        original.EditValue(["name"], "later-unsaved-name");
        choice.SetResult(true);

        await Assert.That(await replacement.WaitAsync(TimeSpan.FromSeconds(5))).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(original.Snapshot().Values["name"].GetString()).IsEqualTo("later-unsaved-name");
    }

    [Test]
    public async Task AdmissionHistoryRefusesNewIdentityAtCapacityWithoutEvictingOrResettingTheWorkspace()
    {
        using var shell = DesktopTestContext.Root();
        for (int revision = 1; revision <= 128; revision++)
            await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.Definition(revision))).IsTrue();
        var original = shell.Workspace.Form;
        await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.Definition(129))).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(shell.Status).IsEqualTo("definition-admission-limit");
        await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.Definition(1))).IsTrue();
        await Assert.That(shell.Loader.LoadDefinition(DesktopApplicationTests.Definition(129))).IsFalse();
    }

    private sealed class HeldFetcher : IDefinitionRemoteFetcher
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<DefinitionRemoteResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<DefinitionRemoteResult> FetchAsync(string url, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            return Result.Task;
        }

        public void Dispose() { }
    }
}
