namespace Configurator.Desktop.ViewModels;

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Resources;
using Configurator.Desktop.Services;
using Configurator.Presentation;
using Configurator.Presentation.Intake;
using Configurator.Presentation.Store;

/// <summary>Admits bounded local, remote HTTPS, and embedded store definitions before creating a workspace.</summary>
public sealed partial class DefinitionLoaderViewModel : ObservableObject, IDisposable
{
    private readonly IMessenger _messenger;
    private readonly IStorageDialogService _dialogs;
    private readonly Func<string, Stream> _openRead;
    private readonly IDefinitionRemoteFetcher _remoteFetcher;
    private readonly IDefinitionStoreProvider _storeProvider;
    private readonly bool _ownsRemoteFetcher;
    private readonly bool _ownsStoreProvider;
    private readonly EnvSchemaWorkspaceAdmission _localAdmission = new();
    private readonly object _localOpenGate = new();
    private Definition? _definition;
    private string? _locale;
    private long _generation;
    private bool _disposed;
    private bool _applyingPickedPath;
    private bool _hasManualPathToLoad;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadDefinitionCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectDefinitionCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectEnvSchemaCommand))]
    [NotifyCanExecuteChangedFor(nameof(FetchDefinitionCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfigureStoreProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(InspectStoreProjectCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _definitionPath = string.Empty;

    [ObservableProperty]
    private string _definitionUrl = string.Empty;

    public DefinitionLoaderViewModel(
        IMessenger messenger,
        IStorageDialogService dialogs,
        IDefinitionRemoteFetcher? remoteFetcher = null,
        IDefinitionStoreProvider? storeProvider = null)
        : this(messenger, dialogs, static path => new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read, 4096, FileOptions.Asynchronous), remoteFetcher, storeProvider)
    {
    }

    internal DefinitionLoaderViewModel(
        IMessenger messenger,
        IStorageDialogService dialogs,
        Func<string, Stream> openRead,
        IDefinitionRemoteFetcher? remoteFetcher = null,
        IDefinitionStoreProvider? storeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(messenger);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(openRead);

        _messenger = messenger;
        _dialogs = dialogs;
        _openRead = openRead;

        if (remoteFetcher is null)
        {
            _remoteFetcher = new DefinitionRemoteFetcher();
            _ownsRemoteFetcher = true;
        }
        else
        {
            _remoteFetcher = remoteFetcher;
        }

        if (storeProvider is null)
        {
            _storeProvider = new EmbeddedDefinitionStoreProvider();
            _ownsStoreProvider = true;
        }
        else
        {
            _storeProvider = storeProvider;
        }

        StoreCatalog = new StoreCatalogViewModel(_storeProvider);
        StoreCatalog.PropertyChanged += OnStoreCatalogPropertyChanged;
        Explorer = new DefinitionExplorerViewModel(definition =>
        {
            if (_disposed) return;
            _ = ConfigureExploredAsync(definition);
        });

        messenger.Register<DefinitionLoaderViewModel, OperationStateMessage>(this,
            static (loader, message) => loader.IsBusy = message.IsBusy);
        messenger.Register<DefinitionLoaderViewModel, WorkspaceInvalidatedMessage>(this,
            static (loader, message) => loader._generation = message.Generation);
    }

    private StoreProjectCardViewModel? _selectedStoreDetails;

    public bool CanSelectPath => !_disposed && !IsBusy;
    public bool HasManualPathToLoad => _hasManualPathToLoad;
    internal IStorageDialogService StorageDialogs => _dialogs;
    public StoreCatalogViewModel StoreCatalog { get; }
    public DefinitionExplorerViewModel Explorer { get; }
    public StoreProjectCardViewModel? SelectedStoreDetails
    {
        get => _selectedStoreDetails;
        private set => SetProperty(ref _selectedStoreDetails, value);
    }

    [RelayCommand]
    public void OpenStoreDetails(StoreProjectCardViewModel? card)
    {
        if (_disposed || SelectedStoreDetails is not null || card is null || !StoreCatalog.Projects.Contains(card)) return;
        SelectedStoreDetails = card;
    }

    [RelayCommand]
    public void CloseStoreDetails() => SelectedStoreDetails = null;

    public string StoreSearchQuery
    {
        get => StoreCatalog.SearchQuery;
        set => StoreCatalog.SearchQuery = value ?? string.Empty;
    }

    public string DefinitionPin => _definition is null ? new DesktopStrings(_locale).Read("NoDefinition") :
        new DesktopStrings(_locale).Format("DefinitionPinFormat", _definition.Title, _definition.ApplicationId,
            _definition.Publisher, _definition.FamilyId.ToString("D"), _definition.Revision, _definition.Digest.Value);

    internal void SetLocale(string? locale)
    {
        if (_disposed || _locale == locale) return;
        _locale = locale;
        OnPropertyChanged(nameof(DefinitionPin));
    }

    partial void OnDefinitionPathChanged(string value)
    {
        if (_applyingPickedPath)
        {
            SetManualPathPending(false);
            return;
        }
        SetManualPathPending(!string.IsNullOrWhiteSpace(value));
        _messenger.Send(new DefinitionPathEditedMessage());
    }

    private void SetManualPathPending(bool value) =>
        SetProperty(ref _hasManualPathToLoad, value, nameof(HasManualPathToLoad));

    private void OnStoreCatalogPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(StoreCatalogViewModel.SearchQuery))
            OnPropertyChanged(nameof(StoreSearchQuery));
    }

    internal void ObserveAdmittedDefinition(Definition definition)
    {
        SelectedStoreDetails = null;
        Explorer.Close();
        _definition = definition;
        OnPropertyChanged(nameof(DefinitionPin));
    }

    internal void ClearAdmittedDefinition()
    {
        SelectedStoreDetails = null;
        Explorer.Close();
        _definition = null;
        OnPropertyChanged(nameof(DefinitionPin));
    }

    private bool CanSelectEnvSchema(string? dialect) =>
        CanSelectPath && dialect is "docker-run" or "compose";

    [RelayCommand(CanExecute = nameof(CanSelectEnvSchema))]
    public async Task<bool> SelectEnvSchemaAsync(string? dialect, CancellationToken cancellationToken = default)
    {
        if (!CanSelectEnvSchema(dialect)) return false;
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        if (operation is null) return false;
        bool accepted = false;
        try
        {
            var selected = await _dialogs.SelectAsync(DesktopPathSelectionKind.EnvSchema, operation.Token);
            if (!operation.IsCurrent || selected.Status == StorageSelectionStatus.Cancelled) return false;
            if (selected.Status != StorageSelectionStatus.Selected || selected.Value is null ||
                !AvaloniaStorageDialogService.TryGetLocalPath(selected.Value, out string path))
                return Fail("env-schema-selection-invalid", _generation, DesktopStatusGuidance.SelectionUnavailable);

            Task<bool>? retire = null;
            _messenger.Send(new LocalWorkspaceOpeningMessage(operation, result => retire = result));
            if (retire is null || !await retire || !operation.IsCurrent) return false;
            if (!path.EndsWith(".env.schema", StringComparison.OrdinalIgnoreCase))
                return Fail("env-schema-format", _generation, DesktopStatusGuidance.DefinitionInvalid);

            using var source = await BoundedFileInput.ReadAsync(() => new ValueTask<Stream>(_openRead(path)),
                CompositionLimits.DefaultAggregateSourceBytes, operation.Token);
            if (!operation.IsCurrent) return false;
            var chosen = dialect == "compose" ? EnvironmentDestinationDialect.Compose : EnvironmentDestinationDialect.DockerRun;
            var outcome = await Task.Run(() =>
            {
                lock (_localOpenGate)
                {
                    operation.Token.ThrowIfCancellationRequested();
                    return _localAdmission.Open(source.Bytes, chosen, DefinitionSessionPrivacy.NativeComplete,
                        DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal), operation.Token);
                }
            }, operation.Token);
            if (outcome is EnvSchemaWorkspaceOutcome.Refused refused)
                return operation.IsCurrent && Fail("definition-invalid:" + string.Join(",", refused.DiagnosticCodes),
                    _generation, DesktopStatusGuidance.DefinitionInvalid);
            if (outcome is not EnvSchemaWorkspaceOutcome.Opened opened) return false;
            try
            {
                if (!operation.IsCurrent) return false;
                Task<bool>? adoption = null;
                _messenger.Send(new LocalWorkspaceOpenedMessage(operation, opened.Workspace, result => adoption = result));
                accepted = adoption is not null && await adoption;
                return accepted;
            }
            finally { if (!accepted) opened.Workspace.Dispose(); }
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) { return false; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or InvalidOperationException)
        {
            // Containment reason: Turn workspace open or selection failures into a value-free status only for the current load operation.
            return operation.IsCurrent && Fail("env-schema-unreadable", _generation, DesktopStatusGuidance.DefinitionInvalid);
        }
        finally
        {
            if (!accepted && operation.IsCurrent)
                _messenger.Send(new FocusRequestedMessage(dialect == "compose" ? "SelectComposeEnvSchema" : "SelectEnvSchema"));
        }
    }

    /// <summary>Admits supplied bytes without prompting to discard workspace changes.</summary>
    public async Task<bool> LoadDefinitionBytesNonInteractiveAsync(ReadOnlyMemory<byte> source, bool yaml = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        return operation is not null &&
            await ParseAndAdmitAsync(source, yaml, operation, interactive: false);
    }

    public async Task<bool> LoadDefinitionBytesAsync(ReadOnlyMemory<byte> source, bool yaml = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        return operation is not null && await ParseAndAdmitAsync(source, yaml, operation);
    }

    private async Task ConfigureExploredAsync(Definition definition)
    {
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger);
        if (operation is not null) await AdmitAsync(definition, operation);
    }

    public async Task<bool> LoadStoreAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool loaded = await StoreCatalog.LoadAsync(cancellationToken);
        if (!loaded && !_disposed && StoreCatalog.LoadFailed)
            _messenger.Send(new StatusChangedMessage("store-unavailable", _generation, DesktopStatusGuidance.StoreOpenFailed));
        return loaded;
    }

    [RelayCommand(CanExecute = nameof(CanSelectPath))]
    public async Task<bool> FetchDefinitionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CanSelectPath) return false;

        string url = (DefinitionUrl ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            _messenger.Send(new StatusChangedMessage("remote-uri-invalid", _generation, DesktopStatusGuidance.RemoteUriInvalid));
            _messenger.Send(new FocusRequestedMessage("DefinitionUrl"));
            return false;
        }

        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        if (operation is null) return false;

        bool accepted = false;
        long focusGeneration = operation.Generation;
        try
        {
            DefinitionRemoteResult result = await _remoteFetcher.FetchAsync(url, operation.Token);
            if (!operation.IsCurrent) return false;
            accepted = result is DefinitionRemoteResult.Success(var definition)
                ? await AdmitAsync(definition, operation)
                : ApplyRemoteFailure(result, _generation);
            return accepted;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            operation.Dispose();
            if (!accepted && !_disposed && focusGeneration == _generation)
                _messenger.Send(new FocusRequestedMessage("DefinitionUrl"));
        }
    }

    [RelayCommand(CanExecute = nameof(CanConfigureStoreProject))]
    public async Task<bool> InspectStoreProjectAsync(
        StoreProjectCardViewModel? card,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CanSelectPath) return false;
        if (card.LatestRevision < 1)
        {
            _messenger.Send(new StatusChangedMessage("store-revision-not-found", _generation, DesktopStatusGuidance.StoreOpenFailed));
            return false;
        }

        using DesktopOperation? operation = DesktopOperation.Begin(_messenger, "store-inspect", cancellationToken);
        if (operation is null) return false;

        try
        {
            DefinitionStoreResult result = await _storeProvider.OpenAsync(card.ProjectId, card.LatestRevision, operation.Token);
            if (!operation.IsCurrent) return false;
            if (result is DefinitionStoreResult.Success(var definition))
            {
                Explorer.Show(definition, new DesktopStrings(_locale), card.Development);
                return true;
            }
            return ApplyStoreFailure(result, operation.Generation);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanConfigureStoreProject))]
    public async Task<bool> ConfigureStoreProjectAsync(
        StoreProjectCardViewModel? card,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CanSelectPath) return false;
        if (card.LatestRevision < 1)
        {
            _messenger.Send(new StatusChangedMessage("store-revision-not-found", _generation, DesktopStatusGuidance.StoreOpenFailed));
            return false;
        }

        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        if (operation is null) return false;

        try
        {
            DefinitionStoreResult result = await _storeProvider.OpenAsync(card.ProjectId, card.LatestRevision, operation.Token);
            if (!operation.IsCurrent) return false;
            return result is DefinitionStoreResult.Success(var definition)
                ? await AdmitAsync(definition, operation)
                : ApplyStoreFailure(result, _generation);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private bool CanConfigureStoreProject(StoreProjectCardViewModel? card) => CanSelectPath && card is not null;

    [RelayCommand(CanExecute = nameof(CanSelectPath))]
    public async Task<bool> LoadDefinitionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CanSelectPath) return false;
        string path = DefinitionPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            _messenger.Send(new StatusChangedMessage("path-empty", _generation, DesktopStatusGuidance.PathEmpty));
            return false;
        }
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        if (operation is null) return false;
        return await LoadPathAsync(path, operation);
    }

    private async Task<bool> LoadPathAsync(string path, DesktopOperation operation)
    {
        try
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".json" or ".yaml" or ".yml"))
            {
                _messenger.Send(new StatusChangedMessage("definition-invalid:source-format-invalid", operation.Generation, DesktopStatusGuidance.DefinitionInvalid));
                return false;
            }
            using BoundedFileInput source = await BoundedFileInput.ReadAsync(() => new ValueTask<Stream>(_openRead(path)),
                ProtectedArtifactWriter.MaximumBytes, operation.Token);
            if (!operation.IsCurrent) return false;
            bool accepted = await ParseAndAdmitAsync(source.Bytes, extension is ".yaml" or ".yml", operation);
            if (accepted && string.Equals(a: DefinitionPath, b: path, StringComparison.Ordinal))
            {
                SetManualPathPending(value: false);
            }
            return accepted;
        }
        catch (InvalidDataException)
        {
            if (operation.IsCurrent)
                _messenger.Send(new StatusChangedMessage("definition-invalid:source-limit", operation.Generation, DesktopStatusGuidance.DefinitionInvalid));
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Containment reason: Reject the unreadable definition without exposing its path or notifying a superseded load.
            if (operation.IsCurrent)
                _messenger.Send(new StatusChangedMessage("definition-unreadable", operation.Generation, DesktopStatusGuidance.DefinitionInvalid));
            return false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSelectPath))]
    public async Task<bool> SelectDefinitionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        if (operation is null) return false;
        bool accepted = false;
        long focusGeneration = operation.Generation;
        try
        {
            StorageSelection<Uri> selected = await _dialogs.SelectAsync(DesktopPathSelectionKind.Definition, operation.Token);
            if (!operation.IsCurrent || selected.Status == StorageSelectionStatus.Cancelled) return false;
            if (selected.Status == StorageSelectionStatus.Unavailable)
            {
                _messenger.Send(new StatusChangedMessage("selection-unavailable", operation.Generation, DesktopStatusGuidance.SelectionUnavailable));
                return false;
            }
            if (selected.Status != StorageSelectionStatus.Selected || selected.Value is null ||
                !AvaloniaStorageDialogService.TryGetLocalPath(selected.Value, out string path))
            {
                _messenger.Send(new StatusChangedMessage("selection-nonlocal", operation.Generation, DesktopStatusGuidance.SelectionNonlocal));
                return false;
            }
            _applyingPickedPath = true;
            try { DefinitionPath = path; }
            finally { _applyingPickedPath = false; }
            accepted = await LoadPathAsync(path, operation);
            return accepted;
        }
        catch (OperationCanceledException) { return false; }
        catch (ArgumentException)
        {
            _messenger.Send(new StatusChangedMessage("selection-nonlocal", operation.Generation, DesktopStatusGuidance.SelectionNonlocal));
            return false;
        }
        catch (Exception exception) when (exception is NotSupportedException or IOException or
            UnauthorizedAccessException or InvalidOperationException)
        {
            // Containment reason: Convert supported picker failures to selection-unavailable rather than surfacing native dialog details.
            _messenger.Send(new StatusChangedMessage("selection-unavailable", operation.Generation, DesktopStatusGuidance.SelectionUnavailable));
            return false;
        }
        finally
        {
            operation.Dispose();
            if (!accepted && !_disposed && focusGeneration == _generation)
                _messenger.Send(new FocusRequestedMessage("SelectDefinition"));
        }
    }

    private async Task<bool> ParseAndAdmitAsync(ReadOnlyMemory<byte> source, bool yaml, DesktopOperation operation,
        bool interactive = true)
    {
        try
        {
            Definition Parse() => yaml ? DefinitionSourceCodec.ParseYaml(source) : DefinitionSourceCodec.ParseJson(source);
            Definition definition = interactive ? await Task.Run(Parse, operation.Token) : Parse();
            return operation.IsCurrent && await AdmitAsync(definition, operation, interactive);
        }
        catch (DefinitionException exception)
        {
            if (operation.IsCurrent)
                _messenger.Send(new StatusChangedMessage($"definition-invalid:{exception.Code}", _generation, DesktopStatusGuidance.DefinitionInvalid));
            return false;
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) { return false; }
    }

    private bool ApplyRemoteFailure(DefinitionRemoteResult result, long generation) => result switch
    {
        DefinitionRemoteResult.InvalidUri => Fail("remote-uri-invalid", generation, DesktopStatusGuidance.RemoteUriInvalid),
        DefinitionRemoteResult.BlockedHost => Fail("remote-host-blocked", generation, DesktopStatusGuidance.RemoteHostBlocked),
        DefinitionRemoteResult.PayloadTooLarge => Fail("remote-payload-limit", generation, DesktopStatusGuidance.RemotePayloadLimit),
        DefinitionRemoteResult.NetworkError => Fail("remote-fetch-failed", generation, DesktopStatusGuidance.RemoteFetchFailed),
        DefinitionRemoteResult.ParseError => Fail("remote-definition-invalid", generation, DesktopStatusGuidance.DefinitionInvalid),
        _ => Fail("remote-fetch-failed", generation, DesktopStatusGuidance.RemoteFetchFailed)
    };

    private bool ApplyStoreFailure(DefinitionStoreResult result, long generation) => result switch
    {
        DefinitionStoreResult.ProjectNotFound => Fail("store-project-not-found", generation, DesktopStatusGuidance.StoreOpenFailed),
        DefinitionStoreResult.RevisionNotFound => Fail("store-revision-not-found", generation, DesktopStatusGuidance.StoreOpenFailed),
        DefinitionStoreResult.SnapshotMismatch => Fail("store-snapshot-mismatch", generation, DesktopStatusGuidance.StoreOpenFailed),
        DefinitionStoreResult.CorruptAsset => Fail("store-asset-corrupt", generation, DesktopStatusGuidance.StoreOpenFailed),
        _ => Fail("store-open-failed", generation, DesktopStatusGuidance.StoreOpenFailed)
    };

    private bool Fail(string status, long generation, DesktopStatusGuidance guidance)
    {
        _messenger.Send(new StatusChangedMessage(status, generation, guidance));
        return false;
    }

    private async Task<bool> AdmitAsync(Definition definition, DesktopOperation operation, bool interactive = true)
    {
        DefinitionFormModel? candidate = null;
        try
        {
            candidate = new DefinitionFormModel(definition.Preparation);
            Task<bool>? result = null;
            _messenger.Send(new WorkspaceReplacementRequestedMessage(operation, definition, Candidate: candidate, ExpectedForm: operation.ExpectedForm,
                operation.ExpectedRevision, interactive, value => result = value));
            if (result is null || !await result) return false;
            candidate = null;
            return true;
        }
        finally { candidate?.Dispose(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _localAdmission.Dispose();
        Explorer.Close();
        SelectedStoreDetails = null;
        _definition = null;
        StoreCatalog.PropertyChanged -= OnStoreCatalogPropertyChanged;
        StoreCatalog.Dispose();
        if (_ownsRemoteFetcher) _remoteFetcher.Dispose();
        if (_ownsStoreProvider) (_storeProvider as IDisposable)?.Dispose();
        _messenger.UnregisterAll(this);
        LoadDefinitionCommand.NotifyCanExecuteChanged();
        SelectDefinitionCommand.NotifyCanExecuteChanged();
        SelectEnvSchemaCommand.NotifyCanExecuteChanged();
        FetchDefinitionCommand.NotifyCanExecuteChanged();
        ConfigureStoreProjectCommand.NotifyCanExecuteChanged();
        InspectStoreProjectCommand.NotifyCanExecuteChanged();
    }

    public override string ToString() => nameof(DefinitionLoaderViewModel);
}
