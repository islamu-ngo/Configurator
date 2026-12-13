namespace Configurator.Desktop.Tests;

using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Desktop.Tests.ViewModels;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;

internal sealed partial class DesktopProfileWorkflowTests
{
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
                    if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true))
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
                    await shell.Profiles.SaveAsync(passphrase: passphrase, confirmation: passphrase).ConfigureAwait(continueOnCapturedContext: true);
                    await shell.Profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
                    bool fixtureHasChoice = shell.Profiles.Revisions.Count == 1;
                    flyout.ShowAt(tools);
                    Dispatcher.UIThread.RunJobs();
                    bool appears = shortcut is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true };
                    if (appears) shortcut!.Command!.Execute(null);
                    flyout.Hide();
                    return (initiallyHidden, fixtureHasChoice, appears,
                        routesToOpen: shell.Navigation.Layout.IsOpen && shell.ShowEntryProfile && shell.ProfileTaskExpanded,
                        retainsForm: ReferenceEquals(objA: form, objB: shell.Workspace.Form));
                }
                finally { window.Close(); }
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(observed.fixtureHasChoice).IsTrue();
            await Assert.That(observed.initiallyHidden).IsTrue();
            await Assert.That(observed.appears).IsTrue();
            await Assert.That(observed.routesToOpen).IsTrue();
            await Assert.That(observed.retainsForm).IsTrue();
        }
        finally { Directory.Delete(directory, recursive: true); }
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
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(packed.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
                shell.Workspace.Form!.SetValue(DefinitionPath.Parse("/password"),
                    JsonSerializer.SerializeToElement("synthetic-profile-display-token"));
                shell.Profiles.Directory = directory;
                shell.Navigation.Layout.SettingsCommand.Execute(null);
                var view = new ProfileWorkspaceView { DataContext = shell };
                var window = new Window { Content = view, Width = 700, Height = 800 };
                try
                {
                    window.Show();
                    view.GetNamedControl<Expander>("ProfileDisclosure").IsExpanded = true;
                    await shell.Profiles.SaveAsync(passphrase: "synthetic portable profile passphrase", confirmation: "synthetic portable profile passphrase").ConfigureAwait(continueOnCapturedContext: true);
                    await shell.Profiles.SaveAsync(passphrase: "synthetic portable profile passphrase", confirmation: "synthetic portable profile passphrase").ConfigureAwait(continueOnCapturedContext: true);
                    await shell.Profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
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
            }, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.count).IsEqualTo(2);
            await Assert.That(result.distinct).IsEqualTo(2);
            await Assert.That(result.identitiesVisible).IsTrue();
            await Assert.That(result.referenceVisible).IsTrue();
            await Assert.That(result.referenceMatches).IsTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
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
            await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            var form = shell.Workspace.Form!;
            var profiles = shell.Profiles;
            profiles.Directory = directory;
            profiles.ModeIndex = 2;
            shell.Navigation.Layout.SettingsCommand.Execute(null);
            await profiles.SaveAsync(passphrase: passphrase, confirmation: passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            profiles.SelectedRevision = profiles.Revisions.Single();
            await profiles.RecipientRosterCompletion.ConfigureAwait(continueOnCapturedContext: true);
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();
            await profiles.CheckRecoveryAsync(passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("VerifiedForSnapshot");

            var revision = profiles.Revisions.Single();
            await profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            await profiles.RecipientRosterCompletion.ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.SelectedRevision?.SnapshotId).IsEqualTo(revision.SnapshotId);
            await Assert.That(profiles.SelectedRecipient).IsNull();
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("ConfiguredUnverified");
            profiles.SelectedRecipient = profiles.RecipientOptions.Single();
            await profiles.CheckRecoveryAsync(passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("VerifiedForSnapshot");

            string path = Directory.GetFiles(path: directory, searchPattern: "*.cfgvault").Single();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite))
            {
                stream.Seek(-1, SeekOrigin.End);
                int original = stream.ReadByte();
                stream.Seek(-1, SeekOrigin.End);
                stream.WriteByte((byte)(original ^ 1));
            }

            await profiles.CheckRecoveryAsync(passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("ConfiguredUnverified");

            await profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            await profiles.RecipientRosterCompletion.ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(profiles.SelectedRevision?.SnapshotId).IsEqualTo(revision.SnapshotId);
            await Assert.That(profiles.SelectedRecipient).IsNull();
            await Assert.That(profiles.RecipientOptions).IsEmpty();
            await Assert.That(profiles.RecoveryStatus).IsEqualTo("ConfiguredUnverified");
            await Assert.That(shell.Workspace.Form).IsSameReferenceAs(form);
        }
        finally { Directory.Delete(directory, recursive: true); }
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
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(protectedSource.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        shell.Workspace.Form!.SetValue(DefinitionPath.Parse("/password"),
            JsonSerializer.SerializeToElement("synthetic-protected-mode-fixture"));
        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: true);
        try
        {
            await shell.Profiles.SaveAsync(passphrase: "synthetic portable profile passphrase", confirmation: "synthetic portable profile passphrase").ConfigureAwait(continueOnCapturedContext: true);
            await shell.Profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            shell.Profiles.SelectedRevision = shell.Profiles.Revisions.Single();
            await shell.Profiles.RecipientRosterCompletion.ConfigureAwait(continueOnCapturedContext: true);
            shell.Profiles.SelectedRecipient = shell.Profiles.RecipientOptions.Single();
            shell.Profiles.ModeIndex = previousSelection;
            await shell.Profiles.OpenAsync("synthetic portable profile passphrase").ConfigureAwait(continueOnCapturedContext: true);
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
            }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true);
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
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task UnsupportedAlgorithmNeverAdoptsAnswers()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = PrivateDirectory();
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Profiles.Directory = directory;
        string passphrase = Guid.NewGuid().ToString("N");
        try
        {
            await shell.Profiles.SaveAsync(passphrase: passphrase, confirmation: passphrase).ConfigureAwait(continueOnCapturedContext: true);
            string file = Directory.GetFiles(directory).Single();
            var container = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllBytesAsync(file).ConfigureAwait(continueOnCapturedContext: true))!;
            container["header"]!["alg"] = "unsupported";
            await File.WriteAllTextAsync(path: file, contents: container.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
            await shell.Profiles.RefreshCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
            shell.Profiles.SelectedRevision = shell.Profiles.Revisions.Single();
            await shell.Profiles.OpenAsync(passphrase).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(shell.Profiles.Profile).IsNull();
            await Assert.That(shell.Profiles.Status).IsEqualTo("profile-InvalidContainer");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
