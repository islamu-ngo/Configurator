namespace Configurator.Desktop.NativeHost;

using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Core.Profiles;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task ProfilesAsync(MainWindow window, DesktopShellViewModel shell, string directory)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        const string secret = "synthetic-native-held-profile-secret";
        const string passphrase = "synthetic-native-profile-passphrase";
        byte[] definition = Encoding.UTF8.GetBytes("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"7de66880-f9cc-4eb3-a442-ddc9aaeed036","revision":1},
             "project":{"id":"native-profile","name":"Synthetic profile"},"applicationVersions":["1"],
             "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}},
             "configuration":{"type":"object","additionalProperties":false,"required":["token"],
               "properties":{"token":{"type":"string","title":"Profile token",
                 "x-configurator":{"sensitivity":"secret"}}}},
             "outputs":{"profile.json":{"id":"config","format":"json","bindings":{"/token":{"scope":"root","path":"/token"}}}}}
            """);
        _currentCheck = "D31-profile-library-custody";
        Require(await AdmitNextFixtureAsync(shell, definition).ConfigureAwait(continueOnCapturedContext: true), "profile-definition-load");
        Require(shell.Workspace.Form!.SelectLocale(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
            "profile-locale");
        TextBox secretInput = Input<TextBox>(window, "Profile token");
        Require(secretInput.PasswordChar != '\0', "profile-secret-editor-unmasked");
        secretInput.Text = secret;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        byte[] payload = ProfilePayloadCodec.Serialize(shell.Workspace.Profiles!.Target,
            shell.Workspace.Form!.Snapshot(), ProfileProtectionMode.ImportUpgradeOnly,
            profileId: Guid.Parse("55555555-5555-4555-8555-555555555555"),
            snapshotId: Guid.Parse("66666666-6666-4666-8666-666666666666"), definitionSource: "local", environmentContext: "synthetic");
        byte[] material = Encoding.UTF8.GetBytes(passphrase);
        byte[] container;
        using (var codec = new NativeProfileContainerCodec())
        {
            try
            {
                container = await codec.SealAsync(payload, [material]).ConfigureAwait(continueOnCapturedContext: true);
                using UnlockedProfile opened = await codec.OpenAsync(container, 0, material).ConfigureAwait(continueOnCapturedContext: true);
                Require(opened.Mode == ProfileProtectionMode.ImportUpgradeOnly, "profile-mode");
                bool refused = false;
                try { _ = ProfilePayloadCodec.InspectAnswers(opened); }
                catch (ProfileException exception) { refused = exception.Code == ProfileFailureCode.ModeRestricted; }
                Require(refused, "profile-inspection-disclosed");
                using JsonDocument baseline = JsonDocument.Parse(
                    CompareBaselineCodec.Serialize(CompareBaselineCodec.Create(opened)));
                Require(!baseline.RootElement.GetRawText().Contains(secret, StringComparison.Ordinal),
                    "profile-comparison-disclosed");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(payload);
                CryptographicOperations.ZeroMemory(material);
            }
        }
        string storeDirectory = Path.Combine(path1: directory, path2: "profiles");
        Directory.CreateDirectory(storeDirectory);
        File.SetUnixFileMode(storeDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var store = new LocalProfileVaultStore(storeDirectory);
        try
        {
            var saved = await store.SaveAsync(profileId: Guid.Parse("55555555-5555-4555-8555-555555555555"),
                snapshotId: Guid.Parse("66666666-6666-4666-8666-666666666666"), ProfileFileKind.Encrypted, container).ConfigureAwait(continueOnCapturedContext: true);
            Require(saved.Outcomes.Count == 1 && saved.Outcomes[0].Result?.InstallationEstablished == true,
                "profile-store-not-installed");
        }
        finally { CryptographicOperations.ZeroMemory(container); }
        Pass();

        _currentCheck = "D32-profile-controls-focus";
        shell.Profiles.Directory = storeDirectory;
        await shell.Profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Profiles.Revisions.Count == 1, "profile-discovery-empty");
        shell.Profiles.SelectedRevision = shell.Profiles.Revisions.Single();
        await shell.Profiles.RecipientRosterCompletion.ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Profiles.RecipientOptions.Count == 1, "profile-recipient-list");
        shell.Profiles.SelectedRecipient = shell.Profiles.RecipientOptions[0];
        shell.Navigation.Layout.OpenCommand.Execute(null);
        shell.OpenSavedProfileTaskCommand.Execute(null);
        ProfileWorkspaceView view = await ProfileViewAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        TextBox password = view.GetNamedControl<TextBox>("ProfilePassphrase");
        TextBox confirmation = view.GetNamedControl<TextBox>("ProfileConfirmation");
        Require(password.PasswordChar != '\0' && confirmation.PasswordChar != '\0', "profile-password-unmasked");
        password.Text = passphrase;
        confirmation.Text = passphrase;
        Require(password.Focus(), "profile-focus-refused");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(password.IsFocused, "profile-focus-missing");
        await CaptureAsync(window, "profile-open-masked").ConfigureAwait(continueOnCapturedContext: true);
        var discardRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirm = shell.ConfirmWorkspaceDiscard ??
            throw new InvalidOperationException("profile-confirmation-unavailable");
        shell.ConfirmWorkspaceDiscard = token =>
        {
            Task<bool> pending = confirm(token);
            discardRequested.TrySetResult();
            return pending;
        };
        try
        {
            Task opening = ProfileActionAsync(view, shell, "ProfileOpen", () => shell.Profiles.Status == "profile-opened");
            await discardRequested.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            var discard = window.GetVisualDescendants().OfType<Button>().Single(button =>
                button.IsEffectivelyVisible && Equals(objA: button.Content, objB: shell.Workspace.Strings["DiscardWorkspace"]));
            discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await opening.ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { shell.ConfirmWorkspaceDiscard = confirm; }
        Require(string.IsNullOrEmpty(password.Text) && string.IsNullOrEmpty(confirmation.Text),
            "profile-credential-not-retired");
        Require(shell.Profiles.HasProfile && shell.Profiles.RetainedSlots.Count == 1,
            "profile-open-custody-focus");
        Require(!shell.Workspace.Form!.Snapshot().Values.Values.Any(value =>
            value.GetRawText().Contains(secret, StringComparison.Ordinal)), "profile-snapshot-disclosed");
        foreach (string stage in new[] { "open", "review", "settings" })
        {
            if (stage == "review") shell.Navigation.Layout.ReviewCommand.Execute(null);
            if (stage == "settings")
            {
                shell.Navigation.Layout.SettingsCommand.Execute(null);
                shell.Navigation.Layout.SettingsNavigation.SelectedSettingsSection = shell.Navigation.Layout.SettingsNavigation.SettingsSections.Single(
                    section => section.Id == DesktopSettingsSectionId.PrivacyAndHost);
            }
            if (stage == "open") shell.Navigation.Layout.OpenCommand.Execute(null);
            if (stage != "review")
            {
                view = await ProfileViewAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                password = view.GetNamedControl<TextBox>("ProfilePassphrase");
                Require(password.PasswordChar != '\0' && password.Focus(), "profile-stage-masking-focus");
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                Require(password.IsFocused, "profile-stage-focus");
                var mode = view.GetVisualDescendants().OfType<TextBlock>()
                    .Where(label => label.IsEffectivelyVisible).Select(label => label.Text).ToArray();
                Require(mode.Contains(shell.Workspace.Strings["ProfileModeImportUpgradeOnly"]) &&
                    !mode.Contains(nameof(ProfileProtectionMode.ImportUpgradeOnly)), "profile-mode-description");
                var retained = view.GetNamedControl<ListBox>("ProfileRetainedSlots");
                var retainedText = retained.GetVisualDescendants().OfType<TextBlock>()
                    .Where(label => label.IsEffectivelyVisible).Select(label => label.Text).ToArray();
                Require(retainedText.Contains(shell.Profiles.RetainedSlots.Single().Path) &&
                    retainedText.Contains(shell.Workspace.Strings["ProfileSlotHeld"]) &&
                    !mode.Any(text => text is not null &&
                        (text.StartsWith("BlindSecretSlot {", StringComparison.Ordinal) ||
                         text.StartsWith("ProfileDeltaSummary {", StringComparison.Ordinal) ||
                         text.StartsWith("DefinitionSchemaDelta {", StringComparison.Ordinal))),
                    "profile-findings-rendering");
            }
            else
            {
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                Require(!window.GetVisualDescendants().OfType<ProfileWorkspaceView>()
                    .Any(profileView => profileView.IsEffectivelyVisible), "profile-settings-leaked-to-review");
            }
            foreach (Control control in window.GetLogicalDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible))
            {
                Require(!(AutomationProperties.GetName(control) ?? "").Contains(secret, StringComparison.Ordinal)
                    && !(AutomationProperties.GetHelpText(control) ?? "").Contains(secret, StringComparison.Ordinal),
                    "profile-automation-disclosed");
                if (control is TextBlock text)
                    Require(!(text.Text ?? "").Contains(secret, StringComparison.Ordinal), "profile-text-disclosed");
                if (control is TextBox input)
                    Require(!(input.Text ?? "").Contains(secret, StringComparison.Ordinal), "profile-editor-disclosed");
            }
            await CaptureAsync(window, "profile-" + stage + "-held").ConfigureAwait(continueOnCapturedContext: true);
        }
        confirmation = view.GetNamedControl<TextBox>("ProfileConfirmation");
        Require(confirmation.IsEffectivelyVisible && password.IsEffectivelyVisible, "profile-settings-entry-unavailable");
        password.Text = passphrase;
        confirmation.Text = passphrase;
        shell.Navigation.Layout.ConfigureCommand.Execute(null);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(string.IsNullOrEmpty(password.Text) && string.IsNullOrEmpty(confirmation.Text),
            "profile-settings-hide-retained-credentials");

        shell.Navigation.Layout.SettingsCommand.Execute(null);
        shell.Navigation.Layout.SettingsNavigation.SelectedSettingsSection = shell.Navigation.Layout.SettingsNavigation.SettingsSections.Single(
            section => section.Id == DesktopSettingsSectionId.PrivacyAndHost);
        view = await ProfileViewAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        string recoveryDirectory = Path.Combine(path1: storeDirectory, path2: "recovery");
        Directory.CreateDirectory(recoveryDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await VerifySavedProfileRecoveryAsync(view, shell, directory: recoveryDirectory, passphrase: passphrase).ConfigureAwait(continueOnCapturedContext: true);
        Pass();

        _currentCheck = "D33-profile-protected-target";
        string target = Path.Combine(path1: directory, path2: "profile-target.json");
        Review(window, shell);
        shell.Publisher.OutputDirectory = directory;
        shell.Publisher.FileName = "profile-target.json";
        Require(!window.GetNamedControl<Button>("SaveSelection").IsEffectivelyEnabled,
            "profile-target-save-before-prepare");
        await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Publisher.CanSaveSelection && !File.Exists(target) && shell.Publisher.Preparation is null,
            "profile-target-prepare-wrote-or-exposed-output");
        await SaveProfileReviewOutputAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Publisher.LatestPublication is { IsSettled: true } installed &&
            installed.Outcomes.Single().Result is { Succeeded: true }, "profile-target-installation-unreported");
        Require(File.Exists(target), "profile-target-missing");
        using (JsonDocument result = JsonDocument.Parse(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)))
            Require(result.RootElement.GetProperty("token").GetString() == secret, "profile-target-value");
        Require(File.GetUnixFileMode(target) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
            "profile-target-permissions");
        byte[] original = await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Require(shell.Publisher.CanSaveSelection, "profile-target-reprepare");
            await SaveProfileReviewOutputAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require((await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(original), "profile-target-overwritten");
            Require(shell.Publisher.LatestPublication is { IsSettled: true } conflict &&
                conflict.Outcomes.Single().Result is { Status: ProtectedArtifactStatus.TargetExists },
                "profile-target-conflict-unreported");
        }
        finally { CryptographicOperations.ZeroMemory(original); }
        await CaptureAsync(window, "profile-protected-target").ConfigureAwait(continueOnCapturedContext: true);
        Pass();

        async Task SaveProfileReviewOutputAsync()
        {
            // Readiness is consumed before the writer starts; only command
            // settlement proves the physical receipt is available.
            Click(window.GetNamedControl<Button>("SaveSelection"));
            await shell.Publisher.SaveSelectionCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    // Intentional reset between independent synthetic scenarios. D32 exercises the real
    // confirmation and its focus behavior separately, with a dirty workspace.
    private static async Task<bool> AdmitNextFixtureAsync(DesktopShellViewModel shell, ReadOnlyMemory<byte> fixture)
    {
        var confirm = shell.ConfirmWorkspaceDiscard;
        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: true);
        try { return await shell.Loader.LoadDefinitionBytesAsync(fixture).ConfigureAwait(continueOnCapturedContext: true); }
        finally { shell.ConfirmWorkspaceDiscard = confirm; }
    }

    private static async Task<ProfileWorkspaceView> ProfileViewAsync(MainWindow window)
    {
        window.UpdateLayout();
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var shell = (DesktopShellViewModel)window.DataContext!;
        Control[] owners = window.GetLogicalDescendants().OfType<Control>().Where(control =>
            shell.Navigation.Layout.Stage switch
            {
                DesktopWorkspaceStage.Open => control is DefinitionLoaderView,
                DesktopWorkspaceStage.Review => control is ArtifactPublicationView,
                DesktopWorkspaceStage.Settings => control is SettingsWorkspaceView,
                _ => false
            }).ToArray();
        Require(owners.Length == 1 && owners[0].IsVisible, "profile-stage-owner");
        ProfileWorkspaceView[] visible = owners[0].GetVisualDescendants().OfType<ProfileWorkspaceView>()
            .Where(view => view.IsEffectivelyVisible).ToArray();
        Require(visible.Length != 0, "profile-view-missing");
        Require(visible.Length == 1, "profile-view-ambiguous");
        ProfileWorkspaceView view = visible[0];
        Require(view.IsEffectivelyVisible, "profile-view-hidden");
        view.GetNamedControl<Expander>("ProfileDisclosure").IsExpanded = true;
        window.UpdateLayout();
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        return view;
    }

    private static async Task ProfileActionAsync(ProfileWorkspaceView view, DesktopShellViewModel shell,
        string label, Func<bool> finished)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (finished()) completion.TrySetResult();
        }
        shell.Profiles.PropertyChanged += Changed;
        try
        {
            Button button = view.GetLogicalDescendants().OfType<Button>().Single(button =>
                Equals(objA: button.Content, objB: shell.Workspace.Strings[label]));
            Require(button.IsEffectivelyEnabled, "profile-action-unavailable");
            button.Focus();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (finished()) completion.TrySetResult();
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { shell.Profiles.PropertyChanged -= Changed; }
    }
}
