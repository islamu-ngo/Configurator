namespace Configurator.Terminal.Views.Windows;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Lifetime;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Views.Controls;
using Configurator.Terminal.Views.Dialogs;
using global::Terminal.Gui.App;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Handles masked controls, explicit copy and generation with cancellable secret input.</summary>
internal sealed class TerminalWorkbenchSecrets(TerminalWindow host, IApplication application,
    TerminalArtifactOperation operation, TerminalEditorNavigation navigation, TerminalSecretBuffer secret)
{
    private TerminalFieldEditor.Slot? CurrentSlot => navigation.Current;
    private Task _secretCompletion = Task.CompletedTask;
    private Action? _retireSecretInput;
    private Action? _retireSecretGenerator;
    internal Task SecretCompletion => _secretCompletion;

    internal void ToggleSecretVisibility()
    {
        if (!host.Controls.Editor.Masked.Visible || secret.Count == 0) return;
        host.Editing.UpdateInputs(() => host.MaskedInput.SetRevealed(!host.MaskedInput.IsRevealed));
        host.Controls.Editor.RevealSecret.Text = host.LocalizedText(host.Controls.Editor.Masked.IsRevealed ? "HideSecret" : "ShowSecret");
        host.Controls.Editor.Masked.SetFocus();
    }

    internal void CopySecret()
    {
        if (!host.Controls.Editor.Masked.Visible) return;
        host.Status(host.Controls.Editor.Masked.TryCopy(NativeClipboard()) ? "SecretCopied" : "SecretClipboardUnavailable");
    }

    private IClipboard? NativeClipboard() => OperatingSystem.IsLinux() &&
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
        ? null : application.Clipboard;

    internal void ClearSecretDialog()
    {
        _retireSecretInput?.Invoke();
        _retireSecretGenerator?.Invoke();
    }

    private void RunSecretInput(Dialog dialog, SecretTextField field)
    {
        _retireSecretInput = () =>
        {
            field.ClearSensitiveState();
            application.RequestStop(dialog);
        };
        try { application.Run(dialog); }
        finally { _retireSecretInput = null; }
    }

    internal void OpenSecretGenerator()
    {
        if (host.TooSmall || CurrentSlot is null || !host.CommitField()) return;
        DefinitionPath path = TerminalFieldEditor.EditLocation(CurrentSlot, navigation.ItemIndex);
        using DefinitionSecretGeneratorSession? session = operation.Form.CreateSecretGeneratorSession(path);
        if (session is null) return;
        using var dialog = new TerminalSecretGeneratorDialog(operation.Form, session, application, NativeClipboard());
        _retireSecretGenerator = () =>
        {
            dialog.CancelAndClear();
            application.RequestStop(dialog);
        };
        try { application.Run(dialog); }
        finally
        {
            dialog.CancelAndClear();
            _retireSecretGenerator = null;
        }
        if (!host.Lifetime.IsInteractive) return;
        host.ShowField();
        host.FocusInput();
    }

    internal void GenerateSecret()
    {
        if (CurrentSlot is null || !host.CommitField()) return;
        DefinitionPath path = TerminalFieldEditor.EditLocation(CurrentSlot, navigation.ItemIndex);
        if (!operation.Form.CanGenerateSecret(path)) return;
        DefinitionSecretSpecification? policy = (CurrentSlot.IsList ? CurrentSlot.Schema.Items : CurrentSlot.Schema)?.Secret;
        char[] input = [];
        if (policy is { Kind: DefinitionSecretKind.PasswordHash or DefinitionSecretKind.Digest, Generation.Input: DefinitionSecretInput.Entered })
        {
            using var buffer = new TerminalSecretBuffer(65536, urlSafeOnly: false);
            using var dialog = new Dialog { Title = host.LocalizedText("SecretDerivationInput"), Width = Dim.Percent(90), Height = 9 };
            var field = new SecretTextField(buffer) { X = 1, Y = 1, Width = Dim.Fill(2) };
            bool accepted = false;
            var accept = host.Buttons.Create("GenerateSecret", x: 1, y: 3, () => { accepted = true; application.RequestStop(dialog); });
            var cancel = host.Buttons.Create("Close", x: 49, y: 3, () => application.RequestStop(dialog));
            var notice = new Label { X = 1, Y = 5, Width = Dim.Fill(2), Height = 2 };
            field.InputRejected += (_, _) => notice.Text = host.LocalizedText("SecretInputLimit");
            Button? reveal = null;
            reveal = host.Buttons.Create("ShowSecret", x: 25, y: 3, () =>
            {
                field.SetRevealed(!field.IsRevealed);
                reveal!.Text = host.LocalizedText(field.IsRevealed ? "HideSecret" : "ShowSecret");
            });
            dialog.Add(field, accept, reveal, cancel, notice);
            RunSecretInput(dialog, field);
            if (!accepted) return;
            input = buffer.CopyCharacters();
        }
        _secretCompletion = GenerateSecretAsync(path, input);
        TerminalWorkbenchLifetime.Observe(_secretCompletion);
    }

    internal async Task GenerateSecretAsync(DefinitionPath path, char[]? input = null)
    {
        input ??= [];
        try
        {
            host.Status("SecretGenerating");
            DefinitionSecretOperationResult result = await operation.Form.GenerateSecretAsync(path, input,
                cancellationToken: host.Lifetime.SecretToken).ConfigureAwait(continueOnCapturedContext: true);
            long revision = operation.Form.InputRevision;
            host.Lifetime.DispatchToOwner(window =>
            {
                if (window.Operation.Form.InputRevision != revision || window.Operation.Form.SecretOperation.IsRunning) return;
                window.ShowField();
                window.Status(result.Succeeded ? "SecretGenerated" : "SecretGenerationFailed");
                if (!result.Succeeded) window.Controls.Footer.Status.Text += " " + result.Code;
                if (result.Succeeded && result.HasGeneratedPassword) window.Secrets.ShowGeneratedPassword();
                window.FocusInput();
            });
        }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(input.AsSpan())); }
    }

    private void ShowGeneratedPassword()
    {
        string? password = operation.Form.CopyGeneratedPassword();
        if (password is null) return;
        using var buffer = new TerminalSecretBuffer(4096, urlSafeOnly: false);
        using var dialog = new Dialog { Title = host.LocalizedText("GeneratedPassword"), Width = Dim.Percent(90), Height = 10 };
        var field = new SecretTextField(buffer) { X = 1, Y = 1, Width = Dim.Fill(2), ReadOnly = true };
        field.TryReplaceSensitiveInput(password);
        var notice = new Label { X = 1, Y = 5, Width = Dim.Fill(2), Height = 2, Text = host.LocalizedText("GeneratedPasswordNotice") };
        Button? reveal = null;
        reveal = host.Buttons.Create("ShowSecret", x: 1, y: 3, () =>
        {
            field.SetRevealed(!field.IsRevealed);
            reveal!.Text = host.LocalizedText(field.IsRevealed ? "HideSecret" : "ShowSecret");
        });
        var copy = host.Buttons.Create("CopySecret", x: 25, y: 3, () => notice.Text = host.LocalizedText(
            field.TryCopy(NativeClipboard()) ? "SecretCopied" : "SecretClipboardUnavailable"));
        var close = host.Buttons.Create("Close", x: 49, y: 3, () => application.RequestStop(dialog));
        dialog.Add(field, reveal, copy, close, notice);
        try { RunSecretInput(dialog, field); }
        finally
        {
            field.ClearSensitiveState();
            operation.Form.DismissSecretResult();
        }
    }
}
