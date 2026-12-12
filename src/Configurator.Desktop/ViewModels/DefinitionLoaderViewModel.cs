namespace Configurator.Desktop.ViewModels;

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Resources;
using Configurator.Desktop.Services;
using Configurator.Presentation;
using Configurator.Presentation.Intake;
using Configurator.Presentation.Store;

/// <summary>Admits bounded local, remote HTTPS, and embedded store definitions before creating a workspace.</summary>
internal sealed partial class DefinitionLoaderViewModel : ObservableObject, IDisposable
{
    private readonly IMessenger _messenger;
    private readonly IStorageDialogService _dialogs;
    private readonly DesktopDefinitionAdmission _admission;
    private readonly DesktopDefinitionSources _sources;
    private readonly DesktopDefinitionPicker _picker;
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
        _admission = new DesktopDefinitionAdmission(messenger, openRead, () => _generation);
        _picker = new DesktopDefinitionPicker(messenger, dialogs, openRead, () => _generation, () => _disposed);
        _sources = new DesktopDefinitionSources(messenger, _admission, () => _generation, remoteFetcher, storeProvider);
        StoreCatalog = new StoreCatalogViewModel(_sources.StoreProvider);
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
            SetManualPathPending(value: false);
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
        return await _picker.SelectEnvSchemaAsync(dialect, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
    }

    /// <summary>Admits supplied bytes without prompting to discard workspace changes.</summary>
    public Task<bool> LoadDefinitionBytesNonInteractiveAsync(ReadOnlyMemory<byte> source,
        DefinitionSourceFormat format = DefinitionSourceFormat.Json, CancellationToken cancellationToken = default) =>
        LoadSuppliedBytesAsync(source, format, WorkspaceReplacementMode.NonInteractive, cancellationToken);

    public Task<bool> LoadDefinitionBytesAsync(ReadOnlyMemory<byte> source,
        DefinitionSourceFormat format = DefinitionSourceFormat.Json, CancellationToken cancellationToken = default) =>
        LoadSuppliedBytesAsync(source, format, WorkspaceReplacementMode.Interactive, cancellationToken);

    private async Task<bool> LoadSuppliedBytesAsync(ReadOnlyMemory<byte> source, DefinitionSourceFormat format,
        WorkspaceReplacementMode mode, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        return operation is not null && await _admission.LoadBytesAsync(source, format, operation, mode).ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task ConfigureExploredAsync(Definition definition)
    {
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger);
        if (operation is not null) await _admission.AdmitAsync(definition, operation).ConfigureAwait(continueOnCapturedContext: true);
    }

    public async Task<bool> LoadStoreAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool loaded = await StoreCatalog.LoadAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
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
        return await _sources.FetchAsync(url, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
    }

    [RelayCommand(CanExecute = nameof(CanConfigureStoreProject))]
    public async Task<bool> InspectStoreProjectAsync(
        StoreProjectCardViewModel? card,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CanSelectPath) return false;
        return await _sources.OpenStoreProjectAsync(card,
            definition => Explorer.Show(definition, new DesktopStrings(_locale), card.Development),
            cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
    }

    [RelayCommand(CanExecute = nameof(CanConfigureStoreProject))]
    public async Task<bool> ConfigureStoreProjectAsync(
        StoreProjectCardViewModel? card,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CanSelectPath) return false;
        return await _sources.OpenStoreProjectAsync(card, null, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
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
        return await LoadPathAsync(path, operation).ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task<bool> LoadPathAsync(string path, DesktopOperation operation)
    {
        bool accepted = await _admission.LoadPathAsync(path, operation).ConfigureAwait(continueOnCapturedContext: true);
        if (accepted && string.Equals(a: DefinitionPath, b: path, StringComparison.Ordinal))
            SetManualPathPending(value: false);
        return accepted;
    }

    [RelayCommand(CanExecute = nameof(CanSelectPath))]
    public async Task<bool> SelectDefinitionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await _picker.SelectDefinitionAsync(LoadPickedPathAsync, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
    }

    private Task<bool> LoadPickedPathAsync(string path, DesktopOperation operation)
    {
        _applyingPickedPath = true;
        try { DefinitionPath = path; }
        finally { _applyingPickedPath = false; }
        return LoadPathAsync(path, operation);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _picker.Dispose();
        Explorer.Close();
        SelectedStoreDetails = null;
        _definition = null;
        StoreCatalog.PropertyChanged -= OnStoreCatalogPropertyChanged;
        StoreCatalog.Dispose();
        _sources.Dispose();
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
