namespace Configurator.Desktop.Tests.ViewModels;

using System.Text;
using Avalonia.Threading;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Shell;

internal sealed partial class DesktopShellViewModelTests
{
    [Test]
    public async Task NativeImportClearsOwnedStorageBeforeReleasingThePhysicalBusyLease()
    {
        byte[] bytes = """{"name":"imported-before-settlement"}"""u8.ToArray();
        using var stream = new ChangedInputStream(bytes, bytes.Length);
        using var shell = DesktopTestContext.Root(openImport: _ => stream);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.ImportReview.ImportPurposeIndex = 1;
        shell.ImportReview.ExistingFilePath = "synthetic.json";
        bool? clearedAtRelease = null;
        shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(shell.IsBusy) && !shell.IsBusy)
                clearedAtRelease = stream.Borrowed.Length > 0 && stream.Borrowed.ToArray().All(value => value == 0);
        };
        await Assert.That(await shell.ImportReview.ImportFileAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(clearedAtRelease).IsEqualTo(expected: true);
        await Assert.That(shell.Workspace.Form!.Snapshot().Values["name"].GetString())
            .IsEqualTo("imported-before-settlement");
    }

    [Test]
    [Arguments(true, -1)]
    [Arguments(false, -1)]
    [Arguments(true, 1)]
    [Arguments(false, 1)]
    [Arguments(true, 4 * 1024 * 1024)]
    [Arguments(false, 4 * 1024 * 1024)]
    public async Task ChangedOrOversizedNativeInputCannotReachDesktopAdmission(bool definition, int lengthOffset)
    {
        byte[] bytes = definition ? DesktopApplicationTests.Definition() : """{"name":"late-import"}"""u8.ToArray();
        using var stream = new ChangedInputStream(bytes, bytes.Length + (long)lengthOffset);
        using var shell = DesktopTestContext.Root(openDefinition: definition ? _ => stream : null,
            openImport: definition ? null : _ => stream);
        if (!definition) await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Loader.DefinitionPath = "synthetic-private.json";
        shell.ImportReview.ExistingFilePath = "synthetic-private.json";
        bool accepted = definition ? await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true) : await shell.ImportReview.ImportFileAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(accepted).IsFalse();
        await Assert.That(shell.Status).IsEqualTo(definition ? "definition-invalid:source-limit" : "import-unreadable");
        await Assert.That(stream.Borrowed.ToArray().All(value => value == 0)).IsTrue();
        if (definition) await Assert.That(shell.Workspace.Form).IsNull();
        else
        {
            await Assert.That(shell.Workspace.Form!.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/name"), out var initialized)).IsTrue();
            await Assert.That(initialized.GetString()).IsEqualTo("Example service");
        }
    }

    private sealed class ChangedInputStream(byte[] bytes, long reportedLength) : MemoryStream(bytes)
    {
        public override long Length => reportedLength;
        internal Memory<byte> Borrowed { get; private set; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == 0) Borrowed = buffer;
            return base.ReadAsync(buffer, cancellationToken);
        }
    }

    [Test]
    [NotInParallel]
    [Arguments(true, "open")]
    [Arguments(false, "open")]
    [Arguments(true, "stat")]
    [Arguments(false, "stat")]
    [Arguments(true, "read")]
    [Arguments(false, "read")]
    public async Task NativeAcquisitionKeepsDispatcherResponsiveAndDrainsCancelledInput(bool definition, string boundary)
    {
        byte[] bytes = definition ? DesktopApplicationTests.Definition() : """{"name":"late-import"}"""u8.ToArray();
        using var stream = new AcquisitionStream(bytes, boundary);
        var responsive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        DesktopShellViewModel? shell = null;
        Task? pending = null;
        try
        {
            pending = DesktopHeadless.Session.Dispatch(async () =>
            {
                Stream Open(string _)
                {
                    if (boundary == "open") stream.Hold();
                    return stream;
                }
                shell = DesktopTestContext.Root(openDefinition: definition ? Open : null,
                    openImport: definition ? null : Open);
                if (!definition) await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
                shell.Loader.DefinitionPath = "synthetic.json";
                shell.ImportReview.ExistingFilePath = "synthetic.json";
                Task<bool> acquiring = definition ? shell.Loader.LoadDefinitionAsync() : shell.ImportReview.ImportFileAsync();
                await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!Dispatcher.UIThread.CheckAccess()) throw new InvalidOperationException("not-ui-owner");
                    shell.Cancel();
                    if (!(definition ? shell.HasPendingAdmission : shell.IsBusy) || shell.ActiveCompletion.IsCompleted)
                        throw new InvalidOperationException("physical-read-retired-early");
                    if (boundary == "read" && !stream.Borrowed.Span[..bytes.Length].SequenceEqual(bytes))
                        throw new InvalidOperationException("borrowed-read-cleared-early");
                    responsive.TrySetResult();
                });
                await Assert.That(await acquiring.ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
                await Assert.That(shell.IsBusy).IsFalse();
                if (definition) await Assert.That(shell.Workspace.Form).IsNull();
                else
                {
                    await Assert.That(shell.Workspace.Form!.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/name"), out var initialized)).IsTrue();
                    await Assert.That(initialized.GetString()).IsEqualTo("Example service");
                }
                return true;
            }, CancellationToken.None);
            await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await responsive.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            stream.Release.TrySetResult();
            try
            {
                if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(stream.CloseCount).IsEqualTo(1);
                await Assert.That(stream.Borrowed.ToArray().All(value => value == 0)).IsTrue();
            }
            finally
            {
                await DesktopHeadless.Session.Dispatch(() => { shell?.Dispose(); return true; }, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            }
        }
    }

    private sealed class AcquisitionStream(byte[] bytes, string boundary) : MemoryStream(bytes)
    {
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

    [Test]
    public async Task DefinitionIntakePopulatesOnlyItsOwnMessengerWorkspace()
    {
        using var first = CreateShell();
        using var second = CreateShell();
        await first.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(first.Workspace.Form).IsNotNull();
        await Assert.That(second.Workspace.Form).IsNull();
        await Assert.That(first.Status).IsEqualTo("definition-loaded");
    }

    [Test]
    public async Task AtomicImportRejectsConflictAndCommitsOneRevisionWithoutLeakingAnswers()
    {
        using var shell = CreateShell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        var form = shell.Workspace.Form!;
        var name = shell.Workspace.Fields.Single(item => item.Id == "name");
        name.Text = "Explicit service";
        name.Text = "Example service";
        long revision = form.InputRevision;
        byte[] conflict = Encoding.UTF8.GetBytes("""{"name":"conflict","owner":{"name":"synthetic-private"}}""");
        await Assert.That(await shell.ImportReview.ImportAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(conflict)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(form.GetFieldEditor("owner").Input.Text).IsEmpty();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(shell.Status).IsEqualTo("answer-conflict");
        byte[] accepted = Encoding.UTF8.GetBytes("""{"name":"Example service","owner":{"name":"synthetic-private"}}""");
        await Assert.That(await shell.ImportReview.ImportAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(accepted)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
        await Assert.That(form.GetFieldEditor("owner").Input.Text).Contains("synthetic-private");
        await Assert.That(shell.Status).IsEqualTo("import-ready");
        await Assert.That(accepted.All(value => value == 0) && conflict.All(value => value == 0)).IsTrue();
        await Assert.That(shell.ToString()).DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task AtomicImportReplacesPristineDefaultInOneRevision()
    {
        using var shell = CreateShell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        var form = shell.Workspace.Form!;
        long revision = form.InputRevision;
        byte[] source = Encoding.UTF8.GetBytes("""{"name":"Imported service"}""");

        await Assert.That(await shell.ImportReview.ImportAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(source)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
        await Assert.That(shell.Workspace.Fields.Single(item => item.Id == "name").Text).IsEqualTo("Imported service");
        await Assert.That(shell.Status).IsEqualTo("import-ready");
        await Assert.That(source.All(value => value == 0)).IsTrue();
    }

    [Test]
    [Arguments("edit")]
    [Arguments("definition")]
    [Arguments("destination")]
    [Arguments("import-path")]
    [Arguments("cancel")]
    [Arguments("dispose")]
    public async Task PendingImportCannotCommitAcrossInvalidationAndErasesSource(string change)
    {
        var supplied = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = CreateShell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        Task<bool> pending = shell.ImportReview.ImportAsync(_ => supplied.Task);
        await ChangeAsync(shell, change).ConfigureAwait(continueOnCapturedContext: true);
        string status = shell.Status;
        byte[] bytes = Encoding.UTF8.GetBytes("""{"owner":{"name":"synthetic-private"}}""");
        supplied.SetResult(bytes);
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Status).IsEqualTo(status);
        await Assert.That(bytes.All(value => value == 0)).IsTrue();
        if (shell.Workspace.Form is { } form)
            await Assert.That(form.GetFieldEditor("owner").Input.Text).IsEmpty();
    }

    [Test]
    public async Task SourceChangeAfterAtomicImportRetainsLaterStatus()
    {
        using var shell = CreateShell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Workspace.Form!.InputChanged += (_, _) => shell.ImportReview.ExistingFilePath = "next.json";
        int focusVersion = shell.Workspace.FirstVisible!.FocusRequestVersion;
        byte[] source = Encoding.UTF8.GetBytes("""{"owner":{"name":"synthetic-private"}}""");
        await Assert.That(await shell.ImportReview.ImportAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(source)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Status).IsEqualTo("inputs-changed");
        await Assert.That(shell.Workspace.FirstVisible!.FocusRequestVersion).IsEqualTo(focusVersion);
    }

    [Test]
    public async Task LocalDefinitionPinsBytesAndFailedReloadRetainsPrivateWorkspace()
    {
        using var directory = new TemporaryDirectory();
        using var shell = CreateShell();
        string path = Path.Combine(path1: directory.Path, path2: "definition.json");
        await File.WriteAllBytesAsync(path, DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Loader.DefinitionPath = path;
        await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var digest = shell.Workspace.Profiles!.Target.Digest;
        await File.WriteAllBytesAsync(path, DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Workspace.Profiles!.Target.Digest).IsEqualTo(digest);
        await Assert.That(shell.Publisher.Preparation!.InputRevision).IsEqualTo(shell.Workspace.Form!.InputRevision);
        await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Workspace.Profiles!.Target.Revision).IsEqualTo(2L);
        var active = shell.Workspace.Form;
        var artifacts = shell.Publisher.Artifacts;
        await File.WriteAllTextAsync(path: path, contents: "synthetic-private-invalid").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(active);
        await Assert.That(shell.Publisher.Artifacts).IsSameReferenceAs(artifacts);
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(shell.Status).DoesNotContain("synthetic-private");
    }

    [Test]
    [Arguments("https://example.invalid/private")]
    [Arguments("file://example.invalid/private")]
    [Arguments("file:///tmp/private?answer=x")]
    public async Task RemoteSelectionFailsClosedWithoutDiscardingPreparation(string uri)
    {
        using var shell = CreateShell(new Dialogs((_, _) => Task.FromResult<Uri?>(new Uri(uri))));
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        var preparation = shell.Publisher.Preparation;
        string destination = shell.Publisher.OutputDirectory;
        await Assert.That(await shell.Publisher.SelectOutputDirectoryAsync().ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(ReferenceEquals(objA: shell.Publisher.Preparation, objB: preparation)).IsTrue();
        await Assert.That(shell.Publisher.OutputDirectory).IsEqualTo(destination);
        await Assert.That(shell.Status).IsEqualTo("selection-nonlocal");
    }

    [Test]
    [Arguments("definition")]
    [Arguments("import")]
    public async Task AcceptedLocalSelectionRequestsFieldFocusWithoutReturningToPickerButton(string kind)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(path1: directory.Path, path2: kind + ".json");
        await File.WriteAllBytesAsync(path, kind == "definition" ? DesktopApplicationTests.Definition()
            : Encoding.UTF8.GetBytes("""{"owner":{"name":"synthetic-private"}}""")).ConfigureAwait(continueOnCapturedContext: true);
        using var shell = CreateShell(new Dialogs((_, _) => Task.FromResult<Uri?>(new Uri(path))));
        if (kind == "import")
        {
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
            shell.ImportReview.ImportPurposeIndex = 1;
        }
        bool accepted = kind == "definition" ? await shell.Loader.SelectDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)
            : await shell.ImportReview.SelectImportAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(accepted).IsTrue();
        await Assert.That(shell.FocusTarget).IsNull();
        await Assert.That(shell.Workspace.FirstVisible!.FocusRequestVersion > 0).IsTrue();
        await Assert.That(shell.IsBusy).IsFalse();
    }

    [Test]
    [Arguments("definition")]
    [Arguments("import")]
    public async Task StaleSelectionCompletionCannotChangeNewWorkspaceFocus(string kind)
    {
        var selected = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = CreateShell(new Dialogs((_, _) => selected.Task));
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        Task<bool> pending = kind == "definition" ? shell.Loader.SelectDefinitionAsync()
            : shell.ImportReview.SelectImportAsync();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true);
        int focusGeneration = shell.FocusRequestGeneration;
        selected.SetResult(new Uri(Path.Combine(path1: Path.GetTempPath(), path2: "discarded.json")));
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.FocusRequestGeneration).IsEqualTo(focusGeneration);
    }

    [Test]
    [Arguments("argument", "selection-nonlocal")]
    [Arguments("sentinel", "selection-unavailable")]
    public async Task ServiceFailureUsesTypedCategoryWithoutInterpretingExceptionContent(string refusal, string expected)
    {
        using var shell = CreateShell(new Dialogs((_, _) => Task.FromException<Uri?>(refusal == "argument"
            ? new ArgumentException("synthetic-private") : new InvalidOperationException("selection-nonlocal"))));
        await Assert.That(await shell.Loader.SelectDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Status).IsEqualTo(expected);
        await Assert.That(shell.FocusTarget).IsEqualTo("SelectDefinition");
    }
}
