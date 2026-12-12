namespace Configurator.Desktop.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Resources;
using Configurator.Desktop.Services;
using Configurator.Presentation;

/// <summary>Prepares pinned snapshots and consumes restricted output through create-only publication.</summary>
internal sealed partial class ArtifactPublisherViewModel : ArtifactSelectionPanel, IDisposable
{
    private readonly IStorageDialogService _dialogs;
    private readonly Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<ProtectedArtifactCommitResult>> _save;
    private readonly Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>, CancellationToken,
        Task<ProtectedArtifactBundleResult>> _publishBundle;
    private readonly DesktopOutputPreparation _prepared;
    private long _generation;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PrepareSelectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveSelectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectOutputDirectoryCommand))]
    private bool _isBusy;
    [ObservableProperty]
    private bool _isSaving;
    [ObservableProperty]
    private bool _isSelecting;

    public ArtifactPublisherViewModel(IMessenger messenger, IStorageDialogService dialogs,
        IProtectedArtifactWriter writer)
        : this(messenger, dialogs, async (path, bytes, token) =>
        {
            using ProtectedArtifactPreparation preparation = await writer.PrepareAsync(
                ArtifactKind.Unknown, path, bytes, token).ConfigureAwait(continueOnCapturedContext: true);
            try { return await preparation.CommitAsync(token).ConfigureAwait(continueOnCapturedContext: true); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception) && preparation.EstablishedResult is not null)
            {
                // Containment reason: Return the receipt the writer already established even if commit cleanup throws.
                return preparation.EstablishedResult;
            }
        }, Directory.GetCurrentDirectory(), writer.IsAvailable,
            (artifacts, directory, observe, token) => ProtectedArtifactBundlePublisher.PublishAsync(
                writer, artifacts, directory, observe, token))
    {
    }

    internal ArtifactPublisherViewModel(IMessenger messenger, IStorageDialogService dialogs,
        Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<ProtectedArtifactCommitResult>> save,
        string outputDirectory, bool protectedOutputAvailable,
        Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>, CancellationToken,
            Task<ProtectedArtifactBundleResult>>? publishBundle = null)
        : base(messenger, outputDirectory)
    {
        _prepared = new DesktopOutputPreparation(this, messenger);
        _dialogs = dialogs;
        _save = save;
        _publishBundle = publishBundle ?? ((artifacts, directory, observe, token) =>
            ProtectedArtifactBundlePublisher.PublishAsync(new ProtectedArtifactWriter(), artifacts, directory, observe, token));
        ProtectedSaveAvailable = protectedOutputAvailable;
        messenger.Register<ArtifactPublisherViewModel, FormWorkspaceChangedMessage>(this,
            static (publisher, message) => publisher.ReplaceForm(message.Form, message.LocalWorkspace));
        messenger.Register<ArtifactPublisherViewModel, WorkspaceInvalidatedMessage>(this,
            static (publisher, message) =>
            {
                publisher._generation = message.Generation;
                publisher.ClearPreparation();
                publisher.RefreshEligibleArtifacts();
            });
        messenger.Register<ArtifactPublisherViewModel, OperationStateMessage>(this,
            static (publisher, message) =>
            {
                publisher.IsBusy = message.IsBusy;
                publisher.IsSaving = message.IsBusy && message.Kind == "save";
                publisher.IsSelecting = message.IsBusy && message.Kind == "selection";
                publisher.NotifyCommands();
            });
    }

    public override bool ProtectedSaveAvailable { get; }
    public DefinitionPreparationMetadata? Preparation => _prepared.Outcome?.CoreResult as DefinitionPreparationMetadata;
    public bool CanSelectPath => !_disposed && !IsBusy;
    public bool UsesRetainedOutput => _form?.Profile?.Mode == ProfileProtectionMode.ImportUpgradeOnly;
    public string RetainedOutputHelp => Strings["RetainedOutputHelp"];
    public bool HasReviewBlockers => _form is { } form &&
        (UsesRetainedOutput ? form.HasInputErrors : !form.Validate().IsReady);
    public string ReviewBlockerCounts => _form?.Projection.ProgressSummary is { } progress
        ? Strings.Format("WorkspaceBlockerCounts", progress.MissingRequired, progress.TotalInvalidCount)
        : string.Empty;
    public bool CanPrepare => !_disposed && !IsBusy && _form is not null && !HasReviewBlockers &&
        (UsesRetainedOutput ? IsSingleSelection : SelectedArtifactIds.Count > 0);
    public bool CanDiscardPreparation => !_disposed && !IsBusy &&
        (Preparation is { Succeeded: true } || _prepared.BundleSelection is not null ||
            _prepared.ProfileArtifactId is { } id && _form?.HasPreparedProfileOutput(id) == true);

    [RelayCommand(CanExecute = nameof(CanDiscardPreparation))]
    private void DiscardPreparation()
    {
        if (!CanDiscardPreparation) return;
        ClearPreparation();
        _messenger.Send(new StatusChangedMessage("review-preparation-discarded", _generation,
            DesktopStatusGuidance.Cancelled));
    }

    public bool CanSaveSelection => CanSave || CanSaveBundle;
    public string SaveAvailability => CanSaveSelection ? string.Empty
        : Strings[!ProtectedSaveAvailable ? "ReviewSaveUnavailable" : IsBusy ? "ReviewSaveBusy" : "ReviewSaveRequiresPreparation"];
    public bool CanSave => !_disposed && !IsBusy && ProtectedSaveAvailable &&
        (Preparation is { Succeeded: true } && _prepared.Outcome is { Output.IsEmpty: false } ||
            _prepared.ProfileArtifactId is { } id && _form?.HasPreparedProfileOutput(id) == true);
    public bool CanSaveBundle => !_disposed && !IsBusy && ProtectedSaveAvailable && _prepared.BundleSelection is not null;

    internal DefinitionFormModel? Form => _form;
    internal LocalEnvWorkspace? Local => _local;
    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
    internal bool IsCurrent(DefinitionFormModel? form) => !_disposed && ReferenceEquals(objA: _form, objB: form);
    internal void PreparationChanged() => NotifyCommands();

    protected override void ClearPreparation(bool invalidateExports = true)
    {
        _prepared.Clear(_form, invalidateExports);
        NotifyCommands();
    }

    internal Task<DesktopPreparationOutcome> PrepareAsync(CancellationToken cancellationToken = default) =>
        _prepared.PrepareOutputAsync(bundle: false, cancellationToken);

    internal Task<DesktopPreparationOutcome> PrepareBundleAsync(CancellationToken cancellationToken = default) =>
        _prepared.PrepareOutputAsync(bundle: true, cancellationToken);

    [RelayCommand(CanExecute = nameof(CanPrepare))]
    public Task<DesktopPreparationOutcome> PrepareSelectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string[] selection = SelectedArtifactIds.ToArray();
        if (selection.Length == 0) return Task.FromResult(DesktopPreparationOutcome.Invalid);
        if (UsesRetainedOutput && _form is { } form)
            return selection.Length == 1 ? _prepared.PrepareRetainedOutputAsync(form, selection[0], cancellationToken)
                : Task.FromResult(DesktopPreparationOutcome.Invalid);
        return _prepared.PrepareOutputAsync(selection.Length > 1, cancellationToken, selection);
    }

    [RelayCommand(CanExecute = nameof(CanSaveSelection))]
    public async Task<ProtectedArtifactPublicationReceipt?> SaveSelectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsBusy || !CanSaveSelection) return null;
        DesktopPublicationOperation? publication = null;
        Task saving = _prepared.BundleSelection is not null
            ? SaveBundleAsync(started => publication = started, cancellationToken)
            : SaveAsync(started => publication = started, cancellationToken);
        await saving.ConfigureAwait(continueOnCapturedContext: false);
        return publication?.Receipt;
    }

    internal Task<ProtectedArtifactCommitResult> SaveAsync(Action<DesktopPublicationOperation>? started = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var save = new DesktopArtifactSave(this, _messenger, _save, _history);
        return save.SaveAsync(_form, _prepared, started, cancellationToken);
    }

    internal Task<ProtectedArtifactBundleResult?> SaveBundleAsync(Action<DesktopPublicationOperation>? started = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var save = new DesktopBundleSave(this, _messenger, _publishBundle, _history);
        return save.SaveAsync(_form, _local, _prepared, started, cancellationToken);
    }

    protected override void NotifyCommands()
    {
        foreach (ArtifactSelectionViewModel artifact in _artifactSelections) artifact.RefreshPreparation();
        OnPropertyChanged(nameof(CanPrepare));
        OnPropertyChanged(nameof(UsesRetainedOutput));
        OnPropertyChanged(nameof(RetainedOutputHelp));
        OnPropertyChanged(nameof(HasReviewBlockers));
        OnPropertyChanged(nameof(ReviewBlockerCounts));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanSaveBundle));
        OnPropertyChanged(nameof(CanSaveSelection));
        OnPropertyChanged(nameof(CanDiscardPreparation));
        OnPropertyChanged(nameof(SaveAvailability));
        OnPropertyChanged(nameof(IsSingleSelection));
        OnPropertyChanged(nameof(ArtifactConsequences));
        OnPropertyChanged(nameof(CanSelectPath));
        OnPropertyChanged(nameof(Preparation));
        PrepareSelectionCommand.NotifyCanExecuteChanged();
        SaveSelectionCommand.NotifyCanExecuteChanged();
        DiscardPreparationCommand.NotifyCanExecuteChanged();
        SelectOutputDirectoryCommand.NotifyCanExecuteChanged();
    }

    protected override string OutputPreparationStatus(string artifactId)
    {
        if (_prepared.ProfileArtifactId == artifactId && _form?.HasPreparedProfileOutput(artifactId) == true)
            return Strings["OutputPreparedComplete"];
        if (Preparation is { } metadata && metadata.ArtifactId == artifactId)
            return Strings[MetadataStatus(metadata)];
        return Strings[_prepared.BundleSelection?.Contains(artifactId, StringComparer.Ordinal) == true
            ? "OutputPreparedComplete" : "OutputNotEvaluated"];
    }

    private static string MetadataStatus(DefinitionPreparationMetadata metadata) =>
        !metadata.Succeeded ? "OutputPreparationInvalid"
            : metadata.IsDraft || metadata.Completions.Count > 0 ? "OutputPreparedIncomplete" : "OutputPreparedComplete";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_form is not null)
        {
            _form.ViewChanged -= LocaleChanged;
        }
        ClearPreparation();
        _form = null;
        _messenger.UnregisterAll(this);
    }

    public override string ToString() => nameof(ArtifactPublisherViewModel);
}

/// <summary>Distinguishes invalid input from cancellation, retired work, and an implementation fault.</summary>
internal enum DesktopPreparationOutcome
{
    Prepared,
    Invalid,
    Cancelled,
    Retired,
    Faulted,
    Busy
}
