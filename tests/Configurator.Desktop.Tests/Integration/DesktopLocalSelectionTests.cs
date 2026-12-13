namespace Configurator.Desktop.Tests;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal sealed class DesktopLocalSelectionTests
{
    public static AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    [Arguments("cancel")]
    [Arguments("unavailable")]
    [Arguments("close")]
    [Arguments("replacement")]
    public async Task RealSelectionControlsReturnFocusAndRejectLateWindowResults(string outcome)
    {
        DesktopShellViewModel? shell = null;
        MainWindow? window = null;
        var selected = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var observed = await DesktopHeadless.Session.Dispatch(async () =>
            {
                shell = DesktopTestContext.Root(select: (_, _) => outcome switch
                {
                    "cancel" => Task.FromResult<Uri?>(null),
                    "unavailable" => Task.FromException<Uri?>(new NotSupportedException("synthetic-private-path")),
                    _ => selected.Task
                });
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
                window = new MainWindow { DataContext = shell };
                window.Closed += (_, _) => closed.TrySetResult();
                window.Show();
                window.UpdateLayout();
                shell.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(shell.IsSelecting) && !shell.IsSelecting)
                        settled.TrySetResult();
                };
                var button = window.GetNamedControl<Button>("SelectOutput");
                button.Focus();
                button.Command!.Execute(button.CommandParameter);
                if (outcome == "close") window.Close();
                if (outcome == "replacement") await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true);
                string directory = shell.Publisher.OutputDirectory;
                if (outcome is "close" or "replacement") selected.SetResult(new Uri(Path.GetTempPath()));
                await settled.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                if (outcome == "close") await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                Dispatcher.UIThread.RunJobs();
                MainWindow current = window!;
                return (focused: outcome == "replacement"
                        ? current.GetLogicalDescendants().OfType<TextBox>().Any(control =>
                            AutomationProperties.GetName(control) == "Service name" && control.IsFocused)
                        : current.GetNamedControl<Button>("SelectOutput").IsFocused,
                    directoryUnchanged: shell.Publisher.OutputDirectory == directory,
                    closedCleanly: outcome != "close" || current.DataContext is null && shell.Workspace.Form is null,
                    safe: current.GetLogicalDescendants().OfType<Control>().All(control =>
                        !(AutomationProperties.GetName(control)?.Contains("synthetic-private", StringComparison.Ordinal) ?? false) &&
                        !(AutomationProperties.GetHelpText(control)?.Contains("synthetic-private", StringComparison.Ordinal) ?? false)) &&
                        !(current.GetNamedControl<TextBlock>("Status").Text?.Contains("synthetic-private", StringComparison.Ordinal) ?? false) &&
                        !(current.GetNamedControl<TextBlock>("StatusHelp").Text?.Contains("synthetic-private", StringComparison.Ordinal) ?? false));
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(observed.directoryUnchanged).IsTrue();
            await Assert.That(observed.safe).IsTrue();
            await Assert.That(observed.closedCleanly).IsTrue();
            if (outcome != "close") await Assert.That(observed.focused).IsTrue();
        }
        finally
        {
            selected.TrySetResult(null);
            await DesktopHeadless.Session.Dispatch(() => { window?.Close(); shell?.Dispose(); }, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    [NotInParallel]
    public async Task ClosingRealWindowCancelsStagedNativeSaveBeforeCommit()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TemporaryDirectory();
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var staged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var shell = DesktopTestContext.Root(async (path, bytes, cancellation) =>
            {
                using var output = await new ProtectedArtifactWriter().PrepareAsync(
                    ArtifactKind.Unknown, path, bytes, cancellation).ConfigureAwait(continueOnCapturedContext: true);
                staged.SetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                return await output.CommitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
            }, directory.Path, protectedOutputAvailable: true);
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
            var window = new MainWindow { DataContext = shell };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            try
            {
                window.Show();
                await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
                Task<ProtectedArtifactCommitResult> saving = shell.Publisher.SaveAsync();
                await staged.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                window.Close();
                string status = shell.Status;
                release.SetResult();
                await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                return (noFiles: Directory.GetFiles(directory.Path).Length == 0,
                    currentStatus: shell.Status == status,
                    noPreparation: !shell.Publisher.CanSave && !shell.Publisher.IsSaving,
                    disposed: window.DataContext is null && shell.Workspace.Form is null);
            }
            finally { release.TrySetResult(); window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.noFiles).IsTrue();
        await Assert.That(observed.currentStatus).IsTrue();
        await Assert.That(observed.noPreparation).IsTrue();
        await Assert.That(observed.disposed).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task LocalSelectionFeedsBoundedDefinitionImportAndDestinationOperations()
    {
        using var directory = new TemporaryDirectory();
        string definition = Path.Combine(path1: directory.Path, path2: "setup.json");
        string existing = Path.Combine(path1: directory.Path, path2: "existing.json");
        await File.WriteAllBytesAsync(definition, DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: existing, contents: """{"owner":{"name":"synthetic-private-answer"}}""").ConfigureAwait(continueOnCapturedContext: true);
        using var shell = DesktopTestContext.Root(select: (kind, _) => Task.FromResult<Uri?>(new Uri(kind switch
        {
            DesktopPathSelectionKind.Definition => definition,
            DesktopPathSelectionKind.Import => existing,
            _ => directory.Path
        })));
        await Assert.That(await shell.Loader.SelectDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Workspace.Form is not null).IsTrue();
        shell.ImportReview.ImportPurposeIndex = 1;
        await Assert.That(await shell.ImportReview.SelectImportAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Workspace.Form!.GetFieldEditor("owner").Input.Text)
            .Contains("synthetic-private-answer");
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await shell.Publisher.SelectOutputDirectoryAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Publisher.OutputDirectory).IsEqualTo(directory.Path);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Status.Contains("synthetic-private", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    [Arguments("cancel")]
    [Arguments("unavailable")]
    [Arguments("remote")]
    [Arguments("remote-file")]
    [Arguments("error")]
    public async Task CancelledUnavailableAndNonlocalSelectionsPreserveAnswersAndPreparation(string result)
    {
        using var shell = DesktopTestContext.Root(select: (_, _) => result switch
        {
            "cancel" => Task.FromResult<Uri?>(null),
            "unavailable" => Task.FromException<Uri?>(new NotSupportedException("synthetic-private-path")),
            "remote" => Task.FromResult<Uri?>(new Uri("https://example.invalid/synthetic-private-path")),
            "remote-file" => Task.FromResult<Uri?>(new Uri("file://example.invalid/synthetic-private-path")),
            _ => Task.FromException<Uri?>(new IOException("synthetic-private-path"))
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        var form = shell.Workspace.Form;
        var preparation = shell.Publisher.Preparation;
        string path = shell.Publisher.OutputDirectory;
        await Assert.That(await shell.Publisher.SelectOutputDirectoryAsync().ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(ReferenceEquals(objA: shell.Workspace.Form, objB: form)).IsTrue();
        await Assert.That(ReferenceEquals(objA: shell.Publisher.Preparation, objB: preparation)).IsTrue();
        await Assert.That(shell.Publisher.OutputDirectory).IsEqualTo(path);
        await Assert.That(shell.Status.Contains("synthetic-private", StringComparison.Ordinal)).IsFalse();
        if (result != "cancel") await Assert.That(shell.Status.StartsWith("selection-", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    [Arguments("edit")]
    [Arguments("replacement")]
    [Arguments("destination")]
    [Arguments("cancel")]
    [Arguments("dispose")]
    public async Task LatePickerAcceptanceCannotChangeNewState(string change)
    {
        using var directory = new TemporaryDirectory();
        var selected = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root(select: (_, _) => selected.Task);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        Task<bool> pending = shell.Publisher.SelectOutputDirectoryAsync();
        switch (change)
        {
            case "edit": shell.Workspace.Form!.Fields[0].Text = "corrected"; break;
            case "replacement": await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true); break;
            case "destination": shell.Publisher.OutputDirectory = directory.Path; break;
            case "cancel": shell.Cancel(); break;
            case "dispose": shell.Dispose(); break;
        }
        string path = shell.Publisher.OutputDirectory;
        string status = shell.Status;
        selected.SetResult(new Uri(Path.Combine(path1: directory.Path, path2: "late-selection")));
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Publisher.OutputDirectory).IsEqualTo(path);
        await Assert.That(shell.Status).IsEqualTo(status);
    }

    [Test]
    public async Task LocalCompactSourceLoadsBeforeAnswersAndInvalidReloadPreservesPreparation()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(path1: directory.Path, path2: "source.json");
        await File.WriteAllTextAsync(path: path, contents: """
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"f93a6b9f-c210-47a9-b90b-434954040282","revision":1},
             "project":{"id":"local.service","name":"Local Service"},"applicationVersions":["1.0"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "HOST":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":"example.test"}}}},
             "outputs":{"settings.json":{"format":"json"}}}
            """).ConfigureAwait(continueOnCapturedContext: true);
        using var shell = DesktopTestContext.Root();
        shell.Loader.DefinitionPath = path;
        await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Workspace.Profiles!.Target.ApplicationId).IsEqualTo("local.service");
        var digest = shell.Workspace.Profiles!.Target.Digest;
        string yamlPath = Path.Combine(path1: directory.Path, path2: "source.yaml");
        await File.WriteAllTextAsync(path: yamlPath, contents: LocalYaml).ConfigureAwait(continueOnCapturedContext: true);
        shell.Loader.DefinitionPath = yamlPath;
        await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Workspace.Profiles!.Target.Digest).IsEqualTo(digest);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        var form = shell.Workspace.Form;
        var preparation = shell.Publisher.Preparation;
        await Assert.That(preparation).IsNotNull();
        await File.WriteAllTextAsync(path: yamlPath, contents: "synthetic-private-invalid-source").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(form);
        await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(preparation);
        await Assert.That(shell.Status).DoesNotContain("synthetic-private");
    }

    private const string LocalYaml = """
        $schema: urn:islamu:configurator:authoring:v0.0.1
        identity:
          familyId: f93a6b9f-c210-47a9-b90b-434954040282
          revision: 1
        project:
          id: local.service
          name: Local Service
        applicationVersions: ["1.0"]
        configuration:
          type: object
          additionalProperties: false
          x-configurator:
            sensitivity: public
          properties:
            HOST:
              type: string
              x-configurator:
                sensitivity: public
                initialValue: example.test
        outputs:
          settings.json:
            format: json
        """;

    [Test]
    public async Task YamlBytesRequireExplicitSyntaxAndOnlyInteractiveReplacementCanPrompt()
    {
        using var shell = DesktopTestContext.Root();
        byte[] source = System.Text.Encoding.UTF8.GetBytes(LocalYaml);
        await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(source, DefinitionSourceFormat.Yaml).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form!;
        original.EditValue(["HOST"], "edited.example.test");
        int confirmations = 0;
        shell.ConfirmWorkspaceDiscard = _ =>
        {
            confirmations++;
            return Task.FromResult(result: true);
        };

        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(source, DefinitionSourceFormat.Yaml).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(confirmations).IsEqualTo(0);
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(original.Snapshot().Values["HOST"].GetString()).IsEqualTo("edited.example.test");

        await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(source, DefinitionSourceFormat.Yaml).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(confirmations).IsEqualTo(1);
        await Assert.That(original.Snapshot).Throws<ObjectDisposedException>();
        await Assert.That(shell.Workspace.Profiles!.Target.ApplicationId).IsEqualTo("local.service");
    }

    [Test]
    public async Task UnknownDefinitionFormatRejectsValidJsonAndYamlWithoutReplacingTheWorkspace()
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form;
        const DefinitionSourceFormat unknown = (DefinitionSourceFormat)99;

        await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(DesktopApplicationTests.Definition(2), unknown).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("definition-invalid:source-format-invalid");
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(
            System.Text.Encoding.UTF8.GetBytes(LocalYaml), unknown).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("definition-invalid:source-format-invalid");
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(shell.HasPendingAdmission).IsFalse();
    }

    [Test]
    public async Task UndeclaredLocalSyntaxCannotCreateWorkspace()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(path1: directory.Path, path2: "source.txt");
        await File.WriteAllBytesAsync(path, DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        using var shell = DesktopTestContext.Root();
        shell.Loader.DefinitionPath = path;
        await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(shell.Status).IsEqualTo("definition-invalid:source-format-invalid");
    }

    [Test]
    public async Task LateDefinitionPickerCannotReplaceNewDefinition()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(path1: directory.Path, path2: "late.json");
        await File.WriteAllTextAsync(path: path, contents: "synthetic-private-invalid-source").ConfigureAwait(continueOnCapturedContext: true);
        var selected = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root(select: (_, _) => selected.Task);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        Task<bool> pending = shell.Loader.SelectDefinitionAsync();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true);
        var replacement = shell.Workspace.Profiles!.Target.Digest;
        string status = shell.Status;
        selected.SetResult(new Uri(path));
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Profiles!.Target.Digest).IsEqualTo(replacement);
        await Assert.That(shell.Status).IsEqualTo(status);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("configurator-desktop-selection-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
