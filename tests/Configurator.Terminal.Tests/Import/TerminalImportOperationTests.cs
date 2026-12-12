namespace Configurator.Terminal.Tests;

using System.Drawing;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Presentation;
using Configurator.Terminal;
using global::Terminal.Gui.App;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.Views;

[NotInParallel]
internal sealed partial class TerminalImportOperationTests
{
    [Test]
    public async Task ProductionCheckpointSuspendsTheCurrentOwnerSlice()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        Task checkpoint = Task.CompletedTask;
        await owner.InvokeAsync(() =>
        {
            checkpoint = TerminalWindow.YieldToApplicationAsync(CancellationToken.None).AsTask();
            // The owner cannot process its posted continuation until this action returns.
            if (checkpoint.IsCompleted) throw new InvalidOperationException("checkpoint-did-not-suspend-owner");
        }).ConfigureAwait(continueOnCapturedContext: true);
        await checkpoint.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ConsumedOrClearedImportPathCannotBeRestoredByUndo(bool compare)
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        var read = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Harness? harness = null;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => read.Task);
                harness.ImportPath.Text = "synthetic-private-import.json";
                if (compare) harness.Button("ImportSelected").InvokeCommand(Command.Accept);
                else harness.Window.ClearPrivateState();
                harness.ImportPath.Undo();
                if (harness.ImportPath.Text.Length != 0)
                    throw new InvalidOperationException("discarded-import-path-restored");
            }).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            read.TrySetResult("""{"name":"synthetic"}"""u8.ToArray());
            if (harness is not null) await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task ClearedPublicDraftCannotBeRestoredByUndo()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        Harness? harness = null;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(ReadOnlyMemory<byte>.Empty));
                harness.Window.PublicInput.Text = "synthetic-private-draft";
                harness.Window.ClearPrivateState();
                string cleared = harness.Window.PublicInput.Text;
                harness.Window.PublicInput.Undo();
                if (harness.Window.PublicInput.Text != cleared)
                    throw new InvalidOperationException("discarded-public-draft-restored");
            }).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true); }
    }

    [Test]
    [Arguments(-1)]
    [Arguments(1)]
    [Arguments(4 * 1024 * 1024)]
    public async Task ChangedOrOversizedNativeImportRejectsBeforeOwnerAdmission(int lengthOffset)
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        using var form = new DefinitionFormModel(TerminalDefinitionFixture.Definition().Preparation);
        using var stream = new ChangedInputStream(lengthOffset);
        using var operation = new TerminalImportOperation(form, owner.Dispatch, openRead: _ => stream);
        var settled = new TaskCompletionSource<TerminalImportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Settled += (_, result) => settled.TrySetResult(result);
        await owner.InvokeAsync(() =>
        {
            if (!operation.Start(path: "synthetic-private.json", artifactId: "config")) throw new InvalidOperationException("import-not-started");
        }).ConfigureAwait(continueOnCapturedContext: true);
        TerminalImportResult result = await settled.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await operation.Completion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo("import-size-invalid");
        await Assert.That(stream.Borrowed.ToArray().All(value => value == 0)).IsTrue();
        await owner.InvokeAsync(() =>
        {
            if (form.Snapshot().Values.ContainsKey("name")) throw new InvalidOperationException("changed-input-admitted");
        }).ConfigureAwait(continueOnCapturedContext: true);
    }

    private sealed class ChangedInputStream(int lengthOffset) : MemoryStream("""{"name":"late-native"}"""u8.ToArray())
    {
        public override long Length => base.Length + lengthOffset;
        internal Memory<byte> Borrowed { get; private set; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == 0) Borrowed = buffer;
            return base.ReadAsync(buffer, cancellationToken);
        }
    }

    [Test]
    public async Task RegistryRejectsTheFirstCountOverflowBeforeReadingAnyCandidate()
    {
        string directory = Directory.CreateTempSubdirectory("terminal-registry-count-").FullName;
        try
        {
            for (int index = 0; index < 4097; index++)
                File.WriteAllBytes(Path.Combine(path1: directory, path2: $"{index}.json"), []);
            var selection = new TerminalDefinitionSelection(directory,
                Guid.Parse("69cdb122-41d2-4fab-9b82-7929a889c726"));
            try
            {
                await selection.LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                throw new InvalidDataException("registry-count-overflow-admitted");
            }
            catch (InvalidOperationException exception)
            {
                await Assert.That(exception.Message).IsEqualTo("registry-limit");
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [Arguments("open")]
    [Arguments("stat")]
    [Arguments("read")]
    public async Task NativeInputCancellationLeavesOwnerResponsiveUntilPhysicalCleanup(string boundary)
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        using var stream = new NativeInputStream(boundary);
        using var form = new DefinitionFormModel(TerminalDefinitionFixture.Definition().Preparation);
        using var operation = new TerminalImportOperation(form, owner.Dispatch, openRead: _ =>
        {
            if (boundary == "open") stream.Hold();
            return stream;
        });
        var settled = new TaskCompletionSource<TerminalImportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Settled += (_, result) => settled.TrySetResult(result);
        try
        {
            await owner.InvokeAsync(() =>
            {
                if (!operation.Start(path: "synthetic-native.json", artifactId: "config"))
                    throw new InvalidOperationException("import-not-started");
            }).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() =>
            {
                operation.RequestCancellationAsync();
                form.GetFieldEditor("name").Input.Text = "current-answer";
                if (!operation.IsBusy || operation.Completion.IsCompleted)
                    throw new InvalidOperationException("physical-input-retired-early");
                if (boundary == "read" && !stream.Borrowed.Span[..stream.Input.Length].SequenceEqual(stream.Input))
                    throw new InvalidOperationException("physical-input-cleared-early");
            }).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { stream.Release.TrySetResult(); }
        await operation.Completion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        TerminalImportResult result = await settled.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.IsCurrent || result.Succeeded).IsFalse();
        await Assert.That(stream.CloseCount).IsEqualTo(1);
        await Assert.That(stream.Borrowed.ToArray().All(value => value == 0)).IsTrue();
        await owner.InvokeAsync(() =>
        {
            if (form.Snapshot().Values["name"].GetString() != "current-answer")
                throw new InvalidOperationException("stale-native-input-applied");
        }).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task NativeImportUsesSharedAcquisitionAndAdmitsOnlyOnOwner()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        using var form = new DefinitionFormModel(TerminalDefinitionFixture.Definition().Preparation);
        using var stream = new MemoryStream("""{"name":"native-answer","token":"synthetic-private"}"""u8.ToArray());
        using var operation = new TerminalImportOperation(form, owner.Dispatch, openRead: _ => stream);
        int changedOn = 0;
        form.InputChanged += (_, _) => changedOn = Environment.CurrentManagedThreadId;
        var settled = new TaskCompletionSource<TerminalImportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Settled += (_, result) => settled.TrySetResult(result);
        await owner.InvokeAsync(() =>
        {
            if (!operation.Start(path: "synthetic-native.json", artifactId: "config")) throw new InvalidOperationException("import-not-started");
        }).ConfigureAwait(continueOnCapturedContext: true);
        TerminalImportResult result = await settled.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await operation.Completion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(changedOn).IsEqualTo(owner.OwnerThreadId);
        await owner.InvokeAsync(() =>
        {
            if (form.Snapshot().Values["name"].GetString() != "native-answer")
                throw new InvalidOperationException("native-import-not-applied");
        }).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task RegistryKeepsPerFileBoundsRatherThanAddingAggregateAdmission()
    {
        string directory = Directory.CreateTempSubdirectory("terminal-native-registry-").FullName;
        try
        {
            string definition = TerminalDefinitionFixture.Json;
            // Three individually admitted sources exceed 4 MiB together.
            string padding = new(' ', 1500000);
            for (int revision = 1; revision <= 3; revision++)
                await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: $"{revision}.json"),
                    contents: definition.Replace(oldValue: "\"revision\":1", newValue: $"\"revision\":{revision}", StringComparison.Ordinal) + padding).ConfigureAwait(continueOnCapturedContext: true);
            var selection = new TerminalDefinitionSelection(directory,
                Guid.Parse("69cdb122-41d2-4fab-9b82-7929a889c726"), "1.0");
            await Assert.That((await selection.LoadAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true)).Revision).IsEqualTo(3);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private sealed class NativeInputStream(string boundary)
        : MemoryStream("""{"name":"late-native-answer","token":"synthetic-private"}"""u8.ToArray())
    {
        internal byte[] Input { get; } = """{"name":"late-native-answer","token":"synthetic-private"}"""u8.ToArray();
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Memory<byte> Borrowed { get; private set; }
        internal int CloseCount { get; private set; }
        internal void Hold()
        {
            Entered.TrySetResult();
            Release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        public override long Length
        {
            get
            {
                if (boundary == "stat") Hold();
                return base.Length;
            }
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int count = await base.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            if (count != 0 && boundary == "read")
            {
                Borrowed = buffer;
                Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            }
            return count;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) CloseCount++;
            base.Dispose(disposing);
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly IApplication _application;
        private readonly PresentationSession _session;
        private SessionToken? _run;
        internal Harness(ControlledTerminalSynchronizationContext owner,
            Func<string, CancellationToken, Task<ReadOnlyMemory<byte>>> reader,
            TimeProvider? timeProvider = null, Action<Action>? dispatch = null,
            Func<CancellationToken, Task>? beforePublication = null, bool nativeDispatch = false,
            string? outputDirectory = null, Action<ProtectedArtifactBundleOutcome>? outcomeObserver = null,
            Func<CancellationToken, ValueTask>? cooperativeYield = null)
        {
            _application = Application.Create();
            _application.Init("dotnet");
            Form = new DefinitionFormModel(TerminalDefinitionFixture.Definition().Preparation);
            Secret = new TerminalSecretBuffer(262144, urlSafeOnly: false);
            Operation = new TerminalArtifactOperation(Form, new ProtectedArtifactWriter(), outputDirectory ?? Path.GetTempPath(),
                beforePublication, outcomeObserver);
            _session = new PresentationSession(new StrongReferenceMessenger());
            WorkspaceId.TryCreate("import", out var id);
            Workspace = _session.CreateWorkspace(id, Operation);
            Workspace.Activate();
            Window = new TerminalWindow(_application, Workspace, Operation, Secret, reader,
                nativeDispatch ? null : dispatch ?? owner.Dispatch, timeProvider,
                nativeDispatch ? null : cooperativeYield ?? (_ => ValueTask.CompletedTask));
            Window.Frame = new Rectangle(x: 0, y: 0, width: 100, height: 30);
            Window.ApplyViewportPolicy(Window.Frame.Size);
        }

        internal DefinitionFormModel Form { get; }
        internal TerminalSecretBuffer Secret { get; }
        internal TerminalArtifactOperation Operation { get; }
        internal PresentationWorkspace Workspace { get; }
        internal TerminalWindow Window { get; }
        internal TextField ImportPath => Window.ImportPathInput;

        internal void Import()
        {
            ImportPath.Text = "synthetic-import.json";
            Button("FillFields").InvokeCommand(Command.Accept);
        }

        internal Button Button(string key) => Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get(key));

        internal void Begin() => _run = _application.Begin(Window);
        internal void QueueFrameworkStop() => _application.Invoke(() => _application.RequestStop(Window));
        internal void RunImport()
        {
            _application.AddTimeout(TimeSpan.Zero, () => { Import(); return false; });
            _application.Run(Window);
        }

        public void Dispose()
        {
            if (_run is not null) { _application.End(_run); _run = null; }
            Window.Dispose();
            Workspace.Dispose();
            Operation.Dispose();
            Secret.Dispose();
            Form.Dispose();
            _session.Dispose();
            _application.Dispose();
        }
    }
}
