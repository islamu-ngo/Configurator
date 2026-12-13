namespace Configurator.Desktop.ViewModels.Dialogs;

using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Resources;
using Configurator.Presentation;

/// <summary>Drives bounded local secret-generation options, entropy evaluation, and explicit-apply preview state.</summary>
internal sealed class SecretGeneratorDialogViewModel : SecretGenerationOptionsViewModel, IDisposable
{
    private readonly DefinitionFormModel _form;
    private readonly ISecretClipboardService? _clipboard;
    private readonly CancellationToken _windowCancellation;
    private string _previewText = string.Empty;
    private bool _isPreviewRevealed;
    private bool _isApplying;
    private string? _clipboardNotice;
    private bool _closeRequested;

    public SecretGeneratorDialogViewModel(
        DefinitionFormModel form,
        DefinitionSecretGeneratorSession session,
        DesktopStrings strings,
        ISecretClipboardService? clipboard = null,
        CancellationToken windowCancellation = default) : base(form, session, strings)
    {
        _form = form;
        _clipboard = clipboard;
        _windowCancellation = windowCancellation;

        GeneratePreviewCommand = new AsyncRelayCommand(GeneratePreviewAsync, () => CanGenerate);
        CopyPreviewCommand = new AsyncRelayCommand(CopyPreviewAsync, () => HasPreview);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => CanApply);
        ToggleRevealPreviewCommand = new RelayCommand(ToggleRevealPreview);
        CancelCommand = new RelayCommand(Cancel);

        Session.PropertyChanged += OnSessionChanged;
        _form.InputChanged += OnFormInputChanged;
    }

    public DefinitionSecretOperationResult? LastResult { get; private set; }

    public event EventHandler<bool>? RequestClose;

    public IAsyncRelayCommand GeneratePreviewCommand { get; }
    public IAsyncRelayCommand CopyPreviewCommand { get; }
    public IAsyncRelayCommand ApplyCommand { get; }
    public IRelayCommand ToggleRevealPreviewCommand { get; }
    public IRelayCommand CancelCommand { get; }

    public FlowDirection FlowDirection =>
        PresentationStrings.Culture(_form.Locale).TextInfo.IsRightToLeft
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;

    public string Title => Strings["SecretGeneratorTitle"];
    public string PrivacyNote => Strings["SecretGeneratorPrivacyNote"];
    public string EntropyText => string.Format(
        PresentationStrings.Culture(_form.Locale),
        Strings["SecretEntropyLabel"],
        Session.EstimatedEntropyBits);

    public string? ErrorText => Session.ErrorCode is { } code ? FormatError(code) : null;
    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    public bool HasPreview => !IsDisposed && Session.HasCandidate && _previewText.Length > 0;
    public bool CanGenerate => !IsDisposed && Session.CanGenerate && !Session.IsBusy;
    public bool CanApply => !IsDisposed && Session.CanApply && !Session.IsBusy && !_isApplying;
    public bool HasClipboardNotice => !string.IsNullOrEmpty(_clipboardNotice);
    public string RevealButtonLabel => _isPreviewRevealed ? Strings.HideLabel : Strings.ShowLabel;
    public char PreviewPasswordChar => _isPreviewRevealed ? '\0' : '•';

    public string PreviewText => _previewText;

    public bool IsPreviewRevealed
    {
        get => _isPreviewRevealed;
        private set
        {
            if (SetProperty(ref _isPreviewRevealed, value))
            {
                OnPropertyChanged(nameof(RevealButtonLabel));
                OnPropertyChanged(nameof(PreviewPasswordChar));
            }
        }
    }

    public string? ClipboardNotice
    {
        get => _clipboardNotice;
        private set
        {
            if (SetProperty(ref _clipboardNotice, value))
                OnPropertyChanged(nameof(HasClipboardNotice));
        }
    }

    public async Task<DefinitionSecretOperationResult> GeneratePreviewAsync()
    {
        if (IsDisposed || !Session.CanGenerate)
            return new() { Succeeded = false, Code = Session.ErrorCode ?? "secret-generation-unavailable" };

        ClearPreviewState();
        NotifySessionDerivedState();

        DefinitionSecretOperationResult result = await Session.GeneratePreviewAsync(_windowCancellation).ConfigureAwait(continueOnCapturedContext: true);
        LastResult = result;
        if (!IsDisposed && result.Succeeded)
        {
            _previewText = Session.CopyPreview() ?? string.Empty;
            OnPropertyChanged(nameof(PreviewText));
        }
        NotifySessionDerivedState();
        return result;
    }

    public async Task<DefinitionSecretOperationResult> ApplyAsync()
    {
        if (IsDisposed || _isApplying || !Session.CanApply)
            return new() { Succeeded = false, Code = Session.ErrorCode ?? "secret-generation-unavailable" };

        _isApplying = true;
        NotifySessionDerivedState();
        try
        {
            DefinitionSecretOperationResult result = await Session.ApplyAsync(_windowCancellation).ConfigureAwait(continueOnCapturedContext: true);
            LastResult = result;
            if (!IsDisposed && result.Succeeded)
            {
                ClearPreviewState();
                RaiseClose(result: true);
            }
            return result;
        }
        finally
        {
            _isApplying = false;
            NotifySessionDerivedState();
        }
    }

    private async Task CopyPreviewAsync()
    {
        if (IsDisposed || !Session.HasCandidate || _clipboard is null) return;
        string? candidate = Session.CopyPreview();
        if (string.IsNullOrEmpty(candidate)) return;
        bool copied = await _clipboard.CopyAsync(candidate).ConfigureAwait(continueOnCapturedContext: true);
        if (!IsDisposed)
            ClipboardNotice = copied ? Strings["SecretCopied"] : Strings["SecretClipboardUnavailable"];
    }

    private void ToggleRevealPreview()
    {
        if (IsDisposed || !HasPreview) return;
        IsPreviewRevealed = !IsPreviewRevealed;
    }

    private void Cancel()
    {
        ClearPreviewState();
        if (!IsDisposed)
        {
            Session.Cancel();
            NotifySessionDerivedState();
        }
        RaiseClose(result: false);
    }

    protected override void ClearPreviewState()
    {
        if (_previewText.Length > 0)
        {
            _previewText = string.Empty;
            OnPropertyChanged(nameof(PreviewText));
        }
        IsPreviewRevealed = false;
        ClipboardNotice = null;
        OnPropertyChanged(nameof(HasPreview));
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (IsDisposed) return;
        if (Session.IsStale && !_isApplying)
        {
            ClearPreviewState();
            RaiseClose(result: false);
        }
        NotifySessionDerivedState();
    }

    private void OnFormInputChanged(object? sender, EventArgs args)
    {
        if (IsDisposed) return;
        if (_form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
        {
            ClearPreviewState();
            Session.Cancel();
            RaiseClose(result: false);
        }
        NotifySessionDerivedState();
    }

    protected override void NotifySessionDerivedState()
    {
        OnPropertyChanged(nameof(EntropyText));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(CanGenerate));
        OnPropertyChanged(nameof(CanApply));
        GeneratePreviewCommand.NotifyCanExecuteChanged();
        CopyPreviewCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void RaiseClose(bool result)
    {
        if (_closeRequested) return;
        _closeRequested = true;
        RequestClose?.Invoke(this, result);
    }

    private string FormatError(string code) => code switch
    {
        "secret-options-out-of-bounds" => PresentationStrings.Get(key: "SecretOptionsOutOfBounds", locale: _form.Locale),
        "secret-generation-policy-invalid" => PresentationStrings.Get(key: "SecretGenerationPolicyInvalid", locale: _form.Locale),
        "secret-generation-entropy-insufficient" => PresentationStrings.Get(key: "SecretGenerationEntropyInsufficient", locale: _form.Locale),
        "secret-cancelled" => Strings["SecretCancelled"],
        _ => Strings["SecretOperationFailed"]
    };

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        ClearPreviewState();
        Session.PropertyChanged -= OnSessionChanged;
        _form.InputChanged -= OnFormInputChanged;
        Session.Dispose();
    }
}
