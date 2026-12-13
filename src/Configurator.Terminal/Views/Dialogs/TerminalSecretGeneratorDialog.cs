namespace Configurator.Terminal.Views.Dialogs;

using System.ComponentModel;
using System.Text;
using Configurator.Core.Secrets;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.App;
using global::Terminal.Gui.Drawing;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>
/// Centered 80x24-compatible modal dialog backed by <see cref="DefinitionSecretGeneratorSession"/>.
/// Holds preview bytes only in an explicitly zeroized <see cref="TerminalSecretBuffer"/> and commits only on Apply.
/// </summary>
internal sealed class TerminalSecretGeneratorDialog : Dialog
{
    private readonly DefinitionFormModel _form;
    private readonly DefinitionSecretGeneratorSession _session;
    private readonly IApplication? _application;
    private readonly IClipboard? _clipboard;
    private readonly Action<Action>? _dispatch;
    private readonly TerminalSecretBuffer _previewBuffer;
    private SecretTextField PreviewField { get; }
    private readonly TerminalSecretOptionsEditor _options;
    private Button PreviewButton { get; }
    private Button RevealButton { get; }
    private Button CopyButton { get; }
    private Label StatusLabel { get; }
    private Button ApplyButton { get; }

    internal TerminalSecretGeneratorDialog(
        DefinitionFormModel form,
        DefinitionSecretGeneratorSession session,
        IApplication? application = null,
        IClipboard? clipboard = null,
        Action<Action>? dispatch = null)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(session);
        _form = form;
        _session = session;
        _application = application;
        _clipboard = clipboard;
        _dispatch = dispatch;
        _previewBuffer = new TerminalSecretBuffer(16384, urlSafeOnly: false);

        Title = TerminalStrings.Get(key: "SecretGeneratorTitle", locale: form.Locale);
        X = Pos.Center();
        Y = Pos.Center();
        Width = 72;
        Height = 19;

        _options = new TerminalSecretOptionsEditor(this, form, session, ApplyOptions);
        this.AddCaption(0, 5, Dim.Fill(), TerminalStrings.Get(key: "SecretPreviewLabel", locale: form.Locale));
        PreviewField = this.AddChild(new SecretTextField(_previewBuffer)
        {
            X = 0,
            Y = 6,
            Width = Dim.Fill(),
            Height = 1,
            ReadOnly = true
        });

        PreviewButton = this.AddChild(CreateBodyButton("SecretPreviewAction", x: 0, y: 8, () => _ = PreviewCandidateAsync()));
        RevealButton = this.AddChild(CreateBodyButton("ShowSecret", x: 16, y: 8, TogglePreviewVisibility));
        CopyButton = this.AddChild(CreateBodyButton("CopySecret", x: 32, y: 8, CopyPreviewToClipboard));

        StatusLabel = this.AddChild(new Label { X = 0, Y = 10, Width = Dim.Fill(), Height = 2 });

        ApplyButton = new Button { Text = TerminalStrings.Get(key: "DialogApply", locale: form.Locale), IsDefault = true };
        BindActions();
        _session.PropertyChanged += SessionChanged;
        SyncFromSession();
    }

    private void BindActions()
    {
        ApplyButton.Accepting += (_, args) =>
        {
            args.Handled = true;
            _ = ApplyAndCloseAsync();
        };
        AddButton(ApplyButton);
        this.AddDialogAction(TerminalStrings.Get(key: "DialogCancel", locale: _form.Locale), () =>
        {
            CancelAndClear();
            _application?.RequestStop(this);
        });
        _options.Bind(StatusLabel);
    }

    internal TerminalSecretBuffer PreviewBuffer => _previewBuffer;
    internal bool CanGenerate => _session.CanGenerate;
    internal bool CanApply => _session.CanApply;

    internal void ApplyOptions(SecretGenerationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        PreviewField.ClearSensitiveState();
        _session.UpdateOptions(options);
        SyncFromSession();
    }

    internal async Task<bool> PreviewCandidateAsync(CancellationToken cancellationToken = default)
    {
        PreviewField.ClearSensitiveState();
        DefinitionSecretOperationResult result = await _session.GeneratePreviewAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        DispatchUi(() =>
        {
            PreviewField.ClearSensitiveState();
            if (result.Succeeded && _session.HasCandidate)
            {
                string? value = _session.CopyPreview();
                if (!string.IsNullOrEmpty(value)) PreviewField.TryReplaceSensitiveInput(value);
                StatusLabel.Text = TerminalStrings.Get(key: "SecretGenerated", locale: _form.Locale);
            }
            else
            {
                StatusLabel.Text = TerminalDisplayText.SingleLine(TerminalStrings.Get(key: "SecretGenerationFailed", locale: _form.Locale) + " " + result.Code);
            }
            SyncFromSession();
        });
        return result.Succeeded;
    }

    internal async Task<bool> ApplyCandidateAsync(CancellationToken cancellationToken = default)
    {
        DefinitionSecretOperationResult result = await _session.ApplyAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        DispatchUi(() =>
        {
            PreviewField.ClearSensitiveState();
            StatusLabel.Text = TerminalDisplayText.SingleLine(result.Succeeded
                ? TerminalStrings.Get(key: "SecretApplied", locale: _form.Locale)
                : TerminalStrings.Get(key: "SecretGenerationFailed", locale: _form.Locale) + " " + result.Code);
            SyncFromSession();
        });
        return result.Succeeded;
    }

    internal void CancelAndClear()
    {
        PreviewField.ClearSensitiveState();
        _session.Cancel();
        StatusLabel.Text = TerminalStrings.Get(key: "Cancelled", locale: _form.Locale);
        SyncFromSession();
    }

    internal string ExportAllVisibleText()
    {
        var sb = new StringBuilder();
        CollectVisibleText(this, sb);
        return sb.ToString();
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            CancelAndClear();
            _application?.RequestStop(this);
            return true;
        }
        return base.OnKeyDown(key);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _session.PropertyChanged -= SessionChanged;
            PreviewField.ClearSensitiveState();
            _previewBuffer.Dispose();
        }
        base.Dispose(disposing);
    }

    private Button CreateBodyButton(string key, int x, int y, Action action)
    {
        var button = new Button
        {
            X = x,
            Y = y,
            Width = 15,
            Height = 1,
            Text = TerminalStrings.Get(key: key, locale: _form.Locale),
            BorderStyle = LineStyle.None,
            ShadowStyle = null
        };
        button.Accepting += (_, args) =>
        {
            args.Handled = true;
            action();
        };
        return button;
    }

    private async Task ApplyAndCloseAsync()
    {
        if (await ApplyCandidateAsync().ConfigureAwait(continueOnCapturedContext: false))
            DispatchUi(() => _application?.RequestStop(this));
    }

    private void TogglePreviewVisibility()
    {
        if (_previewBuffer.Count == 0) return;
        PreviewField.SetRevealed(!PreviewField.IsRevealed);
        RevealButton.Text = TerminalStrings.Get(key: PreviewField.IsRevealed ? "HideSecret" : "ShowSecret", locale: _form.Locale);
    }

    private void CopyPreviewToClipboard()
    {
        IClipboard? clipboard = OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
            ? null
            : _clipboard ?? _application?.Clipboard;
        StatusLabel.Text = TerminalStrings.Get(
            key: PreviewField.TryCopy(clipboard) ? "SecretCopied" : "SecretClipboardUnavailable",
            locale: _form.Locale);
    }

    private void SessionChanged(object? sender, PropertyChangedEventArgs args) =>
        DispatchUi(SyncFromSession);

    private void SyncFromSession()
    {
        _options.Refresh();
        PreviewButton.Enabled = _session.CanGenerate;
        RevealButton.Enabled = _previewBuffer.Count > 0;
        RevealButton.Text = TerminalStrings.Get(key: PreviewField.IsRevealed ? "HideSecret" : "ShowSecret", locale: _form.Locale);
        CopyButton.Enabled = _previewBuffer.Count > 0;
        ApplyButton.Enabled = _session.CanApply;
    }

    private void DispatchUi(Action action)
    {
        if (_dispatch is not null)
        {
            _dispatch(action);
            return;
        }
        if (_application is { Initialized: true })
        {
            _application.Invoke(action);
            return;
        }
        action();
    }

    private static void CollectVisibleText(View root, StringBuilder sb)
    {
        foreach (View child in root.SubViews)
        {
            if (child is Label or Button or TextField && child is not SecretTextField)
                sb.AppendLine(child.Text);
            if (child.SubViews.Count > 0)
                CollectVisibleText(child, sb);
        }
    }
}
