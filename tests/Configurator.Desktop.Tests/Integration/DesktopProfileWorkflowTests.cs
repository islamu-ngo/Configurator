namespace Configurator.Desktop.Tests;

using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Profiles;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Tests.ViewModels;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;

/// <summary>Native Linux workflow evidence; other host qualification is separate.</summary>
[NotInParallel]
internal sealed partial class DesktopProfileWorkflowTests
{
    [Test]
    public async Task LeavingPrivacySettingsClearsUnsubmittedProfileCredentials()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The profile settings fixture did not load.");
                shell.Navigation.Layout.SettingsCommand.Execute(null);
                var privacy = shell.Navigation.Layout.SettingsNavigation.SettingsSections.Single(
                    section => section.Id == DesktopSettingsSectionId.PrivacyAndHost);
                shell.Navigation.Layout.SettingsNavigation.SelectedSettingsSection = privacy;
                shell.ProfileTaskExpanded = true;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var profile = window.GetVisualDescendants().OfType<ProfileWorkspaceView>()
                    .Single(view => view.IsEffectivelyVisible);
                var passphrase = profile.GetNamedControl<TextBox>("ProfilePassphrase");
                var confirmation = profile.GetNamedControl<TextBox>("ProfileConfirmation");
                passphrase.Text = Guid.NewGuid().ToString("N");
                confirmation.Text = passphrase.Text;
                bool entered = passphrase.IsEffectivelyVisible && confirmation.IsEffectivelyVisible;

                shell.Navigation.Layout.ConfigureCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                bool retiredWhileHidden = string.IsNullOrEmpty(passphrase.Text) &&
                    string.IsNullOrEmpty(confirmation.Text);

                shell.Navigation.Layout.SettingsCommand.Execute(null);
                shell.Navigation.Layout.SettingsNavigation.SelectedSettingsSection = privacy;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var returned = window.GetVisualDescendants().OfType<ProfileWorkspaceView>()
                    .Single(view => view.IsEffectivelyVisible);
                return (entered, retiredWhileHidden,
                    emptyOnReturn: string.IsNullOrEmpty(returned.GetNamedControl<TextBox>("ProfilePassphrase").Text) &&
                        string.IsNullOrEmpty(returned.GetNamedControl<TextBox>("ProfileConfirmation").Text));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.entered).IsTrue();
        await Assert.That(observed.retiredWhileHidden).IsTrue();
        await Assert.That(observed.emptyOnReturn).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ProfileFolderSelectionPreservesDirectoryOnCancellationOrNonlocalResult(bool nonlocal)
    {
        using var shell = DesktopTestContext.Root(select: (kind, _) =>
            kind == DesktopPathSelectionKind.ProfileDirectory
                ? Task.FromResult(nonlocal ? new Uri("https://example.invalid/profile") : null)
                : throw new InvalidOperationException("Wrong picker kind."));
        string current = Path.GetTempPath();
        shell.Profiles.Directory = current;

        await shell.Profiles.BrowseDirectoryCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(shell.Profiles.Directory).IsEqualTo(current);
    }

    [Test]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task ProfileControlsExposeFourModesMaskedEntryAndKeyboardFocus(string locale)
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var source = System.Text.Json.Nodes.JsonNode.Parse(DesktopApplicationTests.Definition())!;
            source["locales"] = new System.Text.Json.Nodes.JsonArray("ar", "en");
            source["localization"] = System.Text.Json.Nodes.JsonNode.Parse(
                """{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}""");
            Definition admitted = DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(source.ToJsonString()));
            bool loaded = await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(admitted.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
            shell.Workspace.SelectedLocale = locale;
            var view = new ProfileWorkspaceView { DataContext = shell };
            var window = new Avalonia.Controls.Window
            {
                Content = view,
                Width = 700,
                Height = 800,
                FlowDirection = locale == "ar" ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight
            };
            try
            {
                window.Show();
                var expander = view.GetNamedControl<Expander>("ProfileDisclosure");
                expander.IsExpanded = true;
                window.UpdateLayout();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var passphrase = view.FindControl<Avalonia.Controls.TextBox>("ProfilePassphrase")!;
                var modes = view.FindControl<Avalonia.Controls.ComboBox>("ProfileMode")!;
                return (loaded, locale: shell.Workspace.SelectedLocale,
                    count: modes.Items.Count, focused: passphrase.Focus(),
                    masked: passphrase.PasswordChar != '\0',
                    named: !string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(passphrase)),
                    directoryLtr: Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(view)
                        .OfType<TextBox>().Single(box =>
                            Avalonia.Automation.AutomationProperties.GetName(box) == shell.Workspace.Strings["ProfileDirectory"])
                        .FlowDirection == Avalonia.Media.FlowDirection.LeftToRight,
                    isolated: shell.Profiles.ReviewedProfile.StartsWith('\u2066') &&
                        shell.Profiles.ReviewedProfile.EndsWith('\u2069'),
                    localized: locale != "ar" || shell.Workspace.Strings["ProfileRecoveryHelp"].Any(c => c is >= '\u0600' and <= '\u06ff'));
            }
            finally { window.Close(); }
        }, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.loaded).IsTrue();
        await Assert.That(result.locale).IsEqualTo(locale);
        await Assert.That(result.count).IsEqualTo(4);
        await Assert.That(result.focused).IsTrue();
        await Assert.That(result.masked).IsTrue();
        await Assert.That(result.named).IsTrue();
        await Assert.That(result.directoryLtr).IsTrue();
        await Assert.That(result.isolated).IsTrue();
        await Assert.That(result.localized).IsTrue();
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public async Task PortableRevisionRestoresIndependentlyAndRekeyPreservesOldCopy(int mode)
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        string passphrase = Guid.NewGuid().ToString("N");
        string replacementPassphrase = Guid.NewGuid().ToString("N");
        string answer = Guid.NewGuid().ToString("N");
        using var shell = DesktopTestContext.Root();
        var packed = SecretFieldViewModelTests.CreateDefinition();
        using var definition = new Configurator.Presentation.DefinitionFormModel(packed.Preparation);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
        shell.Workspace.Form!.SetValue(DefinitionPath.Parse("/password"), JsonSerializer.SerializeToElement(answer));
        ProfileManagerViewModel profiles = shell.Profiles;
        profiles.Directory = directory;
        profiles.ModeIndex = mode;
        try
        {
            await profiles.SaveAsync(passphrase: passphrase, confirmation: passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("ConfiguredUnverified").Because(profiles.Status);
            await profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.Revisions.Count).IsEqualTo(1);
            profiles.SelectedRevision = profiles.Revisions.Single();
            await profiles.RecipientRosterCompletion.ConfigureAwait(continueOnCapturedContext: true);
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();
            Guid oldSnapshot = profiles.SelectedRevision.SnapshotId;
            await profiles.CheckRecoveryAsync(passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("VerifiedForSnapshot");
            // A newly opened saved profile replaces the live form only after discard is authorized.
            shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: true);
            await profiles.OpenAsync(passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.Profile!.SnapshotId).IsEqualTo(oldSnapshot);
            await Assert.That(profiles.Profile.Mode).IsEqualTo(mode == 1
                ? ProfileProtectionMode.ImportUpgradeOnly : ProfileProtectionMode.InspectableEncrypted);
            if (mode == 1)
            {
                await Assert.That(shell.Workspace.Form.Snapshot().Values.ContainsKey("password")).IsFalse();
                await Assert.That(shell.Workspace.Fields.OfType<StringFieldViewModel>().Single().Text).IsEmpty();
                await Assert.That(shell.Workspace.Fields.OfType<StringFieldViewModel>().Single().RevealCommand.CanExecute(null)).IsFalse();
                await Assert.That(shell.Workspace.Fields.OfType<StringFieldViewModel>().Single().CopyCommand.CanExecute(null)).IsFalse();
                await Assert.That(profiles.RetainedSlots.Single().IsRetained).IsTrue();
                await Assert.That(profiles.Replace(profiles.RetainedSlots.Single(), confirmed: false)).IsFalse();
                await Assert.That(profiles.RetainedSlots.Single().IsRetained).IsTrue();
            }
            await profiles.SaveAsync(passphrase: replacementPassphrase, confirmation: replacementPassphrase).ConfigureAwait(continueOnCapturedContext: true);
            await profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.Revisions.Count).IsEqualTo(2);
            profiles.SelectedRevision = profiles.Revisions.Single(item => item.SnapshotId == oldSnapshot);
            await profiles.RecipientRosterCompletion.ConfigureAwait(continueOnCapturedContext: true);
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();
            await profiles.OpenAsync(passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.Profile!.SnapshotId).IsEqualTo(oldSnapshot);
            await Assert.That(profiles.Status).IsEqualTo("profile-opened");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [Arguments("deny-discard")]
    [Arguments("change-revision")]
    [Arguments("clear-recipient")]
    public async Task StagedProfileOpenPreservesLiveWorkspaceWhenDiscardIsDeniedOrSelectionChanges(string interruption)
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        try
        {
            const string passphrase = "synthetic staged profile passphrase";
            const string savedAnswer = "synthetic saved owner";
            const string liveAnswer = "synthetic live owner";
            using var shell = DesktopTestContext.Root(protectedOutputAvailable: true);
            await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            var live = shell.Workspace.Form!;
            live.EditValue(["owner", "name"], savedAnswer);
            var profiles = shell.Profiles;
            profiles.Directory = directory;
            profiles.ModeIndex = 2;
            await profiles.SaveAsync(passphrase: passphrase, confirmation: passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            profiles.SelectedRevision = profiles.Revisions.Single();
            await profiles.RecipientRosterCompletion.ConfigureAwait(continueOnCapturedContext: true);
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();

            live.EditValue(["owner", "name"], liveAnswer);
            await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
            var preparation = shell.Publisher.Preparation;
            await Assert.That(preparation).IsNotNull();
            long revision = live.InputRevision;
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            shell.ConfirmWorkspaceDiscard = _ => { asked.TrySetResult(); return decision.Task; };

            Task opening = profiles.OpenAsync(passphrase);
            try
            {
                await asked.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(shell.Workspace.Form).IsSameReferenceAs(live);
                await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(preparation);
                switch (interruption)
                {
                    case "deny-discard":
                        break;
                    case "change-revision":
                        profiles.SelectedRevision = null;
                        break;
                    case "clear-recipient":
                        profiles.SelectedRecipient = null;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(interruption));
                }
            }
            finally
            {
                decision.TrySetResult(interruption != "deny-discard");
                await opening.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            }

            await Assert.That(shell.Workspace.Form).IsSameReferenceAs(live);
            await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(preparation);
            await Assert.That(live.InputRevision).IsEqualTo(revision);
            await Assert.That(live.Snapshot().Values["owner"].GetProperty("name").GetString())
                .IsEqualTo(liveAnswer);
            await Assert.That(profiles.Profile).IsNull();
            await Assert.That(shell.Publisher.PublicationHistory.Count).IsEqualTo(0);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task BlindProfileOutputRequiresPrepareThenUsesTheReviewPublicationReceipt()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        try
        {
            var observed = await DesktopHeadless.Session.Dispatch(async () =>
            {
                using var shell = DesktopTestContext.Root(outputDirectory: directory);
                var packed = SecretFieldViewModelTests.CreateDefinition();
                using var source = new Configurator.Presentation.DefinitionFormModel(packed.Preparation);
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("Could not admit the synthetic definition.");
                source.SetValue(DefinitionPath.Parse("/password"),
                    JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("N")));
                byte[] payload = ProfilePayloadCodec.Serialize(packed, source.Snapshot(),
                    ProfileProtectionMode.ImportUpgradeOnly, profileId: Guid.NewGuid(), snapshotId: Guid.NewGuid(), definitionSource: "local", environmentContext: "synthetic");
                bool admitted;
                try
                {
                    admitted = await shell.Workspace.Profiles!.OpenAsync(_ =>
                        Task.FromResult(ProfilePayloadCodec.Admit(payload))).ConfigureAwait(continueOnCapturedContext: true);
                }
                finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload); }
                if (!admitted || !shell.Profiles.RetainedSlots.Single().IsRetained)
                    throw new InvalidOperationException("Could not admit a blind retained fixture.");

                using var window = new MainWindow { DataContext = shell };
                try
                {
                    window.Show();
                    shell.Navigation.Layout.ReviewCommand.Execute(null);
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    var prepare = window.GetNamedControl<Button>("PrepareSelection");
                    var save = window.GetNamedControl<Button>("SaveSelection");
                    bool requiresPrepare = !save.IsEffectivelyEnabled &&
                        await shell.Publisher.SaveSelectionAsync().ConfigureAwait(continueOnCapturedContext: true) is null && Directory.GetFiles(directory).Length == 0;
                    bool canPrepare = prepare.IsEffectivelyEnabled;
                    var firstPreparation = await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                    shell.Publisher.FileName = "review-output.json";
                    bool retiredAfterDestinationChange = await shell.Publisher.SaveSelectionAsync().ConfigureAwait(continueOnCapturedContext: true) is null &&
                        Directory.GetFiles(directory).Length == 0;
                    var outcome = await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                    Dispatcher.UIThread.RunJobs();
                    bool preparedWithoutWriting = outcome == DesktopPreparationOutcome.Prepared &&
                        Directory.GetFiles(directory).Length == 0 && save.IsEffectivelyEnabled;
                    bool publishedOrdinaryPreview = shell.Publisher.Preparation is not null;
                    var receipt = await shell.Publisher.SaveSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                    return (requiresPrepare, canPrepare, firstPreparation, retiredAfterDestinationChange,
                        preparedWithoutWriting, publishedOrdinaryPreview, installed: receipt is { IsSettled: true } &&
                        receipt.Outcomes.Single().Result is { Succeeded: true } &&
                        File.Exists(Path.Combine(path1: directory, path2: "review-output.json")) &&
                        Directory.GetFiles(directory).Length == 1);
                }
                finally { window.Close(); }
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(observed.requiresPrepare).IsTrue();
            await Assert.That(observed.canPrepare).IsTrue();
            await Assert.That(observed.firstPreparation).IsEqualTo(DesktopPreparationOutcome.Prepared);
            await Assert.That(observed.retiredAfterDestinationChange).IsTrue();
            await Assert.That(observed.preparedWithoutWriting).IsTrue();
            await Assert.That(observed.publishedOrdinaryPreview).IsFalse();
            await Assert.That(observed.installed).IsTrue();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task ConfirmedRetirementCannotRestoreRetainedAuthorityThroughUndo()
    {
        using var shell = DesktopTestContext.Root();
        var packed = SecretFieldViewModelTests.CreateDefinition();
        using var source = new Configurator.Presentation.DefinitionFormModel(packed.Preparation);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
        string answer = Guid.NewGuid().ToString("N");
        source.SetValue(DefinitionPath.Parse("/password"), JsonSerializer.SerializeToElement(answer));
        byte[] payload = ProfilePayloadCodec.Serialize(packed, source.Snapshot(),
            ProfileProtectionMode.ImportUpgradeOnly, profileId: Guid.NewGuid(), snapshotId: Guid.NewGuid(), definitionSource: "local", environmentContext: "synthetic");
        try
        {
            bool admitted = await shell.Workspace.Profiles!.OpenAsync(_ =>
                Task.FromResult(ProfilePayloadCodec.Admit(payload))).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(admitted).IsTrue();
            await Assert.That(shell.Profiles.Replace(shell.Profiles.RetainedSlots.Single(), confirmed: true)).IsTrue();
            shell.Workspace.Form!.Undo();
            await Assert.That(shell.Profiles.RetainedSlots.Single().IsRetained).IsFalse();
            await Assert.That(shell.Workspace.Form.Snapshot().Values.ContainsKey("password")).IsFalse();
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload); }
    }

    [Test]
    public async Task ComparisonSaveOmitsRecoverableSecretsAndRejectsRestore()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        using var shell = DesktopTestContext.Root();
        var packed = SecretFieldViewModelTests.CreateDefinition();
        using var source = new Configurator.Presentation.DefinitionFormModel(packed.Preparation);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
        shell.Workspace.Form!.SetValue(DefinitionPath.Parse("/password"),
            JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("N")));
        shell.Profiles.Directory = directory;
        shell.Profiles.ModeIndex = 0;
        try
        {
            await shell.Profiles.SaveAsync(passphrase: "", confirmation: "").ConfigureAwait(continueOnCapturedContext: true);
            await shell.Profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            shell.Profiles.SelectedRevision = shell.Profiles.Revisions.Single();
            await shell.Profiles.CompareAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(shell.Profiles.Status).IsEqualTo("profile-public-unchanged-secret-unavailable");
            await shell.Profiles.OpenAsync("").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(shell.Profiles.Profile).IsNull();
            await Assert.That(shell.Profiles.Status).IsEqualTo("profile-InvalidPayload");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RejectedOrCancelledProfileSaveClearsInputsWithoutCreatingRevision(bool cancelled)
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        try
        {
            var result = await DesktopHeadless.Session.Dispatch(async () =>
            {
                var messenger = new WeakReferenceMessenger();
                using var shell = DesktopTestContext.Root(messenger: messenger);
                using var cancellation = new CancellationTokenSource();
                if (cancelled)
                {
                    await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
                    messenger.Unregister<OperationRequestedMessage>(shell);
                    messenger.Register<OperationRequestedMessage>(cancellation, (_, message) =>
                        message.Reply(new DesktopOperation(0, () => true, () => { }, cancellation.Token)));
                }
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The profile fixture did not load.");
                shell.Profiles.Directory = directory;
                shell.Profiles.ModeIndex = 2;
                shell.Navigation.Layout.SettingsCommand.Execute(null);
                shell.ProfileTaskExpanded = true;
                var view = new ProfileWorkspaceView { DataContext = shell };
                var window = new Window { Content = view, Width = 700, Height = 800 };
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    var passphrase = view.GetNamedControl<TextBox>("ProfilePassphrase");
                    var confirmation = view.GetNamedControl<TextBox>("ProfileConfirmation");
                    passphrase.Text = Guid.NewGuid().ToString("N");
                    confirmation.Text = cancelled ? passphrase.Text : Guid.NewGuid().ToString("N");
                    var save = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(view)
                        .OfType<Button>().Single(button =>
                            Equals(objA: button.Content, objB: shell.Workspace.Strings["ProfileSave"]));
                    if (!save.IsEffectivelyVisible || !save.IsEffectivelyEnabled)
                        throw new InvalidOperationException("The rendered profile save action was not available.");
                    save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return (shell.Profiles.Status, shell.Profiles.HasRecoveryReference, focused: passphrase.IsFocused, cleared: string.IsNullOrEmpty(passphrase.Text) &&
                        string.IsNullOrEmpty(confirmation.Text));
                }
                finally { window.Close(); }
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(result.Status).IsEqualTo(cancelled ? "profile-cancelled" : "profile-InvalidPassphrase");
            await Assert.That(result.HasRecoveryReference).IsFalse();
            await Assert.That(result.cleared).IsTrue();
            await Assert.That(result.focused).IsTrue();
            await Assert.That(Directory.GetFiles(directory)).IsEmpty();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task FailedDeviceLookupDoesNotPublishOrSubstitutePortableRecipient()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Profiles.Directory = directory;
        shell.Profiles.UseDevice = true;
        shell.Profiles.DeviceKeyId = Guid.Empty.ToString();
        string material = Guid.NewGuid().ToString("N");
        try
        {
            await shell.Profiles.SaveAsync(passphrase: material, confirmation: material).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(shell.Profiles.Status).IsEqualTo("profile-keyring-InvalidRequest");
            await Assert.That(Directory.GetFiles(directory)).IsEmpty();
            await Assert.That(shell.Workspace.Form!.Profile).IsNull();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static string PrivateDirectory()
    {
        string directory = Directory.CreateTempSubdirectory("configurator-profile-workflow-").FullName;
        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return directory;
    }
}
