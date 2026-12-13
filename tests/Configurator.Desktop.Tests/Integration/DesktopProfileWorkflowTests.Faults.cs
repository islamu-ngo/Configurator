namespace Configurator.Desktop.Tests;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Desktop.Messages;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.Views.Panels;

internal sealed partial class DesktopProfileWorkflowTests
{
    [Test]
    public async Task ProfileSaveCallbackFaultClearsCredentialsAndDoesNotEscapeToDispatcher()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var failure = new InvalidOperationException("synthetic-profile-callback-private-detail");
            var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var messenger = new WeakReferenceMessenger();
            using var shell = DesktopTestContext.Root(messenger: messenger);
            if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true))
                throw new InvalidOperationException("The profile fixture did not load.");
            shell.Navigation.Layout.SettingsCommand.Execute(null);
            shell.ProfileTaskExpanded = true;
            messenger.Unregister<OperationRequestedMessage>(shell);
            messenger.Register<OperationRequestedMessage>(finished, (_, message) =>
            {
                if (message.Kind == "profile") throw failure;
            });
            shell.Profiles.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ProfileManagerViewModel.Status) &&
                    shell.Profiles.Status == "profile-operation-failed")
                    finished.TrySetResult(result: true);
            };
            var view = new ProfileWorkspaceView { DataContext = shell };
            var window = new Window { Content = view, Width = 700, Height = 800 };
            Dispatcher.UIThread.UnhandledException += ObserveEscapedFault;
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var passphrase = view.GetNamedControl<TextBox>("ProfilePassphrase");
                var confirmation = view.GetNamedControl<TextBox>("ProfileConfirmation");
                passphrase.Text = "synthetic-pending-profile-input";
                confirmation.Text = passphrase.Text;
                Button save = view.GetLogicalDescendants().OfType<Button>().Single(button =>
                    Equals(objA: button.Content, objB: shell.Workspace.Strings["ProfileSave"]));
                if (!save.IsEffectivelyVisible || !save.IsEffectivelyEnabled)
                    throw new InvalidOperationException("The rendered profile save action was not available.");
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool contained = await finished.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                return (contained, cleared: string.IsNullOrEmpty(passphrase.Text) && string.IsNullOrEmpty(confirmation.Text),
                    retained: window.IsVisible && !shell.Profiles.HasRecoveryReference, shell.Profiles.Status);
            }
            finally
            {
                Dispatcher.UIThread.UnhandledException -= ObserveEscapedFault;
                window.Close();
            }

            void ObserveEscapedFault(object sender, DispatcherUnhandledExceptionEventArgs args)
            {
                if (!ReferenceEquals(objA: args.Exception, objB: failure)) return;
                args.Handled = true;
                finished.TrySetResult(result: false);
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.contained).IsTrue().Because("the profile fault must not escape to the dispatcher");
        await Assert.That(observed.cleared && observed.retained).IsTrue();
        await Assert.That(observed.Status).IsEqualTo("profile-operation-failed");
    }
}
