namespace Configurator.Browser.Coordination;

using System.Text.Json;
using Configurator.Browser.Profiles;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Presentation;
using Microsoft.JSInterop;

/// <summary>Arbitrates worker custody, cancellation, and form revision changes for one editor.</summary>
internal sealed class BrowserProfileVaultSession : IAsyncDisposable
{
    internal IJSRuntime Javascript { get; }
    internal BrowserDefinitionRegistry Registry { get; }
    internal DefinitionProfileActions Profiles { get; }
    internal DefinitionFormModel Form { get; }
    internal ProfileWorkerClient? RecoveryWorker { get; set; }
    internal BrowserArtifactExport? ComparisonExport { get; set; }
    internal ProfileWorkerField[] Fields { get; set; } = [];
    internal ProfileRecoveryReference? RecoveryReference { get; set; }
    internal string ArtifactId { get; set; } = string.Empty;
    internal string Status { get; set; } = "ProfileLocalOnly";
    internal string? Code { get; set; }
    internal string? Replacement { get; set; }
    internal ProfileProtectionMode Mode { get; set; } = ProfileProtectionMode.ImportUpgradeOnly;
    internal int RecipientIndex { get; set; }
    internal int RecoveryIndex { get; set; }
    internal bool AddRecovery { get; set; }
    internal bool InspectConfirmed { get; set; }
    internal bool Adopting { get; set; }
    internal long FileKey { get; set; }
    internal long HeadingFocusGeneration { get; set; }

    private readonly Func<ProfileWorkerAuthority> _captureAuthority;
    private readonly Func<bool> _isReady;

    private ProfileWorkerClient? _worker;
    private Action? _cancelOperation;
    private bool _retired;
    private bool _disposed;

    internal BrowserProfileVaultSession(
        Definition target, DefinitionFormModel form,
        IJSRuntime javascript,
        BrowserDefinitionRegistry registry,
        Func<ProfileWorkerAuthority> captureAuthority,
        Func<bool>? isReady = null)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(javascript);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(captureAuthority);

        Profiles = new(target, form);
        Form = form;
        Javascript = javascript;
        Registry = registry;
        _captureAuthority = captureAuthority;
        _isReady = isReady ?? (static () => true);
        SyncEligibleArtifacts();
        Form.InputChanged += OnFormInputChanged;
    }

    internal event Action? Changed;

    internal event Action? CredentialsCleared;

    internal bool IsBusy => _cancelOperation is not null;

    internal bool Ready => !_disposed && !_retired && _isReady();

    internal bool Consented => Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserSecretsEnabled;

    internal ProfileWorkerAuthority CaptureAuthority() => _captureAuthority();

    internal bool IsCurrent(ProfileWorkerAuthority captured) =>
        !_disposed && !_retired && _isReady() && captured == _captureAuthority();

    internal bool CanStart(ProfileWorkerAuthority captured, bool needsConsent) =>
        IsCurrent(captured) && !IsBusy && (!needsConsent || captured.ConsentGranted && Consented);

    internal void SyncEligibleArtifacts()
    {
        if (!Form.EligibleArtifacts.Any(artifact => artifact.Id == ArtifactId))
            ArtifactId = Form.EligibleArtifacts.Count == 0 ? string.Empty : Form.EligibleArtifacts[0].Id;
    }

    internal void Cancel(ProfileWorkerAuthority captured)
    {
        if (!IsCurrent(captured)) return;
        _cancelOperation?.Invoke();
        Form.CloseBrowserProfile();
        RetireWorkers();
        if (ComparisonExport is not null) _ = ComparisonExport.InvalidateAsync().AsTask();
        Status = "ProfileCancelled";
        Code = null;
        NotifyChanged();
    }

    /// <summary>
    /// Synchronously unsubscribes form listeners, cancels in-flight work, closes adopted profile
    /// custody while the form is still alive, and retires all owned workers.
    /// </summary>
    internal void RetireSynchronously()
    {
        if (_retired) return;
        _retired = true;
        Form.InputChanged -= OnFormInputChanged;
        _cancelOperation?.Invoke();
        _cancelOperation = null;
        if (ComparisonExport is not null) _ = ComparisonExport.InvalidateAsync().AsTask();
        Form.CloseBrowserProfile();
        _worker?.Dispose();
        _worker = null;
        RecoveryWorker?.Dispose();
        RecoveryWorker = null;
        Fields = [];
        RecoveryReference = null;
        Replacement = null;
        InspectConfirmed = false;
        ++FileKey;
        NotifyCredentialsCleared();
        Changed = null;
        CredentialsCleared = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        RetireSynchronously();
        if (ComparisonExport is not null)
        {
            await ComparisonExport.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
            ComparisonExport = null;
        }
        GC.SuppressFinalize(this);
    }

    internal ProfileWorkerClient Worker => _worker ??= new(
        Javascript as IJSInProcessRuntime ?? throw new ProfileException(ProfileFailureCode.ModeRestricted),
        _captureAuthority);

    private void OnFormInputChanged(object? sender, EventArgs args)
    {
        if (_disposed || _retired) return;
        bool consentRevoked = !Consented;
        bool hadState = HasTransientState(consentRevoked);

        DiscardWorkerOutput();
        if (ComparisonExport is not null) _ = ComparisonExport.InvalidateAsync().AsTask();
        if (Adopting) return;

        Fields = [];
        Replacement = null;
        InspectConfirmed = false;
        string? previousArtifact = ArtifactId;
        SyncEligibleArtifacts();
        bool artifactChanged = !string.Equals(a: previousArtifact, b: ArtifactId, StringComparison.Ordinal);
        if (consentRevoked)
            RecoveryReference = null;

        NotifyCredentialsCleared();
        CancelInvalidWork(consentRevoked);
        if (hadState || artifactChanged || consentRevoked)
            NotifyChanged();
    }

    private bool HasTransientState(bool consentRevoked) =>
        Fields.Length > 0
            || Replacement is not null
            || InspectConfirmed
            || (RecoveryReference is not null && consentRevoked)
            || _worker is not null
            || RecoveryWorker is not null
            || ComparisonExport is not null
            || IsBusy;

    private void CancelInvalidWork(bool consentRevoked)
    {
        if (IsBusy)
        {
            _cancelOperation?.Invoke();
            Form.CloseBrowserProfile();
            RetireWorkers();
            Status = "ProfileCancelled";
        }
        else if (consentRevoked)
        {
            RetireWorkers();
        }
    }

    internal void RetireWorkers()
    {
        try { _worker?.Retire(); }
        catch (JSException) { Code = "profile-worker-retirement-failed"; }
        try { RecoveryWorker?.Retire(); }
        catch (JSException) { Code = "profile-worker-retirement-failed"; }
        Fields = [];
        Replacement = null;
        InspectConfirmed = false;
        ++FileKey;
        NotifyCredentialsCleared();
    }

    internal void DiscardWorkerOutput()
    {
        try { _worker?.DiscardOutput(); }
        catch (JSException)
        {
            // The client changes its channel before entering JS. A failed host cleanup must
            // not interrupt the form's synchronous revision or consent retirement.
            RetireWorkers();
            Code = "profile-worker-retirement-failed";
        }
    }

    internal async Task RunAsync(
        ProfileWorkerAuthority captured,
        bool needsConsent,
        Func<CancellationToken, Task> action)
    {
        if (!CanStart(captured, needsConsent)) return;
        using var operation = new CancellationTokenSource();
        Action cancel = operation.Cancel;
        _cancelOperation = cancel;
        Status = "ProfileWorking";
        Code = null;
        NotifyChanged();
        try
        {
            if (!IsCurrent(captured) || operation.IsCancellationRequested) return;
            await action(operation.Token).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            if (IsCurrent(captured)) Status = "ProfileCancelled";
        }
        catch (Exception exception) when (exception is ProfileException or ProfileRecoveryException or
            DefinitionException or IOException or JSException or JsonException or ArgumentException)
        {
            // Containment reason: Report a value-free profile rejection for known operation faults, without updating a retired controller.
            if (IsCurrent(captured) && !operation.IsCancellationRequested) Reject(exception);
        }
        finally
        {
            if (ReferenceEquals(objA: _cancelOperation, objB: cancel))
            {
                _cancelOperation = null;
                NotifyCredentialsCleared();
                if (!_disposed && !_retired) NotifyChanged();
            }
        }
    }

    private void Reject(Exception exception)
    {
        if (_disposed || _retired) return;
        Status = "ProfileRejected";
        Code = exception switch
        {
            ProfileException profile => profile.Code.ToString(),
            ProfileRecoveryException recovery => recovery.Failure.ToString(),
            DefinitionException definition => definition.Code,
            _ => "profile-input-rejected"
        };
    }

    internal void NotifyChanged() => Changed?.Invoke();

    internal void NotifyCredentialsCleared() => CredentialsCleared?.Invoke();
}
