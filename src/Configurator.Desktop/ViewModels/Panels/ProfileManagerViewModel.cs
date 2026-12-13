namespace Configurator.Desktop.ViewModels.Panels;

using System.ComponentModel;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts.Profiles;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Operations;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Presentation;

/// <summary>Adapts deliberate native actions; the form remains the sole retained-profile custodian.</summary>
internal sealed partial class ProfileManagerViewModel : ProfileSettingsViewModel, IDisposable
{
    private readonly IMessenger _messenger;
    private readonly IOsKeyringProvider _keyring;
    private readonly IStorageDialogService? _dialogs;
    private readonly DesktopProfilePersistence _persistence;
    private IReadOnlyList<BlindSecretSlot> _slots = [];
    private DefinitionFormModel? _slotForm;
    private ProfileComparisonProjection? _slotProfile;
    private long _slotRevision;

    public ProfileManagerViewModel(FormWorkspaceViewModel workspace, IMessenger messenger,
        Func<string, IProfileVaultStore>? stores = null, IOsKeyringProvider? keyring = null,
        IStorageDialogService? dialogs = null) : base(workspace, stores)
    {
        _messenger = messenger;
        _keyring = keyring ?? new OsKeyringProvider();
        _dialogs = dialogs;
        _persistence = new DesktopProfilePersistence(() => workspace.Form, () => workspace.Profiles!.Target, messenger, Stores, _keyring);
        workspace.PropertyChanged += WorkspaceChanged;
    }

    private bool CanUseProfileCommands() => !IsDisposed && !Workspace.IsLocalWorkspace;

    [RelayCommand(CanExecute = nameof(CanUseProfileCommands))]
    private void AddDeviceRecipient()
    {
        if (CanUseProfileCommands()) UseDevice = true;
    }

    [RelayCommand(CanExecute = nameof(CanUseProfileCommands))]
    private void RemoveDeviceRecipient()
    {
        if (!CanUseProfileCommands()) return;
        UseDevice = false;
        AcknowledgeDeviceOnly = false;
        DeviceKeyId = string.Empty;
    }

    public ProfileComparisonProjection? Profile => Workspace.Form?.Profile;
    public string AuthenticatedModeDescription => Profile?.Mode switch
    {
        ProfileProtectionMode.ImportUpgradeOnly => Workspace.Strings["ProfileModeImportUpgradeOnly"],
        ProfileProtectionMode.InspectableEncrypted => Workspace.Strings["ProfileModeInspectableEncrypted"],
        _ => string.Empty
    };
    public IReadOnlyList<BlindSecretSlot> RetainedSlots => _slots;
    internal sealed record RetainedSlotRow(BlindSecretSlot Slot, string Path, string Status);
    internal sealed record ProfileFindingRow(string Path, string Status);

    public IReadOnlyList<RetainedSlotRow> RetainedSlotRows => _slots.Select(slot => new RetainedSlotRow(
        slot, Path: slot.Path, Status: Workspace.Strings[slot.IsRetained ? "ProfileSlotHeld" : "ProfileSlotRetired"])).ToArray();

    public IReadOnlyList<ProfileFindingRow> UpgradeFields => _slotProfile?.Upgrade.Fields.Select(finding =>
        new ProfileFindingRow(Path: finding.FieldPath, Status: Workspace.Strings.Format("ProfileFieldFinding",
            Workspace.Strings["ProfileEligibility" + finding.Eligibility],
            Workspace.Strings["ProfileComparison" + finding.Comparison]))).ToArray() ?? [];

    public IReadOnlyList<ProfileFindingRow> SchemaChanges => _slotProfile?.Upgrade.SchemaDeltas.Select(change =>
        new ProfileFindingRow(Path: change.SchemaPath, Status: Workspace.Strings["ProfileSchemaChange" + change.Kind])).ToArray() ?? [];
    public string ReviewedProfile => "\u2066RFC 7516 JSON JWE / A256GCM / PBES2-HS512+A256KW / PBKDF2-HMAC-SHA512 600000\u2069";
    public bool HasProfile => Profile is not null;

    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(FormWorkspaceViewModel.IsLocalWorkspace))
        {
            AddDeviceRecipientCommand.NotifyCanExecuteChanged();
            RemoveDeviceRecipientCommand.NotifyCanExecuteChanged();
            BrowseDirectoryCommand.NotifyCanExecuteChanged();
            RefreshCommand.NotifyCanExecuteChanged();
            CreateDeviceKeyCommand.NotifyCanExecuteChanged();
        }
        if (args.PropertyName is nameof(FormWorkspaceViewModel.Form) or nameof(FormWorkspaceViewModel.Strings))
        {
            NotifyProfileChanged();
            OnPropertyChanged(nameof(RecoveryReference));
            OnPropertyChanged(nameof(HasRecoveryReference));
        }
    }

    private void NotifyProfileChanged()
    {
        RefreshSlots();
        OnPropertyChanged(nameof(Profile));
        OnPropertyChanged(nameof(AuthenticatedModeDescription));
        OnPropertyChanged(nameof(HasProfile));
        OnPropertyChanged(nameof(RetainedSlots));
        OnPropertyChanged(nameof(RetainedSlotRows));
        OnPropertyChanged(nameof(UpgradeFields));
        OnPropertyChanged(nameof(SchemaChanges));
    }

    [RelayCommand(CanExecute = nameof(CanUseProfileCommands))]
    private Task BrowseDirectoryAsync() => RunAsync(async token =>
    {
        if (_dialogs is null) return;
        string previous = Directory;
        var result = await _dialogs.SelectAsync(DesktopPathSelectionKind.ProfileDirectory, token).ConfigureAwait(continueOnCapturedContext: true);
        if (IsDisposed || token.IsCancellationRequested || Directory != previous) return;
        if (result.Status == StorageSelectionStatus.Selected && result.Value is not null &&
            DesktopLocalPath.TryGetLocalPath(result.Value, out string path))
            Directory = path;
        else if (result.Status != StorageSelectionStatus.Cancelled)
            Status = "profile-folder-unavailable";
    });

    [RelayCommand(CanExecute = nameof(CanUseProfileCommands))]
    private Task RefreshAsync() => RunAsync(async token =>
    {
        string directory = Directory;
        var selected = SelectedRevision;
        ResetRecipients();
        RecipientRosterCompletion = Task.CompletedTask;
        long scan = RosterRequest;
        var revisions = await Stores(directory).ListAsync(token).ConfigureAwait(continueOnCapturedContext: true);
        if (IsDisposed || token.IsCancellationRequested || Directory != directory || scan != RosterRequest) return;
        Revisions = revisions;
        SelectedRevision = selected is null ? null : revisions.FirstOrDefault(revision =>
            revision.ProfileId == selected.ProfileId && revision.SnapshotId == selected.SnapshotId &&
            revision.Kind == selected.Kind);
    });

    [RelayCommand(CanExecute = nameof(CanUseProfileCommands))]
    private Task CreateDeviceKeyAsync() => RunAsync(async token =>
    {
        using OsKeyringResult result = await _keyring.CreateAsync(OsKeyringPurpose.NativeRecipient, token).ConfigureAwait(continueOnCapturedContext: true);
        // Retain an uncertain creation identifier so the operator can investigate rather than create silently.
        if (result.KeyId != Guid.Empty) DeviceKeyId = result.KeyId.ToString("D");
        Status = "profile-keyring-" + result.Status;
    });

    public Task OpenAsync(string passphrase) => RunAsync(async operation =>
    {
        DefinitionFormModel form = operation.ExpectedForm ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        ProfileRevisionDescriptor revision = SelectedRevision ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (revision.Kind != ProfileFileKind.Encrypted) throw new ProfileException(ProfileFailureCode.InvalidPayload);
        ProfileRecipientChoice choice = SelectedRecipient is { } selected && RecipientOptions.Contains(selected)
            ? selected.Choice : throw new ProfileException(ProfileFailureCode.InvalidContainer);
        long rosterRequest = RosterRequest;
        bool IsSelectionCurrent() => !IsDisposed && rosterRequest == RosterRequest &&
            ReferenceEquals(objA: choice, objB: SelectedRecipient?.Choice);
        if (!await _persistence.OpenAsync(operation, form, choice, IsSelectionCurrent,
                directory: Directory, passphrase: passphrase).ConfigureAwait(continueOnCapturedContext: true)) return;
        RecoveryReference = null;
        RecoveryStatus = string.Empty;
        Status = "profile-opened";
    }, replacingWorkspace: true);

    public Task SaveAsync(string passphrase, string confirmation) => RunAsync(token =>
        _persistence.SaveAsync(this, passphrase: passphrase, confirmation: confirmation, RecordReference, token));

    private void RecordReference(ProfileRecoveryReference reference)
    {
        RecoveryReference = reference;
        RecoveryStatus = reference.State.ToString();
    }

    public Task CheckRecoveryAsync(string passphrase) => RunAsync(async token =>
    {
        if (RecoveryReference is null || SelectedRevision is null || SelectedRecipient is not { } selected ||
            !RecipientOptions.Contains(selected))
        {
            Status = "profile-trusted-reference-unavailable";
            return;
        }
        long request = RosterRequest;
        byte[] material = DesktopProfilePersistence.Encode(passphrase);
        try
        {
            ProfileRecoveryResult result = await ProfileRecoveryVerifier.VerifySelectedAsync(Stores(Directory),
                selected.Choice, RecoveryReference, material, token).ConfigureAwait(continueOnCapturedContext: true);
            if (IsDisposed || request != RosterRequest || !ReferenceEquals(objA: selected, objB: SelectedRecipient)) return;
            RecoveryStatus = result.State.ToString();
            Status = "profile-recovery-" + result.Failure;
        }
        finally { CryptographicOperations.ZeroMemory(material); }
    });

    public Task CompareAsync() => RunAsync(async token =>
    {
        DefinitionFormModel form = Workspace.Form ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (SelectedRevision?.Kind == ProfileFileKind.Comparison && form.Profile is null)
        {
            Status = await _persistence.CompareBaselineAsync(form, SelectedRevision, this, token)
                .ConfigureAwait(continueOnCapturedContext: true);
        }
        else if (form.Profile is { } profile)
            Status = profile.Upgrade.SourceSchemaAvailable ? "profile-revalidation-required" : "profile-schema-unavailable";
        else Status = "profile-unavailable";
    });

    public bool Replace(BlindSecretSlot? slot, bool confirmed)
    {
        if (IsDisposed || slot is null || !confirmed || Workspace.IsBusy) return false;
        DefinitionFormModel? form = Workspace.Form;
        if (form is null || !MatchesSlotSnapshot(form) || !_slots.Any(current => ReferenceEquals(objA: current, objB: slot)))
            return false;
        bool replaced = form.ReplaceRetainedProfileValue(DefinitionPath.Parse(slot.Path), null, confirmed: true);
        RefreshSlots();
        OnPropertyChanged(nameof(RetainedSlots));
        OnPropertyChanged(nameof(RetainedSlotRows));
        return replaced;
    }

    private bool MatchesSlotSnapshot(DefinitionFormModel form) =>
        ReferenceEquals(objA: form, objB: _slotForm) && form.InputRevision == _slotRevision &&
        form.Profile?.ProfileId == _slotProfile?.ProfileId && form.Profile?.SnapshotId == _slotProfile?.SnapshotId;

    private void RefreshSlots()
    {
        _slotForm = Workspace.Form;
        _slotProfile = Profile;
        if (_slotProfile is { } held)
            ModeIndex = held.Mode == ProfileProtectionMode.ImportUpgradeOnly ? 1 : 2;
        _slotRevision = _slotForm?.InputRevision ?? 0;
        _slots = _slotProfile?.Slots.ToArray() ?? [];
    }

    private Task RunAsync(Func<CancellationToken, Task> action) =>
        RunAsync(operation => action(operation.Token), replacingWorkspace: false);

    internal void ReportActionFailure()
    {
        if (!IsDisposed) Status = "profile-operation-failed";
    }

    private async Task RunAsync(Func<DesktopOperation, Task> action, bool replacingWorkspace)
    {
        if (!CanUseProfileCommands() || (!replacingWorkspace && Workspace.IsBusy)) return;
        using DesktopOperation? operation = replacingWorkspace
            ? DesktopOperation.BeginAdmission(_messenger)
            : DesktopOperation.Begin(_messenger, "profile");
        if (operation is null) return;
        try { await action(operation).ConfigureAwait(continueOnCapturedContext: true); }
        catch (ProfileException exception) { ReportFailure(operation, "profile-" + exception.Code); }
        catch (ProfileRecoveryException exception) { ReportFailure(operation, "profile-" + exception.Failure); }
        catch (ProfileVaultStoreException exception) { ReportFailure(operation, "profile-storage-" + exception.Status); }
        catch (OsKeyringException exception) { ReportFailure(operation, "profile-keyring-" + exception.Status); }
        catch (DefinitionException exception) { ReportFailure(operation, "profile-definition-" + exception.Code); }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
        {
            if (!replacingWorkspace && !IsDisposed) Status = "profile-cancelled";
        }
        finally
        {
            operation.Finish();
            OnPropertyChanged(nameof(RecoveryReference));
            OnPropertyChanged(nameof(HasRecoveryReference));
            NotifyProfileChanged();
        }
    }

    private void ReportFailure(DesktopOperation operation, string status)
    {
        if (operation.IsCurrent) Status = status;
    }

    public void Dispose()
    {
        IsDisposed = true;
        Workspace.PropertyChanged -= WorkspaceChanged;
        RecoveryReference = null;
        _slots = [];
        _slotForm = null;
        _slotProfile = null;
    }
}
