namespace Configurator.Desktop.ViewModels;

using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Artifacts.Profiles;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Services;
using Configurator.Presentation;

/// <summary>Adapts deliberate native actions; the form remains the sole retained-profile custodian.</summary>
public sealed partial class ProfileManagerViewModel : ObservableObject, IDisposable
{
    private readonly FormWorkspaceViewModel _workspace;
    private readonly IMessenger _messenger;
    private readonly Func<string, IProfileVaultStore> _stores;
    private readonly IOsKeyringProvider _keyring;
    private readonly IStorageDialogService? _dialogs;
    private ProfileRecoveryReference? _reference;
    private IReadOnlyList<BlindSecretSlot> _slots = [];
    private DefinitionFormModel? _slotForm;
    private ProfileComparisonProjection? _slotProfile;
    private long _slotRevision;
    private bool _disposed;

    public ProfileManagerViewModel(FormWorkspaceViewModel workspace, IMessenger messenger,
        Func<string, IProfileVaultStore>? stores = null, IOsKeyringProvider? keyring = null,
        IStorageDialogService? dialogs = null)
    {
        _workspace = workspace;
        _messenger = messenger;
        _stores = stores ?? (root => new LocalProfileVaultStore(root));
        _keyring = keyring ?? new OsKeyringProvider();
        _dialogs = dialogs;
        workspace.PropertyChanged += WorkspaceChanged;
    }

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

    private bool CanUseProfileCommands() => !_disposed && !_workspace.IsLocalWorkspace;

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
    private long _rosterRequest;
    internal Task RecipientRosterCompletion { get; private set; } = Task.CompletedTask;
    public sealed record ProfileRecipientOption(ProfileRecipientChoice Choice, string Label);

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
            ? ReadRecipientsAsync(value, Directory, _rosterRequest) : Task.CompletedTask;
    }

    partial void OnSelectedRecipientChanged(ProfileRecipientOption? value) =>
        RecoveryStatus = _reference?.State.ToString() ?? string.Empty;

    private void ResetRecipients()
    {
        checked { _rosterRequest++; }
        SelectedRecipient = null;
        RecipientOptions = [];
        RecoveryStatus = _reference?.State.ToString() ?? string.Empty;
    }

    private async Task ReadRecipientsAsync(ProfileRevisionDescriptor revision, string directory, long request)
    {
        try
        {
            var choices = await ProfileRecipientRoster.ReadAsync(_stores(directory), revision);
            if (_disposed || request != _rosterRequest) return;
            RecipientOptions = Array.AsReadOnly(choices.Select(choice => new ProfileRecipientOption(choice,
                _workspace.Strings.Read(choice.Method == ProfileRecipientMethod.DeviceKey
                    ? "ProfileDeviceRecipient" : "ProfilePortableRecipient") +
                (choice.MethodCount > 1 ? " " + choice.Ordinal.ToString(_workspace.Strings.Culture) : string.Empty))).ToArray());
        }
        catch (ProfileException)
        {
            if (!_disposed && request == _rosterRequest) Status = "profile-InvalidContainer";
        }
        catch (ProfileVaultStoreException exception)
        {
            if (!_disposed && request == _rosterRequest) Status = "profile-storage-" + exception.Status;
        }
    }
    public ProfileComparisonProjection? Profile => _workspace.Form?.Profile;
    public string AuthenticatedModeDescription => Profile?.Mode switch
    {
        ProfileProtectionMode.ImportUpgradeOnly => _workspace.Strings["ProfileModeImportUpgradeOnly"],
        ProfileProtectionMode.InspectableEncrypted => _workspace.Strings["ProfileModeInspectableEncrypted"],
        _ => string.Empty
    };
    public IReadOnlyList<BlindSecretSlot> RetainedSlots => _slots;
    public sealed record RetainedSlotRow(BlindSecretSlot Slot, string Path, string Status);
    public sealed record ProfileFindingRow(string Path, string Status);

    public IReadOnlyList<RetainedSlotRow> RetainedSlotRows => _slots.Select(slot => new RetainedSlotRow(
        slot, Path: slot.Path, Status: _workspace.Strings[slot.IsRetained ? "ProfileSlotHeld" : "ProfileSlotRetired"])).ToArray();

    public IReadOnlyList<ProfileFindingRow> UpgradeFields => _slotProfile?.Upgrade.Fields.Select(finding =>
        new ProfileFindingRow(Path: finding.FieldPath, Status: _workspace.Strings.Format("ProfileFieldFinding",
            _workspace.Strings["ProfileEligibility" + finding.Eligibility],
            _workspace.Strings["ProfileComparison" + finding.Comparison]))).ToArray() ?? [];

    public IReadOnlyList<ProfileFindingRow> SchemaChanges => _slotProfile?.Upgrade.SchemaDeltas.Select(change =>
        new ProfileFindingRow(Path: change.SchemaPath, Status: _workspace.Strings["ProfileSchemaChange" + change.Kind])).ToArray() ?? [];
    public string ReviewedProfile => "\u2066RFC 7516 JSON JWE / A256GCM / PBES2-HS512+A256KW / PBKDF2-HMAC-SHA512 600000\u2069";
    public bool HasProfile => Profile is not null;
    public ProfileRecoveryReference? RecoveryReference => _reference;
    public bool HasRecoveryReference => _reference is not null;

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
            RefreshSlots();
            OnPropertyChanged(nameof(Profile));
            OnPropertyChanged(nameof(AuthenticatedModeDescription));
            OnPropertyChanged(nameof(HasProfile));
            OnPropertyChanged(nameof(RetainedSlots));
            OnPropertyChanged(nameof(RetainedSlotRows));
            OnPropertyChanged(nameof(UpgradeFields));
            OnPropertyChanged(nameof(SchemaChanges));
            OnPropertyChanged(nameof(RecoveryReference));
            OnPropertyChanged(nameof(HasRecoveryReference));
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseProfileCommands))]
    private Task BrowseDirectoryAsync() => RunAsync(async token =>
    {
        if (_dialogs is null) return;
        string previous = Directory;
        var result = await _dialogs.SelectAsync(DesktopPathSelectionKind.ProfileDirectory, token);
        if (_disposed || token.IsCancellationRequested || Directory != previous) return;
        if (result.Status == StorageSelectionStatus.Selected && result.Value is not null &&
            AvaloniaStorageDialogService.TryGetLocalPath(result.Value, out string path))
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
        long scan = _rosterRequest;
        var revisions = await _stores(directory).ListAsync(token);
        if (_disposed || token.IsCancellationRequested || Directory != directory || scan != _rosterRequest) return;
        Revisions = revisions;
        SelectedRevision = selected is null ? null : revisions.FirstOrDefault(revision =>
            revision.ProfileId == selected.ProfileId && revision.SnapshotId == selected.SnapshotId &&
            revision.Kind == selected.Kind);
    });

    [RelayCommand(CanExecute = nameof(CanUseProfileCommands))]
    private Task CreateDeviceKeyAsync() => RunAsync(async token =>
    {
        using OsKeyringResult result = await _keyring.CreateAsync(OsKeyringPurpose.NativeRecipient, token);
        // Retain an uncertain creation identifier so the operator can investigate rather than create silently.
        if (result.KeyId != Guid.Empty) DeviceKeyId = result.KeyId.ToString("D");
        Status = "profile-keyring-" + result.Status;
    });

    public Task OpenAsync(string passphrase) => RunAsync(async operation =>
    {
        CancellationToken token = operation.Token;
        DefinitionFormModel form = operation.ExpectedForm ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        ProfileRevisionDescriptor revision = SelectedRevision ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (revision.Kind != ProfileFileKind.Encrypted) throw new ProfileException(ProfileFailureCode.InvalidPayload);
        ProfileRecipientChoice choice = SelectedRecipient is { } selected && RecipientOptions.Contains(selected)
            ? selected.Choice : throw new ProfileException(ProfileFailureCode.InvalidContainer);
        long rosterRequest = _rosterRequest;
        bool IsSelectionCurrent() => !_disposed && rosterRequest == _rosterRequest &&
            ReferenceEquals(objA: choice, objB: SelectedRecipient?.Choice);
        byte[] material = Encode(passphrase);
        DefinitionFormModel? candidate = null;
        try
        {
            var store = _stores(Directory);
            using var codec = new NativeProfileContainerCodec();
            // Resume on the native owner context before synchronous form adoption.
            // The shell token fences all input/replacement changes during native work.
            UnlockedProfile unlocked = await codec.OpenSelectedAsync(store, choice, material, _keyring, token);
            bool transferred = false;
            try
            {
                token.ThrowIfCancellationRequested();
                if (!IsSelectionCurrent()) return;
                candidate = new DefinitionFormModel(form.Definition);
                bool opened = await new DefinitionFormModel.ProfileActions(_workspace.Profiles!.Target, candidate).OpenAsync(_ =>
                {
                    transferred = true;
                    return Task.FromResult(unlocked);
                }, token);
                if (opened)
                {
                    Task<bool>? replacement = null;
                    _messenger.Send(new WorkspaceReplacementRequestedMessage(operation, _workspace.Profiles!.Target, Candidate: candidate, ExpectedForm: form,
                        operation.ExpectedRevision, Interactive: true, value => replacement = value, IsSelectionCurrent));
                    if (replacement is null || !await replacement) return;
                    candidate = null;
                    _reference = null;
                    RecoveryStatus = string.Empty;
                    Status = "profile-opened";
                }
            }
            finally { if (!transferred) unlocked.Dispose(); }
        }
        finally
        {
            candidate?.Dispose();
            CryptographicOperations.ZeroMemory(material);
        }
    }, replacingWorkspace: true);

    public Task SaveAsync(string passphrase, string confirmation) => RunAsync(async token =>
    {
        DefinitionFormModel form = _workspace.Form ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (ModeIndex is < 0 or > 3) throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (ModeIndex == 3)
        {
            _messenger.Send(new FocusRequestedMessage("SelectOutput"));
            Status = "profile-target-output";
            return;
        }
        var store = _stores(Directory);
        Guid snapshotId = Guid.NewGuid();
        if (ModeIndex == 0)
        {
            // An ordinary snapshot is incomplete after blind open; never silently turn it into a baseline.
            if (form.Profile is not null) throw new ProfileException(ProfileFailureCode.InvalidPayload);
            Guid profileId = Guid.NewGuid();
            byte[] baseline = CompareBaselineCodec.Serialize(CompareBaselineCodec.Create(_workspace.Profiles!.Target,
                form.Snapshot(), profileId: profileId, snapshotId: snapshotId, EnvironmentContext));
            try { Report(await store.SaveAsync(profileId: profileId, snapshotId: snapshotId, ProfileFileKind.Comparison, baseline, token)); }
            finally { CryptographicOperations.ZeroMemory(baseline); }
            return;
        }
        byte[] material = Encode(passphrase);
        byte[]? confirmed = null;
        byte[]? payload = null;
        try
        {
            confirmed = Encode(confirmation);
            if (!CryptographicOperations.FixedTimeEquals(left: material, right: confirmed))
                throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
            if (material.Length > 0) ProfileContainerPolicy.ValidatePassphrase(material, creating: true);
            using OsKeyringResult? device = await LookupDeviceAsync(token);
            token.ThrowIfCancellationRequested();
            using var codec = new NativeProfileContainerCodec(device?.Lease);
            IReadOnlyList<ReadOnlyMemory<byte>> recipients = material.Length == 0 ? [] : [material];
            ProfileSealedSnapshot? sealedProfile;
            if (form.Profile is { } held)
                sealedProfile = await form.SealProfileAsync(codec, snapshotId, recipients,
                    AcknowledgeDeviceOnly ? held.ProfileId : null, token);
            else
            {
                Guid profileId = Guid.NewGuid();
                payload = ProfilePayloadCodec.Serialize(_workspace.Profiles!.Target, form.Snapshot(),
                    ModeIndex == 1 ? ProfileProtectionMode.ImportUpgradeOnly : ProfileProtectionMode.InspectableEncrypted,
                    profileId: profileId, snapshotId: snapshotId, definitionSource: "local", environmentContext: EnvironmentContext);
                using UnlockedProfile fresh = ProfilePayloadCodec.Admit(payload);
                sealedProfile = await ProfileRecipientLifecycle.SealAsync(fresh, codec, recipients,
                    AcknowledgeDeviceOnly ? profileId : null, token);
            }
            using (sealedProfile)
            {
                if (sealedProfile is null) { Status = "profile-stale"; return; }
                byte[] encrypted = sealedProfile.CopyContainer();
                try
                {
                    ProfileRecoveryReference reference = sealedProfile.Reference;
                    var result = await store.SaveAsync(profileId: reference.ProfileId, snapshotId: reference.SnapshotId,
                        ProfileFileKind.Encrypted, encrypted, token);
                    Report(result);
                    if (result.Outcomes.Count > 0 && result.Outcomes.All(outcome => outcome.Result?.InstallationEstablished == true))
                    {
                        _reference = reference;
                        RecoveryStatus = reference.State.ToString();
                    }
                }
                finally { CryptographicOperations.ZeroMemory(encrypted); }
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
            if (confirmed is not null) CryptographicOperations.ZeroMemory(confirmed);
            if (payload is not null) CryptographicOperations.ZeroMemory(payload);
        }
    });

    public Task CheckRecoveryAsync(string passphrase) => RunAsync(async token =>
    {
        if (_reference is null || SelectedRevision is null || SelectedRecipient is not { } selected ||
            !RecipientOptions.Contains(selected))
        {
            Status = "profile-trusted-reference-unavailable";
            return;
        }
        long request = _rosterRequest;
        byte[] material = Encode(passphrase);
        try
        {
            ProfileRecoveryResult result = await ProfileRecoveryVerifier.VerifySelectedAsync(_stores(Directory),
                selected.Choice, _reference, material, token);
            if (_disposed || request != _rosterRequest || !ReferenceEquals(objA: selected, objB: SelectedRecipient)) return;
            RecoveryStatus = result.State.ToString();
            Status = "profile-recovery-" + result.Failure;
        }
        finally { CryptographicOperations.ZeroMemory(material); }
    });

    public Task CompareAsync() => RunAsync(async token =>
    {
        DefinitionFormModel form = _workspace.Form ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (SelectedRevision?.Kind == ProfileFileKind.Comparison && form.Profile is null)
        {
            byte[] bytes = await _stores(Directory).ReadAsync(SelectedRevision, token);
            try
            {
                CompareBaselineSnapshot baseline = CompareBaselineCodec.ParseJson(bytes);
                CompareBaselineSnapshot current = CompareBaselineCodec.Create(_workspace.Profiles!.Target, form.Snapshot(),
                    profileId: baseline.ProfileId, snapshotId: Guid.NewGuid(), EnvironmentContext);
                Status = baseline.DefinitionDigest != current.DefinitionDigest ? "profile-schema-unavailable" :
                    JsonElement.DeepEquals(element1: baseline.PublicValues, element2: current.PublicValues)
                        ? "profile-public-unchanged-secret-unavailable" : "profile-public-changed-secret-unavailable";
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        else if (form.Profile is { } profile)
            Status = profile.Upgrade.SourceSchemaAvailable ? "profile-revalidation-required" : "profile-schema-unavailable";
        else Status = "profile-unavailable";
    });

    public bool Replace(BlindSecretSlot? slot, bool confirmed)
    {
        if (_disposed || slot is null || !confirmed || _workspace.IsBusy) return false;
        DefinitionFormModel? form = _workspace.Form;
        if (form is null || !ReferenceEquals(objA: form, objB: _slotForm) || form.InputRevision != _slotRevision ||
            form.Profile?.ProfileId != _slotProfile?.ProfileId || form.Profile?.SnapshotId != _slotProfile?.SnapshotId ||
            !_slots.Any(current => ReferenceEquals(objA: current, objB: slot))) return false;
        bool replaced = form.ReplaceRetainedProfileValue(DefinitionPath.Parse(slot.Path), null, confirmed: true);
        RefreshSlots();
        OnPropertyChanged(nameof(RetainedSlots));
        OnPropertyChanged(nameof(RetainedSlotRows));
        return replaced;
    }

    private void RefreshSlots()
    {
        _slotForm = _workspace.Form;
        _slotProfile = Profile;
        if (_slotProfile is { } held)
            ModeIndex = held.Mode == ProfileProtectionMode.ImportUpgradeOnly ? 1 : 2;
        _slotRevision = _slotForm?.InputRevision ?? 0;
        _slots = _slotProfile?.Slots.ToArray() ?? [];
    }

    private async ValueTask<OsKeyringResult?> LookupDeviceAsync(CancellationToken token)
    {
        if (!UseDevice) return null;
        if (!Guid.TryParse(DeviceKeyId, out Guid id)) throw new OsKeyringException(OsKeyringStatus.InvalidRequest);
        OsKeyringResult result = await _keyring.LookupAsync(id, OsKeyringPurpose.NativeRecipient, token);
        if (result.Status == OsKeyringStatus.Success && result.Lease is not null) return result;
        OsKeyringStatus status = result.Status;
        result.Dispose();
        throw new OsKeyringException(status);
    }

    private static byte[] Encode(string value)
    {
        if (value.Length > ProfileContainerPolicy.MaximumPassphraseUtf8Bytes)
            throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
        try { return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetBytes(value); }
        catch (EncoderFallbackException) { throw new ProfileException(ProfileFailureCode.InvalidPassphrase); }
    }

    private void Report(ProtectedArtifactBundleResult result) =>
        Status = "profile-publication:" + result.CompletionCode + ":cleanup=" + result.CleanupFailed + ":" +
            string.Join(",", result.Outcomes.Select(outcome => outcome.Result?.ToString() ?? "unattempted"));

    private Task RunAsync(Func<CancellationToken, Task> action) =>
        RunAsync(operation => action(operation.Token), replacingWorkspace: false);

    internal void ReportActionFailure()
    {
        if (!_disposed) Status = "profile-operation-failed";
    }

    private async Task RunAsync(Func<DesktopOperation, Task> action, bool replacingWorkspace)
    {
        if (!CanUseProfileCommands() || (!replacingWorkspace && _workspace.IsBusy)) return;
        using DesktopOperation? operation = replacingWorkspace
            ? DesktopOperation.BeginAdmission(_messenger)
            : DesktopOperation.Begin(_messenger, "profile");
        if (operation is null) return;
        try { await action(operation); }
        catch (ProfileException exception) { if (operation.IsCurrent) Status = "profile-" + exception.Code; }
        catch (ProfileRecoveryException exception) { if (operation.IsCurrent) Status = "profile-" + exception.Failure; }
        catch (ProfileVaultStoreException exception) { if (operation.IsCurrent) Status = "profile-storage-" + exception.Status; }
        catch (OsKeyringException exception) { if (operation.IsCurrent) Status = "profile-keyring-" + exception.Status; }
        catch (DefinitionException exception) { if (operation.IsCurrent) Status = "profile-definition-" + exception.Code; }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
        {
            if (!replacingWorkspace && !_disposed) Status = "profile-cancelled";
        }
        finally
        {
            operation.Finish();
            OnPropertyChanged(nameof(RecoveryReference));
            OnPropertyChanged(nameof(HasRecoveryReference));
            RefreshSlots();
            OnPropertyChanged(nameof(Profile));
            OnPropertyChanged(nameof(AuthenticatedModeDescription));
            OnPropertyChanged(nameof(HasProfile));
            OnPropertyChanged(nameof(RetainedSlots));
            OnPropertyChanged(nameof(RetainedSlotRows));
            OnPropertyChanged(nameof(UpgradeFields));
            OnPropertyChanged(nameof(SchemaChanges));
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _workspace.PropertyChanged -= WorkspaceChanged;
        _reference = null;
        _slots = [];
        _slotForm = null;
        _slotProfile = null;
    }
}
