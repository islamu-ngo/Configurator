namespace Configurator.Browser.Coordination;

using System.Globalization;
using Configurator.Browser.Profiles;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

/// <summary>
/// Editor-scoped controller owning dedicated profile worker custody, comparison results, and recovery
/// references across transient panel mounts. Never stores or accepts string passphrases.
/// </summary>
public sealed class BrowserProfileVaultController : IAsyncDisposable
{
    private readonly BrowserProfileVaultSession _session;
    private readonly BrowserProfileFiles _files;

    internal BrowserProfileVaultController(
        Definition target, DefinitionFormModel form,
        IJSRuntime javascript,
        BrowserDefinitionRegistry registry,
        Func<ProfileWorkerAuthority> captureAuthority,
        Func<bool>? isReady = null)
    {
        _session = new(target, form, javascript, registry, captureAuthority, isReady);
        _files = new(_session);
    }

    internal event Action? Changed
    {
        add => _session.Changed += value;
        remove => _session.Changed -= value;
    }

    internal event Action? CredentialsCleared
    {
        add => _session.CredentialsCleared += value;
        remove => _session.CredentialsCleared -= value;
    }

    public DefinitionFormModel Form => _session.Form;

    internal IReadOnlyList<ProfileWorkerField> Fields => _session.Fields;

    public ProfileRecoveryReference? RecoveryReference => _session.RecoveryReference;

    public string Status => _session.Status;

    public string? Code => _session.Code;

    public string? Replacement => _session.Replacement;

    public bool InspectConfirmed => _session.InspectConfirmed;

    public string ArtifactId => _session.ArtifactId;

    public ProfileProtectionMode Mode => _session.Mode;

    public int RecipientIndex => _session.RecipientIndex;

    public int RecoveryIndex => _session.RecoveryIndex;

    public bool AddRecovery => _session.AddRecovery;

    public long FileKey => _session.FileKey;

    public long HeadingFocusGeneration => _session.HeadingFocusGeneration;

    public bool IsBusy => _session.IsBusy;
    public bool Ready => _session.Ready;
    public bool Consented => _session.Consented;

    internal ProfileWorkerAuthority CaptureAuthority() => _session.CaptureAuthority();
    internal bool IsCurrent(ProfileWorkerAuthority captured) => _session.IsCurrent(captured);
    public void SyncEligibleArtifacts() => _session.SyncEligibleArtifacts();
    internal void Cancel(ProfileWorkerAuthority captured) => _session.Cancel(captured);

    internal void RetryProfileTask(ProfileWorkerAuthority captured)
    {
        if (!IsCurrent(captured) || IsBusy) return;
        _session.Status = "ProfileLocalOnly";
        _session.Code = null;
        ++_session.HeadingFocusGeneration;
        _session.NotifyChanged();
    }

    internal void ReportRejected(ProfileWorkerAuthority captured, ProfileFailureCode code)
    {
        if (!IsCurrent(captured) || IsBusy) return;
        _session.Status = "ProfileRejected";
        _session.Code = code.ToString();
        _session.NotifyCredentialsCleared();
        _session.NotifyChanged();
    }

    internal void SetInspectConfirmed(ProfileWorkerAuthority captured, bool confirmed)
    {
        if (!IsCurrent(captured) || IsBusy) return;
        _session.InspectConfirmed = confirmed;
        _session.NotifyChanged();
    }

    internal void SetArtifactId(ProfileWorkerAuthority captured, string artifactId)
    {
        if (!IsCurrent(captured) || IsBusy) return;
        _session.ArtifactId = artifactId ?? string.Empty;
        _session.NotifyChanged();
    }

    internal void SetMode(ProfileWorkerAuthority captured, ProfileProtectionMode mode)
    {
        if (!IsCurrent(captured) || IsBusy || !Consented) return;
        _session.Mode = mode;
        _session.NotifyChanged();
    }

    internal void SetRecipientIndex(ProfileWorkerAuthority captured, string? rawIndex, bool recovery)
    {
        if (!IsCurrent(captured) || IsBusy || !Consented ||
            !int.TryParse(rawIndex, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index is < 0 or > 7)
            return;
        if (recovery) _session.RecoveryIndex = index;
        else _session.RecipientIndex = index;
        _session.NotifyChanged();
    }

    internal void SetAddRecovery(ProfileWorkerAuthority captured, bool addRecovery)
    {
        if (!IsCurrent(captured) || IsBusy) return;
        _session.AddRecovery = addRecovery;
        _session.NotifyChanged();
    }

    internal void BeginReplacement(ProfileWorkerAuthority captured, string path)
    {
        if (!IsCurrent(captured) || IsBusy) return;
        _session.Replacement = path;
        _session.NotifyChanged();
    }

    internal void CancelReplacement(ProfileWorkerAuthority captured)
    {
        if (!IsCurrent(captured)) return;
        _session.Replacement = null;
        _session.NotifyChanged();
    }

    internal Task RefreshPlanAsync(ProfileWorkerAuthority captured) => _session.RunAsync(captured, needsConsent: true, async token =>
    {
        if (Form.BrowserProfile is not { } profile) return;
        ProfileWorkerReply plan = await _session.Worker.PlanAsync(profile.Reference, _session.Profiles.Target, token).ConfigureAwait(continueOnCapturedContext: true);
        if (!IsCurrent(captured)) return;
        _session.Fields = plan.Fields;
        _session.Status = "ProfilePlanReady";
    });

    internal Task ReplaceAsync(ProfileWorkerAuthority captured, string path) => _session.RunAsync(captured, needsConsent: true, async token =>
    {
        if (_session.Replacement != path || Form.BrowserProfile is not { } profile) return;
        try
        {
            bool replaced = await Form.ReplaceBrowserRetainedValueAsync(DefinitionPath.Parse(path), null, confirmed: true,
                async (requested, cancellation) =>
                {
                    ProfileWorkerReply reply = await _session.Worker.RetireAsync(profile.Reference, requested, cancellation).ConfigureAwait(continueOnCapturedContext: true);
                    if (reply.Status != "ok") throw new ProfileException(ProfileFailureCode.ModeRestricted);
                    if (IsCurrent(captured)) _session.Adopting = true;
                    return reply.RetainedPaths.Select(DefinitionPath.Parse).ToArray();
                }, token).ConfigureAwait(continueOnCapturedContext: true);
            _session.Replacement = null;
            _session.Fields = [];
            _session.Status = replaced ? "ProfileReplacementReady" : "ProfileRejected";
        }
        catch
        {
            // Containment reason: Close the browser profile and retire its workers if replacement fails before returning control to the caller.
            Form.CloseBrowserProfile();
            _session.RetireWorkers();
            throw;
        }
        finally { _session.Adopting = false; }
    });

    internal Task InspectAsync(ProfileWorkerAuthority captured) => _session.RunAsync(captured, needsConsent: true, async token =>
    {
        if (!_session.InspectConfirmed || Form.BrowserProfile is not
            { Mode: ProfileProtectionMode.InspectableEncrypted } profile) return;
        AnswerSnapshot disclosed = await _session.Worker.InspectAsync(profile.Reference, token).ConfigureAwait(continueOnCapturedContext: true);
        if (!IsCurrent(captured) || token.IsCancellationRequested) return;
        _session.Adopting = true;
        try
        {
            if (!Form.AdoptBrowserProfileDisclosure(profile.Reference, captured.AnswerRevision, disclosed))
                throw new ProfileException(ProfileFailureCode.ModeRestricted);
        }
        finally { _session.Adopting = false; }
        _session.Status = "ProfileInspected";
        ++_session.HeadingFocusGeneration;
    });

    internal Task DownloadPrivateAsync(ProfileWorkerAuthority captured) => _session.RunAsync(captured, needsConsent: true, async token =>
    {
        if (Form.BrowserProfile is not { } profile ||
            !Form.EligibleArtifacts.Any(artifact => artifact.Id == _session.ArtifactId) ||
            Form.HasInputErrors || Form.HasAnswerBudgetError) return;
        ProfileWorkerReply reply = await _session.Worker.DownloadArtifactAsync(profile.Reference, _session.Profiles.Target,
            Form.Snapshot(), _session.ArtifactId, cancellationToken: token).ConfigureAwait(continueOnCapturedContext: true);
        if (!IsCurrent(captured)) return;
        _session.Status = reply.Status == "ok" ? "ProfileDownloaded" : "ProfileNotReady";
        _session.Code = reply.Status == "ok" ? null : "profile-composition-incomplete";
    });

    internal Task OpenAsync(ProfileWorkerAuthority captured, IBrowserFile vaultFile, ReadOnlyMemory<byte> passphraseUtf8) =>
        _files.OpenAsync(captured, vaultFile, passphraseUtf8);

    internal Task SaveAsync(ProfileWorkerAuthority captured, IReadOnlyList<ReadOnlyMemory<byte>> passphrasesUtf8,
        IReadOnlyList<ReadOnlyMemory<byte>> confirmationsUtf8) =>
        _files.SaveAsync(captured, passphrasesUtf8: passphrasesUtf8, confirmationsUtf8: confirmationsUtf8);

    internal Task RecoverAsync(ProfileWorkerAuthority captured, IBrowserFile recoveryFile, ReadOnlyMemory<byte> passphraseUtf8) =>
        _files.RecoverAsync(captured, recoveryFile, passphraseUtf8);

    internal Task CompareAsync(ProfileWorkerAuthority captured, IBrowserFile comparisonFile) =>
        _files.CompareAsync(captured, comparisonFile);

    internal Task SaveComparisonAsync(ProfileWorkerAuthority captured) => _files.SaveComparisonAsync(captured);

    /// <summary>
    /// Synchronously unsubscribes form listeners, cancels in-flight work, closes adopted profile
    /// custody while the form is still alive, and retires all owned workers.
    /// </summary>
    public void RetireSynchronously() => _session.RetireSynchronously();

    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        GC.SuppressFinalize(this);
    }
}
