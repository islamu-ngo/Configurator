namespace Configurator.Desktop.ViewModels.Panels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Operations;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Presentation;

/// <summary>Maintains eligible output choices, path bindings and publication history for the active form.</summary>
internal abstract partial class ArtifactSelectionPanel : ObservableObject
{
    protected DesktopStrings Strings => new(_form?.Locale);
    protected readonly IMessenger _messenger;
    protected DefinitionFormModel? _form;
    protected LocalEnvWorkspace? _local;
    private readonly HashSet<string> _selectedArtifactIds = new(StringComparer.Ordinal);
    protected ArtifactSelectionViewModel[] _artifactSelections = [];
    protected bool _disposed;
    private bool _replacingForm;
    [ObservableProperty]
    private string _outputDirectory;
    [ObservableProperty]
    private string _fileName = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedArtifact))]
    [NotifyPropertyChangedFor(nameof(ArtifactConsequences))]
    private string? _artifactId;

    protected readonly DesktopPublicationHistory _history;

    protected ArtifactSelectionPanel(IMessenger messenger, string outputDirectory)
    {
        _messenger = messenger;
        _outputDirectory = outputDirectory;
        _history = new DesktopPublicationHistory(() => Strings, () => _disposed, RaisePublicationChanged);
    }

    protected abstract void NotifyCommands();
    protected abstract void ClearPreparation(bool invalidateExports = true);
    protected abstract string OutputPreparationStatus(string artifactId);
    public abstract bool ProtectedSaveAvailable { get; }

    public IReadOnlyList<ArtifactDefinition> Artifacts => _form?.EligibleArtifacts ?? [];
    public IReadOnlyList<ArtifactSelectionViewModel> ArtifactSelections => _artifactSelections;
    public ArtifactDefinition? SelectedArtifact
    {
        get => Artifacts.FirstOrDefault(item => item.Id == ArtifactId);
        set => ArtifactId = value?.Id;
    }
    public IReadOnlyList<string> SelectedArtifactIds => Artifacts.Where(item => _selectedArtifactIds.Contains(item.Id))
        .Select(item => item.Id).ToArray();
    public string ProtectedCapability => Strings[ProtectedSaveAvailable ? "ProtectedSaveAvailable" : "ProtectedSaveUnavailable"];
    public string ArtifactConsequences => string.Join("\n", Artifacts.Where(artifact => _selectedArtifactIds.Contains(artifact.Id))
        .Select(artifact => artifact.Title + ": " + Strings.Format("ArtifactConsequences",
            artifact.Format.ToToken(), artifact.ApplySemantics.ToToken(), artifact.Restart.ToToken())));
    public bool IsSingleSelection => SelectedArtifactIds.Count == 1;
    public IReadOnlyList<ProtectedArtifactPublicationReceipt> PublicationHistory => _history.PublicationHistory;
    public ProtectedArtifactPublicationReceipt? CurrentPublication => _history.CurrentPublication;
    public ProtectedArtifactPublicationReceipt? LatestPublication => _history.LatestPublication;
    public string PublicationSummary => _history.PublicationSummary;
    public IReadOnlyList<string> PreviousPublicationAttempts => _history.PreviousPublicationAttempts;
    internal void MarkPublicationUnknown() => _history.MarkPublicationUnknown();

    private void RaisePublicationChanged()
    {
        if (_disposed) return;
        OnPropertyChanged(nameof(PublicationHistory));
        OnPropertyChanged(nameof(CurrentPublication));
        OnPropertyChanged(nameof(LatestPublication));
        OnPropertyChanged(nameof(PublicationSummary));
        OnPropertyChanged(nameof(PreviousPublicationAttempts));
    }

    partial void OnOutputDirectoryChanged(string value) => _messenger.Send(new InputsInvalidatedMessage());
    partial void OnFileNameChanged(string value)
    {
        if (!_replacingForm) _messenger.Send(new InputsInvalidatedMessage());
    }
    partial void OnArtifactIdChanged(string? value)
    {
        NotifyCommands();
    }

    /// <summary>Replaces choices before selecting their default, so two-way picker reset cannot erase the new selection.</summary>
    protected void ReplaceForm(DefinitionFormModel? form, LocalEnvWorkspace? local)
    {
        if (_form is not null)
        {
            _form.ViewChanged -= LocaleChanged;
        }
        if (_local is not null || local is not null)
            _history.Clear();
        _form = form;
        _local = local;
        ClearPreparation();
        if (form is not null)
        {
            form.ViewChanged += LocaleChanged;
        }
        _selectedArtifactIds.Clear();
        _replacingForm = true;
        try
        {
            OnPropertyChanged(nameof(Artifacts));
            ArtifactId = Artifacts.Count > 0 ? Artifacts[0].Id : null;
            FileName = Artifacts.Count > 0 ? Artifacts[0].FileName : string.Empty;
        }
        finally { _replacingForm = false; }
        if (ArtifactId is not null) _selectedArtifactIds.Add(ArtifactId);
        RebuildChoices(Artifacts);
        OnPropertyChanged(nameof(ArtifactId));
        OnPropertyChanged(nameof(SelectedArtifact));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(ArtifactConsequences));
        LocaleChanged(form, EventArgs.Empty);
        NotifyCommands();
    }

    protected void LocaleChanged(object? sender, EventArgs args)
    {
        if (_disposed || !ReferenceEquals(objA: sender, objB: _form)) return;
        foreach (ArtifactSelectionViewModel selection in _artifactSelections) selection.SetLocale(_form?.Locale ?? "en");
        foreach (string property in new[] { nameof(ProtectedCapability), nameof(ArtifactConsequences),
            nameof(PublicationSummary), nameof(PreviousPublicationAttempts) })
            OnPropertyChanged(property);
    }

    protected void RefreshEligibleArtifacts()
    {
        IReadOnlyList<ArtifactDefinition> artifacts = Artifacts;
        if (_artifactSelections.Select(item => item.Id).SequenceEqual(artifacts.Select(item => item.Id))) return;
        string? previous = ArtifactId;
        string previousFileName = FileName;
        bool hadSelection = _selectedArtifactIds.Count > 0;
        _selectedArtifactIds.IntersectWith(artifacts.Select(item => item.Id));
        _replacingForm = true;
        try
        {
            OnPropertyChanged(nameof(Artifacts));
            ArtifactId = NextEligibleId(artifacts, previous);
            if (ArtifactId == previous) FileName = previousFileName;
        }
        finally { _replacingForm = false; }
        if ((hadSelection || _artifactSelections.Length == 0) && _selectedArtifactIds.Count == 0 && ArtifactId is not null)
        {
            _selectedArtifactIds.Add(ArtifactId);
            FileName = artifacts.Single(item => item.Id == ArtifactId).FileName;
        }
        RebuildChoices(artifacts);
        OnPropertyChanged(nameof(SelectedArtifact));
        NotifyCommands();
    }

    private string? NextEligibleId(IReadOnlyList<ArtifactDefinition> artifacts, string? previous) =>
        artifacts.FirstOrDefault(item => item.Id == previous)?.Id
        ?? artifacts.FirstOrDefault(item => item.Id == _form?.ConfigurationContext?.PrimaryArtifactId)?.Id
        ?? (artifacts.Count == 0 ? null : artifacts[0].Id);

    private void RebuildChoices(IReadOnlyList<ArtifactDefinition> artifacts)
    {
        _artifactSelections = artifacts.Select(item => new ArtifactSelectionViewModel(item, _form?.Locale ?? "en",
            _selectedArtifactIds.Contains(item.Id), selected => SelectArtifact(item.Id, selected),
            () => OutputPreparationStatus(item.Id))).ToArray();
        OnPropertyChanged(nameof(ArtifactSelections));
        OnPropertyChanged(nameof(SelectedArtifactIds));
    }

    public void SelectArtifact(string artifactId, bool selected)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Artifacts.All(item => item.Id != artifactId)) return;
        if (!(selected ? _selectedArtifactIds.Add(artifactId) : _selectedArtifactIds.Remove(artifactId))) return;
        _artifactSelections.First(item => item.Id == artifactId).SetSelected(selected);
        _messenger.Send(new InputsInvalidatedMessage());
        if (IsSingleSelection) FileName = Artifacts.Single(item => item.Id == SelectedArtifactIds[0]).FileName;
        OnPropertyChanged(nameof(SelectedArtifactIds));
        NotifyCommands();
    }
}
