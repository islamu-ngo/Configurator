namespace Configurator.Terminal.Tests;

using System.Security.Cryptography;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;

internal sealed class TerminalSecurityTests
{
    [Test]
    [Arguments("--secret")]
    [Arguments("--answers")]
    public async Task ProcessArgumentsCannotTransportPrivateAnswers(string argument)
    {
        await Assert.That(await TerminalProgram.RunAsync([argument, Convert.ToHexString(RandomNumberGenerator.GetBytes(32))]).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(64);
        await Assert.That(TerminalDefinitionSelection.TryParse([], out _)).IsFalse();
    }

    [Test]
    public async Task EmptyOutputSelectionCannotPublishPrivateAnswers()
    {
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-empty-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            using var form = TerminalDefinitionFixture.Form();
            using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), directory);
            operation.ToggleCurrentArtifact();
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Invalid);
            var outcome = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(TerminalPublicationSettlement.Succeeded((ProtectedArtifactPublicationReceipt)outcome.CoreResult)).IsFalse();
            await Assert.That(operation.IsPrepared).IsFalse();
            await Assert.That(Directory.EnumerateFiles(directory)).IsEmpty();
        }
        finally { Directory.Delete(directory); }
    }

    [Test]
    public async Task SecretBufferRejectsControlCharactersAndRedactsItsProjection()
    {
        using var secret = new TerminalSecretBuffer();
        await Assert.That(secret.TryReplace("opaque\n")).IsFalse();
        await Assert.That(secret.Count).IsEqualTo(0);
        await Assert.That(secret.ToString()).Contains("Redacted", StringComparison.Ordinal);
    }

    [Test]
    public async Task UnicodeProtectedInputHonorsBoundsAndClearsCharacterStorage()
    {
        using var secret = new TerminalSecretBuffer(8, urlSafeOnly: false);
        await Assert.That(secret.TryReplace("سلام")).IsTrue();
        await Assert.That(secret.TryAppend("x")).IsFalse();
        secret.RemoveLast();
        await Assert.That(secret.Count).IsEqualTo(3);
        secret.Clear();
        await Assert.That(secret.Count).IsEqualTo(0);
        await Assert.That(() => secret.CopyUtf8Bytes()).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task SecretFieldLeavesNavigationAndShortcutsForTheOwnerWithoutEditing()
    {
        using var secret = new TerminalSecretBuffer(256, urlSafeOnly: false);
        using var field = new SecretTextField(secret);
        foreach (Key key in new[] { Key.Tab, Key.Tab.WithShift, Key.Esc, new Key('o').WithAlt })
        {
            await Assert.That(field.NewKeyDownEvent(key)).IsFalse();
            await Assert.That(secret.Count).IsEqualTo(0);
        }
        await Assert.That(field.NewKeyDownEvent(new Key('x'))).IsTrue();
        await Assert.That(secret.Count).IsEqualTo(1);
    }

    [Test]
    public async Task SecretFieldBlocksClipboardContextAndUndoHistory()
    {
        using var secret = new TerminalSecretBuffer();
        using var field = new SecretTextField(secret);
        await Assert.That(field.NewKeyDownEvent(new Key('c'))).IsTrue();
        await Assert.That(secret.Count).IsEqualTo(1);
        await Assert.That(field.Text).IsEqualTo("●");
        foreach (Command command in new[]
        {
            Command.Copy, Command.Cut, Command.Paste, Command.Undo, Command.Redo, Command.Context,
            Command.CutToEndOfLine, Command.CutToStartOfLine
        }) await Assert.That(field.InvokeCommand(command)).IsTrue();
        await Assert.That(secret.Count).IsEqualTo(1);
        field.ClearSensitiveState();
        await Assert.That(field.InvokeCommand(Command.Undo)).IsTrue();
        await Assert.That(field.Text).IsEmpty();
        await Assert.That(secret.Count).IsEqualTo(0);
    }

    [Test]
    public async Task PreCancelledSaveClearsPreparedBytes()
    {
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), Path.GetTempPath());
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(async () => await operation.ExecuteAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true)).Throws<OperationCanceledException>();
        await Assert.That(operation.IsPrepared).IsFalse();
    }

    [Test]
    public async Task SignalBeforeBundlePublicationCancelsAndClearsState()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-signal-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var form = TerminalDefinitionFixture.Form();
            using var secret = new TerminalSecretBuffer();
            using var cancellation = new CancellationTokenSource();
            using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), directory,
                async token => { reached.TrySetResult(); await resume.Task.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: true); });
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            secret.TryReplace("opaque");
            using var signals = new TerminalSignalScope(secret, cancellation.Cancel);
            Task execution = operation.ExecuteAsync(cancellation.Token);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            signals.RequestStop();
            await Assert.That(async () => await execution.ConfigureAwait(continueOnCapturedContext: true)).Throws<OperationCanceledException>();
            await Assert.That(secret.Count).IsEqualTo(0);
            await Assert.That(operation.IsPrepared).IsFalse();
            await Assert.That(Directory.EnumerateFiles(directory)).IsEmpty();
        }
        finally { Directory.Delete(directory); }
    }

    [Test]
    public async Task SharedPublisherLeavesNoVisibleStagingFiles()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-staging-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            using var form = TerminalDefinitionFixture.Form();
            using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), directory);
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            var outcome = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(((ProtectedArtifactPublicationReceipt)outcome.CoreResult).Outcomes[0].Result?.Succeeded)
                .IsEqualTo(expected: true);
            await Assert.That(Directory.EnumerateFiles(directory).Select(Path.GetFileName))
                .Contains("config.json");
            await Assert.That(Directory.EnumerateFiles(directory).Count()).IsEqualTo(1);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task SecretGeneratorDialogZeroesBuffersOnCancelAndNeverEmitsOsc52()
    {
        string source = """
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"5c11a8f3-8d95-4b23-b1dc-8e2f6308339e","revision":1},
             "project":{"id":"terminal.secret.dialog","name":"Secret Dialog","publisher":"example"},
             "applicationVersions":["1"],"entryPoints":["setup"],
             "configuration":{"type":"object","additionalProperties":false,
               "x-configurator":{"sensitivity":"public"},
               "properties":{"password":{"title":"Password","type":"string","minLength":16,"maxLength":128,
                 "x-configurator":{"sensitivity":"secret","detail":"basic",
                   "secret":{"kind":"password","acquisition":"local","generation":{"length":24}}}}}},
             "outputs":{"config.json":{"id":"config","format":"json","targetUpdateMode":"create","restartRequirement":"process",
               "projection":{"op":"object","members":{}}}}}
            """;
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(source)).Preparation);
        using DefinitionSecretGeneratorSession session = form.CreateSecretGeneratorSession(["password"])!;

        var dialog = new TerminalSecretGeneratorDialog(form, session);
        try
        {
            await Assert.That(dialog.X).IsEqualTo(Pos.Center());
            await Assert.That(dialog.Y).IsEqualTo(Pos.Center());
            await Assert.That(await dialog.PreviewCandidateAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            await Assert.That(dialog.PreviewBuffer.Count).IsGreaterThanOrEqualTo(24);
            string previewText = dialog.ExportAllVisibleText();
            await Assert.That(previewText).DoesNotContain("\x1b]52;");

            dialog.CancelAndClear();
            await Assert.That(dialog.PreviewBuffer.Count).IsEqualTo(0);
            await Assert.That(session.HasCandidate).IsFalse();
            await Assert.That(form.Snapshot().Values.ContainsKey("password")).IsFalse();

            await Assert.That(await dialog.PreviewCandidateAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            await Assert.That(dialog.PreviewBuffer.Count).IsGreaterThanOrEqualTo(24);
        }
        finally
        {
            dialog.Dispose();
        }
        await Assert.That(dialog.PreviewBuffer.Count).IsEqualTo(0);
        await Assert.That(form.Snapshot().Values.ContainsKey("password")).IsFalse();
    }
}
