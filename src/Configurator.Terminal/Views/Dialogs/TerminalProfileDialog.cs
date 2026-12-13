namespace Configurator.Terminal.Views.Dialogs;

using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.App;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Native commands over form-owned custody; no decrypted answer or artifact preview channel.</summary>
internal sealed class TerminalProfileDialog : Dialog
{
    private readonly DefinitionFormModel _form;
    private readonly TerminalProfileCommands _commands;
    private readonly Action<Action> _dispatch;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TerminalSecretBuffer _passphrase = new(ProfileContainerPolicy.MaximumPassphraseUtf8Bytes, urlSafeOnly: false);
    private readonly TerminalSecretBuffer _confirmation = new(ProfileContainerPolicy.MaximumPassphraseUtf8Bytes, urlSafeOnly: false);
    private Label StatusLabel { get; }
    private Button CloseButton { get; }
    private readonly List<View> _inputs = [];
    private bool _closed;

    internal TerminalProfileDialog(Configurator.Core.Definitions.Definition release, DefinitionFormModel form, IApplication? application = null,
        Func<string, IProfileVaultStore>? stores = null, IOsKeyringProvider? keyring = null,
        Action<Action>? dispatch = null)
    {
        _form = form;
        _commands = new TerminalProfileCommands(this, form, new DefinitionProfileActions(release, form),
            stores ?? (root => new LocalProfileVaultStore(root)), keyring ?? new OsKeyringProvider(),
            passphrase: _passphrase, confirmation: _confirmation);
        _dispatch = dispatch ?? (application is null ? action => action() : application.Invoke);
        Title = TextFor("Profiles");
        X = Pos.Center(); Y = Pos.Center(); Width = Dim.Fill(2); Height = Dim.Fill(2);
        Body = new View { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        Body.ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
        Add(Body);
        Pos policyBottom = AddLabel("ProfilePolicy", 0, fullWidth: true);
        StoreRoot = Input("ProfileStore", policyBottom + 1);
        Revision = Input("ProfileRevision", Pos.Bottom(StoreRoot), "0");
        Recipient = Input("ProfileRecipient", Pos.Bottom(Revision), "0");
        TrustedDigest = Input("ProfileDigest", Pos.Bottom(Recipient));
        DeviceId = Input("ProfileDeviceId", Pos.Bottom(TrustedDigest));
        Passphrase = new SecretTextField(_passphrase) { X = 33, Y = Pos.Bottom(DeviceId), Width = Dim.Fill(), Height = 1 };
        Confirmation = new SecretTextField(_confirmation) { X = 33, Y = Pos.Bottom(Passphrase), Width = Dim.Fill(), Height = 1 };
        AddLabel("ProfilePassphrase", Passphrase.Y); AddLabel("ProfileConfirmation", Confirmation.Y);
        Body.Add(Passphrase, Confirmation);
        _inputs.AddRange([Passphrase, Confirmation]);
        ArtifactId = Input("ProfileArtifact", Pos.Bottom(Confirmation), form.EligibleArtifacts.Count == 0 ? "" : form.EligibleArtifacts[0].Id);
        TargetPath = Input("ProfileTargetPath", Pos.Bottom(ArtifactId));
        RetirePath = Input("ProfileRetirePath", Pos.Bottom(TargetPath));
        StatusLabel = AddRecoveryControls();
        Button replace = AddRetirementButton(AddCommands());
        CloseButton = AddTargetAndCloseButtons(replace, application);
        TrackFocus();
    }

    private Label AddRecoveryControls()
    {
        Pos recoveryBottom = AddLabel("ProfileRecoveryWarning", Pos.Bottom(RetirePath) + 1, fullWidth: true);
        var device = new Button { X = 0, Y = recoveryBottom + 1, Text = TextFor("ProfilePortable") };
        device.Accepting += (_, args) =>
        {
            args.Handled = true;
            _commands.Device = !_commands.Device;
            device.Text = TextFor(_commands.Device ? "ProfileDevice" : "ProfilePortable");
        };
        var acknowledge = new Button { X = 0, Y = Pos.Bottom(device) + 1, Text = TextFor("ProfileAcknowledge") };
        acknowledge.Accepting += (_, args) =>
        {
            args.Handled = true;
            _commands.Acknowledged = !_commands.Acknowledged;
            acknowledge.Text = TextFor("ProfileAcknowledge") + (_commands.Acknowledged ? " [X]" : " [ ]");
        };
        Body.Add(device, acknowledge); _inputs.AddRange([device, acknowledge]);
        return Body.AddChild(new Label { X = 0, Y = Pos.Bottom(acknowledge) + 1, Width = Dim.Fill(), Height = Dim.Auto(DimAutoStyle.Text, 1) });
    }

    private Pos AddCommands()
    {
        Pos commandRow = Pos.Bottom(StatusLabel) + 1;
        foreach ((string key, Func<CancellationToken, Task<string>> command) in
            new (string, Func<CancellationToken, Task<string>>)[]
        {
            ("ProfileList", (Func<CancellationToken, Task<string>>)_commands.ListAsync),
            ("ProfileOpen", _commands.OpenAsync),
            ("ProfileCompare", _commands.CompareAsync),
            ("ProfileSaveBlind", token => _commands.SaveAsync(ProfileProtectionMode.ImportUpgradeOnly, upgrade: false, token)),
            ("ProfileSaveInspectable", token => _commands.SaveAsync(ProfileProtectionMode.InspectableEncrypted, upgrade: false, token)),
            ("ProfileSaveComparison", _commands.SaveComparisonAsync),
            ("ProfileUpgrade", token => _commands.SaveAsync(ProfileProtectionMode.ImportUpgradeOnly, upgrade: true, token)),
            ("ProfileCheckRecovery", _commands.CheckRecoveryAsync)
        })
        {
            var button = new Button { X = 0, Y = commandRow, Text = TextFor(key) };
            button.Accepting += (_, args) => { args.Handled = true; Start(command); };
            Body.Add(button); _inputs.Add(button);
            commandRow = Pos.Bottom(button) + 1;
        }
        return commandRow;
    }

    private Button AddRetirementButton(Pos commandRow)
    {
        var replace = new Button { X = 0, Y = commandRow, Text = TextFor("ProfileRetire") };
        DefinitionPath? pendingRetirement = null;
        replace.Accepting += (_, args) =>
        {
            args.Handled = true;
            if (!Completion.IsCompleted) return;
            DefinitionPath path;
            try { path = DefinitionPath.Parse(RetirePath.Text); }
            catch (DefinitionException) { StatusLabel.Text = TextFor("ProfileRetirePath"); return; }
            if (pendingRetirement is null || !pendingRetirement.Equals(path))
            {
                pendingRetirement = path;
                StatusLabel.Text = TextFor("ProfileRetireConfirm");
                return;
            }
            pendingRetirement = null;
            StatusLabel.Text = TextFor("ProfileResult") + " " +
                _form.ReplaceRetainedProfileValue(path, null, confirmed: true);
        };
        Body.Add(replace); _inputs.Add(replace);
        return replace;
    }

    private Button AddTargetAndCloseButtons(Button replace, IApplication? application)
    {
        var target = new Button { X = 0, Y = Pos.Bottom(replace) + 1, Text = TextFor("ProfileTarget") };
        target.Accepting += (_, args) =>
        {
            args.Handled = true;
            if (!Completion.IsCompleted) return;
            if (_form.Profile is not null) { Start(_commands.SaveHeldTargetAsync); return; }
            TargetOutputRequested = true;
            Retire();
            application?.RequestStop(this);
        };
        Body.Add(target); _inputs.Add(target);
        Button close = Body.AddChild(new Button { X = 0, Y = Pos.Bottom(target) + 1, Text = TextFor("DialogCancel") });
        close.Accepting += (_, args) => { args.Handled = true; Retire(); application?.RequestStop(this); };
        return close;
    }

    private void TrackFocus()
    {
        Body.SubViewsLaidOut += (_, _) =>
        {
            int height = CloseButton.Frame.Bottom + 1;
            if (Body.GetContentHeight() != height) Body.SetContentHeight(height);
            RevealFocusedControl();
        };
        StoreRoot.SetFocus();
        Body.FocusedChanged += (_, _) => RevealFocusedControl();
    }

    private void RevealFocusedControl()
    {
        if (Body.Focused is not { } focused || focused.Frame.Height == 0) return;
        int top = Body.Viewport.Y;
        if (focused.Frame.Top < top) top = focused.Frame.Top;
        else if (focused.Frame.Bottom > Body.Viewport.Bottom) top = focused.Frame.Bottom - Body.Viewport.Height;
        if (top != Body.Viewport.Y) Body.ScrollVertical(top - Body.Viewport.Y);
    }

    internal View Body { get; }
    internal TextField StoreRoot { get; }
    internal TextField Revision { get; }
    internal TextField Recipient { get; }
    internal TextField TrustedDigest { get; }
    internal TextField DeviceId { get; }
    internal TextField ArtifactId { get; }
    internal TextField TargetPath { get; }
    internal TextField RetirePath { get; }
    internal SecretTextField Passphrase { get; }
    internal SecretTextField Confirmation { get; }
    internal Task Completion { get; private set; } = Task.CompletedTask;
    internal string StatusText => StatusLabel.Text;
    internal ProfileRecoveryReference? RecoveryReference => _commands.RecoveryReference;
    internal ProtectedArtifactCommitResult? LastTargetReceipt => _commands.LastTargetReceipt;
    internal bool TargetOutputRequested { get; private set; }

    private string TextFor(string key) => TerminalStrings.Get(key: key, locale: _form.Locale);
    private Pos AddLabel(string key, Pos row, bool fullWidth = false) =>
        Body.AddCaption(0, row, fullWidth ? Dim.Fill() : 32, TextFor(key),
            height: fullWidth ? Dim.Auto(DimAutoStyle.Text) : 1);

    private TextField Input(string key, Pos row, string text = "")
    {
        AddLabel(key, row);
        var input = new TextField { X = 33, Y = row, Width = Dim.Fill(), Height = 1, Text = text };
        Body.Add(input); _inputs.Add(input);
        return input;
    }

    private void Start(Func<CancellationToken, Task<string>> command)
    {
        if (_closed || !Completion.IsCompleted) return;
        foreach (View input in _inputs) input.Enabled = false;
        StatusLabel.Text = TextFor("ProfileWorking");
        Completion = ExecuteAsync(command);
    }

    private async Task ExecuteAsync(Func<CancellationToken, Task<string>> command)
    {
        string result;
        try { result = await command(_lifetime.Token).ConfigureAwait(continueOnCapturedContext: false); }
        catch (ProfileException exception) { result = exception.Code.ToString(); }
        catch (ProfileRecoveryException exception) { result = exception.Failure.ToString(); }
        catch (ProfileVaultStoreException exception) { result = exception.Status.ToString(); }
        catch (OsKeyringException exception) { result = exception.Status.ToString(); }
        catch (OperationCanceledException) { result = "Cancelled"; }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or FormatException or
            IOException or UnauthorizedAccessException)
        {
            // Containment reason: Report dialog request and file-access failures without exposing a passphrase or path.
            result = "InvalidRequest";
        }
        finally { _passphrase.Clear(); _confirmation.Clear(); }
        if (_closed) return;
        _dispatch(() =>
        {
            if (_closed) return;
            Passphrase.ClearSensitiveState(); Confirmation.ClearSensitiveState();
            foreach (View input in _inputs) input.Enabled = true;
            StatusLabel.Text = TextFor("ProfileResult") + " \u2068" + result + "\u2069";
            StoreRoot.SetFocus();
        });
    }

    internal void Retire()
    {
        if (_closed) return;
        _closed = true;
        _lifetime.Cancel();
        Passphrase.ClearSensitiveState(); Confirmation.ClearSensitiveState();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Retire(); _passphrase.Dispose(); _confirmation.Dispose();
            if (Completion.IsCompleted) _lifetime.Dispose();
            else _ = Completion.ContinueWith(_ => _lifetime.Dispose(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        base.Dispose(disposing);
    }
}
