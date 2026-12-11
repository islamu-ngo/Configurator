namespace Configurator.Desktop.Tests;

using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Tests.ViewModels;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.Views;

/// <summary>Native Linux workflow evidence; other host qualification is separate.</summary>
[NotInParallel]
public sealed partial class DesktopProfileWorkflowTests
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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()))
                    throw new InvalidOperationException("The profile settings fixture did not load.");
                shell.Navigation.SettingsCommand.Execute(null);
                var privacy = shell.Navigation.SettingsSections.Single(
                    section => section.Id == DesktopSettingsSectionId.PrivacyAndHost);
                shell.Navigation.SelectedSettingsSection = privacy;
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

                shell.Navigation.ConfigureCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                bool retiredWhileHidden = string.IsNullOrEmpty(passphrase.Text) &&
                    string.IsNullOrEmpty(confirmation.Text);

                shell.Navigation.SettingsCommand.Execute(null);
                shell.Navigation.SelectedSettingsSection = privacy;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var returned = window.GetVisualDescendants().OfType<ProfileWorkspaceView>()
                    .Single(view => view.IsEffectivelyVisible);
                return (entered, retiredWhileHidden,
                    emptyOnReturn: string.IsNullOrEmpty(returned.GetNamedControl<TextBox>("ProfilePassphrase").Text) &&
                        string.IsNullOrEmpty(returned.GetNamedControl<TextBox>("ProfileConfirmation").Text));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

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

        await shell.Profiles.BrowseDirectoryCommand.ExecuteAsync(null);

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
            bool loaded = await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(admitted.CanonicalBytes);
            shell.Workspace.SelectedLocale = locale;
            var view = new Configurator.Desktop.Views.ProfileWorkspaceView { DataContext = shell };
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
        }, CancellationToken.None);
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
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes);
        shell.Workspace.Form!.SetValue(DefinitionPath.Parse("/password"), JsonSerializer.SerializeToElement(answer));
        ProfileManagerViewModel profiles = shell.Profiles;
        profiles.Directory = directory;
        profiles.ModeIndex = mode;
        try
        {
            await profiles.SaveAsync(passphrase, passphrase);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("ConfiguredUnverified").Because(profiles.Status);
            await profiles.RefreshCommand.ExecuteAsync(null);
            await Assert.That(profiles.Revisions.Count).IsEqualTo(1);
            profiles.SelectedRevision = profiles.Revisions.Single();
            await profiles.RecipientRosterCompletion;
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();
            Guid oldSnapshot = profiles.SelectedRevision.SnapshotId;
            await profiles.CheckRecoveryAsync(passphrase);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("VerifiedForSnapshot");
            // A newly opened saved profile replaces the live form only after discard is authorized.
            shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(true);
            await profiles.OpenAsync(passphrase);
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
                await Assert.That(profiles.Replace(profiles.RetainedSlots.Single(), false)).IsFalse();
                await Assert.That(profiles.RetainedSlots.Single().IsRetained).IsTrue();
            }
            await profiles.SaveAsync(replacementPassphrase, replacementPassphrase);
            await profiles.RefreshCommand.ExecuteAsync(null);
            await Assert.That(profiles.Revisions.Count).IsEqualTo(2);
            profiles.SelectedRevision = profiles.Revisions.Single(item => item.SnapshotId == oldSnapshot);
            await profiles.RecipientRosterCompletion;
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();
            await profiles.OpenAsync(passphrase);
            await Assert.That(profiles.Profile!.SnapshotId).IsEqualTo(oldSnapshot);
            await Assert.That(profiles.Status).IsEqualTo("profile-opened");
        }
        finally { Directory.Delete(directory, true); }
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
            await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences())).IsTrue();
            var live = shell.Workspace.Form!;
            live.EditValue(["owner", "name"], savedAnswer);
            var profiles = shell.Profiles;
            profiles.Directory = directory;
            profiles.ModeIndex = 2;
            await profiles.SaveAsync(passphrase, passphrase);
            await profiles.RefreshCommand.ExecuteAsync(null);
            profiles.SelectedRevision = profiles.Revisions.Single();
            await profiles.RecipientRosterCompletion;
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();

            live.EditValue(["owner", "name"], liveAnswer);
            await shell.Publisher.PrepareSelectionAsync();
            var preparation = shell.Publisher.Preparation;
            await Assert.That(preparation).IsNotNull();
            long revision = live.InputRevision;
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            shell.ConfirmWorkspaceDiscard = _ => { asked.TrySetResult(); return decision.Task; };

            Task opening = profiles.OpenAsync(passphrase);
            try
            {
                await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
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
                await opening.WaitAsync(TimeSpan.FromSeconds(10));
            }

            await Assert.That(shell.Workspace.Form).IsSameReferenceAs(live);
            await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(preparation);
            await Assert.That(live.InputRevision).IsEqualTo(revision);
            await Assert.That(live.Snapshot().Values["owner"].GetProperty("name").GetString())
                .IsEqualTo(liveAnswer);
            await Assert.That(profiles.Profile).IsNull();
            await Assert.That(shell.Publisher.PublicationHistory.Count).IsEqualTo(0);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test]
    public async Task ConfigureOffersSavedProfileShortcutOnlyWhenThereIsAnEncryptedChoice()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        try
        {
            var observed = await DesktopHeadless.Session.Dispatch(async () =>
            {
                using var shell = DesktopTestContext.Root();
                var packed = SecretFieldViewModelTests.CreateDefinition();
                using var source = new Configurator.Presentation.DefinitionFormModel(packed.Preparation);
                using var window = new MainWindow { DataContext = shell };
                try
                {
                    window.Show();
                    if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes))
                        throw new InvalidOperationException("The saved-profile fixture did not load.");
                    var form = shell.Workspace.Form!;
                    form.SetValue(DefinitionPath.Parse("/password"), JsonSerializer.SerializeToElement("synthetic-shortcut-token"));
                    shell.Profiles.Directory = directory;
                    var tools = window.GetNamedControl<Button>("ConfigureTools");
                    var flyout = (MenuFlyout)tools.Flyout!;
                    flyout.ShowAt(tools);
                    Dispatcher.UIThread.RunJobs();
                    MenuItem? shortcut = flyout.Items.OfType<MenuItem>()
                        .SingleOrDefault(item => item.Name == "OpenSavedProfileShortcut");
                    bool initiallyHidden = shortcut is { IsVisible: false };
                    flyout.Hide();
                    const string passphrase = "synthetic shortcut profile passphrase";
                    await shell.Profiles.SaveAsync(passphrase, passphrase);
                    await shell.Profiles.RefreshCommand.ExecuteAsync(null);
                    bool fixtureHasChoice = shell.Profiles.Revisions.Count == 1;
                    flyout.ShowAt(tools);
                    Dispatcher.UIThread.RunJobs();
                    bool appears = shortcut is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true };
                    if (appears) shortcut!.Command!.Execute(null);
                    flyout.Hide();
                    return (initiallyHidden, fixtureHasChoice, appears,
                        routesToOpen: shell.Navigation.IsOpen && shell.ShowEntryProfile && shell.ProfileTaskExpanded,
                        retainsForm: ReferenceEquals(form, shell.Workspace.Form));
                }
                finally { window.Close(); }
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
            await Assert.That(observed.fixtureHasChoice).IsTrue();
            await Assert.That(observed.initiallyHidden).IsTrue();
            await Assert.That(observed.appears).IsTrue();
            await Assert.That(observed.routesToOpen).IsTrue();
            await Assert.That(observed.retainsForm).IsTrue();
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test]
    public async Task SavedRevisionsHaveDistinctVisibleIdentitiesAndAnIndependentRecoveryReference()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        try
        {
            var result = await DesktopHeadless.Session.Dispatch(async () =>
            {
                using var shell = DesktopTestContext.Root();
                var packed = SecretFieldViewModelTests.CreateDefinition();
                using var source = new Configurator.Presentation.DefinitionFormModel(packed.Preparation);
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes);
                shell.Workspace.Form!.SetValue(DefinitionPath.Parse("/password"),
                    JsonSerializer.SerializeToElement("synthetic-profile-display-token"));
                shell.Profiles.Directory = directory;
                shell.Navigation.SettingsCommand.Execute(null);
                var view = new Configurator.Desktop.Views.ProfileWorkspaceView { DataContext = shell };
                var window = new Window { Content = view, Width = 700, Height = 800 };
                try
                {
                    window.Show();
                    view.GetNamedControl<Expander>("ProfileDisclosure").IsExpanded = true;
                    await shell.Profiles.SaveAsync("synthetic portable profile passphrase", "synthetic portable profile passphrase");
                    await shell.Profiles.SaveAsync("synthetic portable profile passphrase", "synthetic portable profile passphrase");
                    await shell.Profiles.RefreshCommand.ExecuteAsync(null);
                    window.UpdateLayout();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    string[] text = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(view)
                        .OfType<TextBlock>().Select(block => block.Text ?? "").ToArray();
                    ProfileRecoveryReference reference = shell.Profiles.RecoveryReference!;
                    bool referenceVisible = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(view)
                        .OfType<TextBox>().Any(box => box.IsReadOnly && box.IsEffectivelyVisible &&
                            box.Text == reference.Digest.Value);
                    return (count: shell.Profiles.Revisions.Count,
                        distinct: shell.Profiles.Revisions.Select(revision => revision.SnapshotId).Distinct().Count(),
                        identitiesVisible: shell.Profiles.Revisions.All(revision =>
                            text.Contains(revision.ProfileId.ToString("D"), StringComparer.Ordinal) &&
                            text.Contains(revision.SnapshotId.ToString("D"), StringComparer.Ordinal)),
                        referenceVisible,
                        referenceMatches: shell.Profiles.Revisions.Any(revision =>
                            revision.ProfileId == reference.ProfileId && revision.SnapshotId == reference.SnapshotId));
                }
                finally { window.Close(); }
            }, CancellationToken.None);
            await Assert.That(result.count).IsEqualTo(2);
            await Assert.That(result.distinct).IsEqualTo(2);
            await Assert.That(result.identitiesVisible).IsTrue();
            await Assert.That(result.referenceVisible).IsTrue();
            await Assert.That(result.referenceMatches).IsTrue();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Test]
    public async Task SettingsRescanRequiresFreshRecipientSelectionAndRefusesTheChangedCopy()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        try
        {
            const string passphrase = "synthetic portable recovery passphrase";
            using var shell = DesktopTestContext.Root();
            await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition())).IsTrue();
            var form = shell.Workspace.Form!;
            var profiles = shell.Profiles;
            profiles.Directory = directory;
            profiles.ModeIndex = 2;
            shell.Navigation.SettingsCommand.Execute(null);
            await profiles.SaveAsync(passphrase, passphrase);
            await profiles.RefreshCommand.ExecuteAsync(null);
            profiles.SelectedRevision = profiles.Revisions.Single();
            await profiles.RecipientRosterCompletion;
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();
            await profiles.CheckRecoveryAsync(passphrase);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("VerifiedForSnapshot");

            var revision = profiles.Revisions.Single();
            await profiles.RefreshCommand.ExecuteAsync(null);
            await profiles.RecipientRosterCompletion;
            await Assert.That(profiles.SelectedRevision?.SnapshotId).IsEqualTo(revision.SnapshotId);
            await Assert.That(profiles.SelectedRecipient).IsNull();
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("ConfiguredUnverified");
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();
            await profiles.CheckRecoveryAsync(passphrase);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("VerifiedForSnapshot");

            string path = Directory.GetFiles(directory, "*.cfgvault").Single();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite))
            {
                stream.Seek(-1, SeekOrigin.End);
                int original = stream.ReadByte();
                stream.Seek(-1, SeekOrigin.End);
                stream.WriteByte((byte)(original ^ 1));
            }

            await profiles.CheckRecoveryAsync(passphrase);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("ConfiguredUnverified");

            await profiles.RefreshCommand.ExecuteAsync(null);
            await profiles.RecipientRosterCompletion;
            await Assert.That(profiles.SelectedRevision?.SnapshotId).IsEqualTo(revision.SnapshotId);
            await Assert.That(profiles.SelectedRecipient).IsNull();
            await Assert.That(profiles.RecipientOptions).IsEmpty();
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("ConfiguredUnverified");
            await Assert.That(shell.Workspace.Form).IsSameReferenceAs(form);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test]
    [Arguments(1, 2)]
    [Arguments(2, 1)]
    public async Task OpeningProjectsTheAuthenticatedModeInsteadOfThePreviousSelection(int savedMode, int previousSelection)
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        using var shell = DesktopTestContext.Root();
        shell.Profiles.Directory = directory;
        shell.Profiles.ModeIndex = savedMode;
        var protectedSource = SecretFieldViewModelTests.CreateDefinition();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(protectedSource.CanonicalBytes)).IsTrue();
        shell.Workspace.Form!.SetValue(DefinitionPath.Parse("/password"),
            JsonSerializer.SerializeToElement("synthetic-protected-mode-fixture"));
        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(true);
        try
        {
            await shell.Profiles.SaveAsync("synthetic portable profile passphrase", "synthetic portable profile passphrase");
            await shell.Profiles.RefreshCommand.ExecuteAsync(null);
            shell.Profiles.SelectedRevision = shell.Profiles.Revisions.Single();
            await shell.Profiles.RecipientRosterCompletion;
            shell.Profiles.SelectedRecipient = shell.Profiles.RecipientOptions.Single();
            shell.Profiles.ModeIndex = previousSelection;
            await shell.Profiles.OpenAsync("synthetic portable profile passphrase");
            await Assert.That(shell.Profiles.Profile!.Mode).IsEqualTo(savedMode == 1
                ? ProfileProtectionMode.ImportUpgradeOnly : ProfileProtectionMode.InspectableEncrypted);
            await Assert.That(shell.Profiles.ModeIndex).IsEqualTo(savedMode);
            var displayedMode = await DesktopHeadless.Session.Dispatch(() =>
            {
                var window = new Window();
                var view = new ProfileWorkspaceView { DataContext = shell };
                window.Content = view;
                try
                {
                    window.Show();
                    view.GetNamedControl<Expander>("ProfileDisclosure").IsExpanded = true;
                    window.UpdateLayout();
                    return Task.FromResult(view.GetVisualDescendants().OfType<TextBlock>()
                        .Where(label => label.IsEffectivelyVisible)
                        .Select(label => label.Text ?? string.Empty).ToArray());
                }
                finally { window.Close(); }
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15));
            await Assert.That(displayedMode).DoesNotContain(shell.Profiles.Profile.Mode.ToString());
            await Assert.That(displayedMode).Contains(shell.Workspace.Strings[savedMode == 1
                ? "ProfileModeImportUpgradeOnly" : "ProfileModeInspectableEncrypted"]);
            if (savedMode == 1)
            {
                var slot = shell.Profiles.RetainedSlots.Single();
                await Assert.That(displayedMode).Contains(slot.Path);
                await Assert.That(displayedMode.Any(text => text.StartsWith("BlindSecretSlot {", StringComparison.Ordinal) ||
                    text.StartsWith("ProfileDeltaSummary {", StringComparison.Ordinal) ||
                    text.StartsWith("DefinitionSchemaDelta {", StringComparison.Ordinal))).IsFalse();
            }
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test]
    public async Task UnsupportedAlgorithmNeverAdoptsAnswers()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition());
        shell.Profiles.Directory = directory;
        string passphrase = Guid.NewGuid().ToString("N");
        try
        {
            await shell.Profiles.SaveAsync(passphrase, passphrase);
            string file = Directory.GetFiles(directory).Single();
            var container = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllBytesAsync(file))!;
            container["header"]!["alg"] = "unsupported";
            await File.WriteAllTextAsync(file, container.ToJsonString());
            await shell.Profiles.RefreshCommand.ExecuteAsync(null);
            shell.Profiles.SelectedRevision = shell.Profiles.Revisions.Single();
            await shell.Profiles.OpenAsync(passphrase);
            await Assert.That(shell.Profiles.Profile).IsNull();
            await Assert.That(shell.Profiles.Status).IsEqualTo("profile-InvalidContainer");
        }
        finally { Directory.Delete(directory, true); }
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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes))
                    throw new InvalidOperationException("Could not admit the synthetic definition.");
                source.SetValue(DefinitionPath.Parse("/password"),
                    JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("N")));
                byte[] payload = ProfilePayloadCodec.Serialize(packed, source.Snapshot(),
                    ProfileProtectionMode.ImportUpgradeOnly, Guid.NewGuid(), Guid.NewGuid(), "local", "synthetic");
                bool admitted;
                try
                {
                    admitted = await shell.Workspace.Profiles!.OpenAsync(_ =>
                        Task.FromResult(ProfilePayloadCodec.Admit(payload)));
                }
                finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload); }
                if (!admitted || !shell.Profiles.RetainedSlots.Single().IsRetained)
                    throw new InvalidOperationException("Could not admit a blind retained fixture.");

                using var window = new MainWindow { DataContext = shell };
                try
                {
                    window.Show();
                    shell.Navigation.ReviewCommand.Execute(null);
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    var prepare = window.GetNamedControl<Button>("PrepareSelection");
                    var save = window.GetNamedControl<Button>("SaveSelection");
                    bool requiresPrepare = !save.IsEffectivelyEnabled &&
                        await shell.Publisher.SaveSelectionAsync() is null && Directory.GetFiles(directory).Length == 0;
                    bool canPrepare = prepare.IsEffectivelyEnabled;
                    var firstPreparation = await shell.Publisher.PrepareSelectionAsync();
                    shell.Publisher.FileName = "review-output.json";
                    bool retiredAfterDestinationChange = await shell.Publisher.SaveSelectionAsync() is null &&
                        Directory.GetFiles(directory).Length == 0;
                    var outcome = await shell.Publisher.PrepareSelectionAsync();
                    Dispatcher.UIThread.RunJobs();
                    bool preparedWithoutWriting = outcome == DesktopPreparationOutcome.Prepared &&
                        Directory.GetFiles(directory).Length == 0 && save.IsEffectivelyEnabled;
                    bool publishedOrdinaryPreview = shell.Publisher.Preparation is not null;
                    var receipt = await shell.Publisher.SaveSelectionAsync();
                    return (requiresPrepare, canPrepare, firstPreparation, retiredAfterDestinationChange,
                        preparedWithoutWriting, publishedOrdinaryPreview, installed: receipt is { IsSettled: true } &&
                        receipt.Outcomes.Single().Result is { Succeeded: true } &&
                        File.Exists(Path.Combine(directory, "review-output.json")) &&
                        Directory.GetFiles(directory).Length == 1);
                }
                finally { window.Close(); }
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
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
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes);
        string answer = Guid.NewGuid().ToString("N");
        source.SetValue(DefinitionPath.Parse("/password"), JsonSerializer.SerializeToElement(answer));
        byte[] payload = ProfilePayloadCodec.Serialize(packed, source.Snapshot(),
            ProfileProtectionMode.ImportUpgradeOnly, Guid.NewGuid(), Guid.NewGuid(), "local", "synthetic");
        try
        {
            bool admitted = await shell.Workspace.Profiles!.OpenAsync(_ =>
                Task.FromResult(ProfilePayloadCodec.Admit(payload)));
            await Assert.That(admitted).IsTrue();
            await Assert.That(shell.Profiles.Replace(shell.Profiles.RetainedSlots.Single(), true)).IsTrue();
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
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes);
        shell.Workspace.Form!.SetValue(DefinitionPath.Parse("/password"),
            JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("N")));
        shell.Profiles.Directory = directory;
        shell.Profiles.ModeIndex = 0;
        try
        {
            await shell.Profiles.SaveAsync("", "");
            await shell.Profiles.RefreshCommand.ExecuteAsync(null);
            shell.Profiles.SelectedRevision = shell.Profiles.Revisions.Single();
            await shell.Profiles.CompareAsync();
            await Assert.That(shell.Profiles.Status).IsEqualTo("profile-public-unchanged-secret-unavailable");
            await shell.Profiles.OpenAsync("");
            await Assert.That(shell.Profiles.Profile).IsNull();
            await Assert.That(shell.Profiles.Status).IsEqualTo("profile-InvalidPayload");
        }
        finally { Directory.Delete(directory, true); }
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
                    cancellation.Cancel();
                    messenger.Unregister<OperationRequestedMessage>(shell);
                    messenger.Register<OperationRequestedMessage>(cancellation, (_, message) =>
                        message.Reply(new DesktopOperation(0, () => true, () => { }, cancellation.Token)));
                }
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()))
                    throw new InvalidOperationException("The profile fixture did not load.");
                shell.Profiles.Directory = directory;
                shell.Profiles.ModeIndex = 2;
                shell.Navigation.SettingsCommand.Execute(null);
                shell.ProfileTaskExpanded = true;
                var view = new Configurator.Desktop.Views.ProfileWorkspaceView { DataContext = shell };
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
                            Equals(button.Content, shell.Workspace.Strings["ProfileSave"]));
                    if (!save.IsEffectivelyVisible || !save.IsEffectivelyEnabled)
                        throw new InvalidOperationException("The rendered profile save action was not available.");
                    save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return (shell.Profiles.Status, shell.Profiles.HasRecoveryReference, focused: passphrase.IsFocused, cleared: string.IsNullOrEmpty(passphrase.Text) &&
                        string.IsNullOrEmpty(confirmation.Text));
                }
                finally { window.Close(); }
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

            await Assert.That(result.Status).IsEqualTo(cancelled ? "profile-cancelled" : "profile-InvalidPassphrase");
            await Assert.That(result.HasRecoveryReference).IsFalse();
            await Assert.That(result.cleared).IsTrue();
            await Assert.That(result.focused).IsTrue();
            await Assert.That(Directory.GetFiles(directory)).IsEmpty();
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test]
    public async Task FailedDeviceLookupDoesNotPublishOrSubstitutePortableRecipient()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition());
        shell.Profiles.Directory = directory;
        shell.Profiles.UseDevice = true;
        shell.Profiles.DeviceKeyId = Guid.Empty.ToString();
        string material = Guid.NewGuid().ToString("N");
        try
        {
            await shell.Profiles.SaveAsync(material, material);
            await Assert.That(shell.Profiles.Status).IsEqualTo("profile-keyring-InvalidRequest");
            await Assert.That(Directory.GetFiles(directory)).IsEmpty();
            await Assert.That(shell.Workspace.Form!.Profile).IsNull();
        }
        finally { Directory.Delete(directory, true); }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static string PrivateDirectory()
    {
        string directory = Directory.CreateTempSubdirectory("configurator-profile-workflow-").FullName;
        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return directory;
    }
}
