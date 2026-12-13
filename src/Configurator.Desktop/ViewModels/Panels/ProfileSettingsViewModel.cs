namespace Configurator.Desktop.ViewModels.Panels;

using CommunityToolkit.Mvvm.ComponentModel;
using Configurator.Artifacts.Profiles;
using Configurator.Core.Profiles;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Editors;

internal sealed record ProfileRecipientOption(ProfileRecipientChoice Choice, string Label);

/// <summary>Invalidates the selected recipient and any in-flight roster when the vault or revision changes.</summary>
internal abstract partial class ProfileSettingsViewModel : ObservableObject, IProfileSaveSettings
{
    protected ProfileSettingsViewModel(FormWorkspaceViewModel workspace, Func<string, IProfileVaultStore>? stores)
    {
        Workspace = workspace;
        Stores = stores ?? (root => new LocalProfileVaultStore(root));
    }

    protected FormWorkspaceViewModel Workspace { get; }
    protected Func<string, IProfileVaultStore> Stores { get; }
    protected bool IsDisposed { get; set; }
    protected long RosterRequest { get; private set; }
    public ProfileRecoveryReference? RecoveryReference { get; protected set; }
    public bool HasRecoveryReference => RecoveryReference is not null;

    [ObservableProperty] private string _directory = string.Empty;
    [ObservableProperty] private string _environmentContext = "local";
    [ObservableProperty] private string _deviceKeyId = string.Empty;
    [ObservableProperty] private bool _useDevice;
    [ObservableProperty] private bool _acknowledgeDeviceOnly;
    [ObservableProperty] private int _modeIndex = 1;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private string _recoveryStatus = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedProfileChoice))]
    private IReadOnlyList<ProfileRevisionDescriptor> _revisions = [];
    [ObservableProperty] private ProfileRevisionDescriptor? _selectedRevision;
    [ObservableProperty] private IReadOnlyList<ProfileRecipientOption> _recipientOptions = [];
    [ObservableProperty] private ProfileRecipientOption? _selectedRecipient;

    public bool HasSavedProfileChoice => Revisions.Any(revision => revision.Kind == ProfileFileKind.Encrypted);

    internal Task RecipientRosterCompletion { get; private protected set; } = Task.CompletedTask;

    partial void OnDirectoryChanged(string value)
    {
        SelectedRevision = null;
        Revisions = [];
        ResetRecipients();
    }

    partial void OnSelectedRevisionChanged(ProfileRevisionDescriptor? value)
    {
        ResetRecipients();
        RecipientRosterCompletion = value?.Kind == ProfileFileKind.Encrypted
            ? ReadRecipientsAsync(value, Directory, RosterRequest) : Task.CompletedTask;
    }

    partial void OnSelectedRecipientChanged(ProfileRecipientOption? value) =>
        RecoveryStatus = RecoveryReference?.State.ToString() ?? string.Empty;

    protected void ResetRecipients()
    {
        checked { RosterRequest++; }
        SelectedRecipient = null;
        RecipientOptions = [];
        RecoveryStatus = RecoveryReference?.State.ToString() ?? string.Empty;
    }

    private async Task ReadRecipientsAsync(ProfileRevisionDescriptor revision, string directory, long request)
    {
        try
        {
            var choices = await ProfileRecipientRoster.ReadAsync(Stores(directory), revision).ConfigureAwait(continueOnCapturedContext: true);
            if (IsDisposed || request != RosterRequest) return;
            RecipientOptions = Array.AsReadOnly(choices.Select(choice => new ProfileRecipientOption(choice,
                Workspace.Strings.Read(choice.Method == ProfileRecipientMethod.DeviceKey
                    ? "ProfileDeviceRecipient" : "ProfilePortableRecipient") +
                (choice.MethodCount > 1 ? " " + choice.Ordinal.ToString(Workspace.Strings.Culture) : string.Empty))).ToArray());
        }
        catch (ProfileException)
        {
            if (!IsDisposed && request == RosterRequest) Status = "profile-InvalidContainer";
        }
        catch (ProfileVaultStoreException exception)
        {
            if (!IsDisposed && request == RosterRequest) Status = "profile-storage-" + exception.Status;
        }
    }
}
