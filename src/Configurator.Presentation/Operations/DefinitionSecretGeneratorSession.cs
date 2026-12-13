namespace Configurator.Presentation;

using CommunityToolkit.Mvvm.ComponentModel;
using Configurator.Core.Definitions;
using Configurator.Core.Secrets;

/// <summary>
/// Workspace-bound secret generator session with candidate preview custody, live compliance checks,
/// operation-generation fencing, and synchronous zeroization on cancel, consent revocation, or disposal.
/// </summary>
public sealed class DefinitionSecretGeneratorSession : ObservableObject, IDisposable
{
    private readonly DefinitionFormModel _form;
    private readonly DefinitionPath _path;
    private readonly string _identity;
    private readonly DefinitionSecretSpecification _specification;

    private SecretGenerationOptions _options;
    private SecretGenerationAssessment _assessment;
    private SecretGenerationResult? _candidate;
    private SecretEditorRevision _captured;
    private bool _hasCandidate;
    private bool _stale;
    private bool _isBusy;
    private bool _formDisposed;
    private bool _disposed;
    private string? _errorCode;

    internal DefinitionSecretGeneratorSession(
        DefinitionFormModel form,
        DefinitionPath path,
        string identity,
        DefinitionSecretSpecification specification,
        SecretGenerationBounds bounds)
    {
        _form = form;
        _path = path;
        _identity = identity;
        _specification = specification;
        Bounds = bounds;
        _options = SecretGenerationOptions.FromBounds(bounds);
        _assessment = bounds.Evaluate(_options);
    }

    public SecretGenerationBounds Bounds { get; }
    public SecretGenerationOptions Options => _options;
    public SecretGenerationAssessment Assessment => _assessment;
    public DefinitionPath TargetPath => _path;

    public bool HasCandidate => !_disposed && !_stale && _hasCandidate;
    public bool IsBusy => !_disposed && _isBusy;
    public bool IsStale => _stale;
    public string? ErrorCode => _errorCode;

    public double EstimatedEntropyBits => _assessment.EntropyBits;
    public int EffectiveAlphabetSize => _assessment.EffectiveAlphabetSize;
    public bool MeetsPolicy => _assessment.IsValid;
    public bool MeetsSchemaBounds => _assessment.MeetsSchemaBounds;
    public bool MeetsCategoryPolicy => _assessment.MeetsCategoryPolicy;
    public bool MeetsEntropyFloor => _assessment.MeetsEntropyFloor;

    public bool CanGenerate => !_disposed && !_formDisposed && !_isBusy &&
        (Bounds.SupportsOptions || Bounds.ExactByteCount > 0) &&
        _assessment.IsValid && _form.CanGenerateSecretFromSession(_path);

    public bool CanApply => !_disposed && !_formDisposed && !_isBusy && !_stale && _hasCandidate &&
        _form.CanGenerateSecretFromSession(_path);

    public void UpdateOptions(SecretGenerationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        using (_form.BeginMutation())
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            RetireCandidateLocked(stale: false);
            _options = options;
            _assessment = Bounds.Evaluate(options);
            _errorCode = _assessment.ErrorCode;
            _form.NotifyAfterMutation(RaiseStateChanged);
        }
    }

    public Task<DefinitionSecretOperationResult> GeneratePreviewAsync(CancellationToken cancellationToken = default) =>
        GeneratePreviewAsync(null, cancellationToken);

    internal async Task<DefinitionSecretOperationResult> GeneratePreviewAsync(
        Func<CancellationToken, Task>? cooperativeYield,
        CancellationToken cancellationToken = default)
    {
        SecretEditorRevision revision;
        using (_form.BeginMutation())
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (PreviewRejection(cancellationToken) is { } rejection) return rejection;
            RetireCandidateLocked(stale: false);
            _isBusy = true;
            _errorCode = null;
            revision = SecretEditorRevision.Capture(_form);
            _form.NotifyAfterMutation(RaiseStateChanged);
        }

        SecretGenerationResult? generated = null;
        try
        {
            await Task.Yield();
            if (cancellationToken.IsCancellationRequested)
                return CancelPreview();
            if (cooperativeYield is not null)
                await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            if (cancellationToken.IsCancellationRequested)
                return CancelPreview();

            generated = SecretGenerator.Generate(_specification, _options);
            using (_form.BeginMutation())
                return PublishPreview(ref generated, revision, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            generated?.Dispose();
            return CancelPreview();
        }
        finally
        {
            generated?.Dispose();
        }
    }

    private DefinitionSecretOperationResult PublishPreview(ref SecretGenerationResult? generated,
        SecretEditorRevision revision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(generated);
        _isBusy = false;
        bool stale = _disposed || _formDisposed || !revision.IsCurrent(_form) ||
            !_form.CanGenerateSecretFromSession(_path) || _form.GetEditorIdentity(_path) != _identity;
        string? failure = stale ? "secret-stale" : PreviewFailure(generated, cancellationToken);
        if (failure is not null)
        {
            generated.Dispose();
            generated = null;
            if (stale) _stale = true;
            return ReportFailure(failure);
        }

        _candidate = generated;
        generated = null;
        _captured = revision;
        _hasCandidate = true;
        _stale = false;
        _errorCode = "secret-preview-ready";
        _form.NotifyAfterMutation(RaiseStateChanged);
        return new() { Succeeded = true, Code = "secret-preview-ready", HasGeneratedPassword = _candidate.GeneratedPassword is not null };
    }

    private DefinitionSecretOperationResult? PreviewRejection(CancellationToken cancellationToken)
    {
        if (_formDisposed || !_form.CanGenerateSecretFromSession(_path))
        {
            _errorCode = "secret-operation-unavailable";
            _form.NotifyAfterMutation(RaiseStateChanged);
            return DefinitionSecretOperationResult.Failure("secret-operation-unavailable");
        }
        if (_isBusy) return DefinitionSecretOperationResult.Failure("secret-busy");
        if (cancellationToken.IsCancellationRequested) return DefinitionSecretOperationResult.Failure("secret-cancelled");

        _assessment = Bounds.Evaluate(_options);
        if (_assessment.IsValid) return null;
        RetireCandidateLocked(stale: false);
        _errorCode = _assessment.ErrorCode;
        _form.NotifyAfterMutation(RaiseStateChanged);
        return DefinitionSecretOperationResult.Failure(_errorCode ?? "secret-generation-policy-invalid");
    }

    private string? PreviewFailure(SecretGenerationResult generated, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return "secret-cancelled";
        if (!generated.Succeeded) return generated.ErrorCode ?? "secret-generation-failed";
        return _form.TryReadGeneratedValue(_path, generated, out _) ? null : "secret-generated-value-invalid";
    }

    private DefinitionSecretOperationResult CancelPreview()
    {
        using (_form.BeginMutation())
        {
            _isBusy = false;
            return ReportFailure("secret-cancelled");
        }
    }

    private DefinitionSecretOperationResult ReportFailure(string code)
    {
        _errorCode = code;
        if (!_disposed && !_formDisposed) _form.NotifyAfterMutation(RaiseStateChanged);
        return DefinitionSecretOperationResult.Failure(code);
    }

    /// <summary>Explicit caller custody transfer of the preview value without writing it to form state or any clipboard.</summary>
    public string? CopyPreview()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_form.SyncGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_formDisposed || _stale || !_hasCandidate || _candidate?.Output is null || !_form.CanGenerateSecretFromSession(_path))
                return null;
            return _candidate.Output.CopyValue();
        }
    }

    public Task<DefinitionSecretOperationResult> ApplyAsync(CancellationToken cancellationToken = default)
    {
        using (_form.BeginMutation(PresentationStrings.Get(key: "UndoActionGenerateSecret", locale: _form.Locale)))
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (cancellationToken.IsCancellationRequested)
                return RejectApplication("secret-cancelled", stale: false);
            if (_isBusy)
                return Task.FromResult(DefinitionSecretOperationResult.Failure("secret-busy"));
            if (_formDisposed || !_form.CanGenerateSecretFromSession(_path))
                return RejectApplication(_stale ? "secret-stale" : "secret-operation-unavailable", _stale);
            if (!HasCurrentCandidate())
                return RejectApplication("secret-stale", stale: true);

            SecretGenerationResult? staged = _candidate;
            _candidate = null;
            _hasCandidate = false;
            try
            {
                DefinitionSecretOperationResult result = _form.CommitGeneratedSecretResult(_path, _identity, ref staged, cancellationToken);
                _errorCode = result.Code;
                if (!_formDisposed) _form.NotifyAfterMutation(RaiseStateChanged);
                return Task.FromResult(result);
            }
            finally
            {
                staged?.Dispose();
            }
        }
    }

    private bool HasCurrentCandidate() =>
        !_stale && _candidate is not null && _hasCandidate &&
        _captured.IsCurrent(_form) &&
        _form.GetEditorIdentity(_path) == _identity;

    private Task<DefinitionSecretOperationResult> RejectApplication(string code, bool stale)
    {
        RetireCandidateLocked(stale);
        return Task.FromResult(ReportFailure(code));
    }

    public void Cancel()
    {
        using (_form.BeginMutation())
        {
            if (_disposed) return;
            RetireCandidateLocked(stale: false);
            _errorCode = "secret-cancelled";
            if (!_formDisposed) _form.NotifyAfterMutation(RaiseStateChanged);
        }
    }

    internal void RetireFromForm(SecretSessionRetirement reason)
    {
        if (reason == SecretSessionRetirement.ResultRetired)
        {
            if (_hasCandidate || _candidate is not null) RetireCandidateLocked(_hasCandidate);
        }
        else
        {
            RetireCandidateLocked(stale: false);
            _errorCode = _form.CanGenerateSecretFromSession(_path) ? null : "secret-operation-unavailable";
            if (reason == SecretSessionRetirement.FormDisposed) _formDisposed = true;
        }
        if (!_disposed && (!_formDisposed || reason != SecretSessionRetirement.ResultRetired))
            _form.NotifyAfterMutation(RaiseStateChanged);
    }

    public void Dispose()
    {
        using (_form.BeginMutation())
        {
            if (_disposed) return;
            _disposed = true;
            RetireCandidateLocked(stale: false);
            _form.UnregisterSecretSession(this);
        }
    }

    public override string ToString() =>
        $"{nameof(DefinitionSecretGeneratorSession)}:HasCandidate={HasCandidate}:EntropyBits={EstimatedEntropyBits:F1}:Stale={_stale}";

    private void RetireCandidateLocked(bool stale)
    {
        _candidate?.Dispose();
        _candidate = null;
        _hasCandidate = false;
        _stale = stale;
    }

    private void RaiseStateChanged() => OnPropertyChanged(string.Empty);
}

internal readonly record struct SecretEditorRevision(long InputRevision, long Generation)
{
    internal static SecretEditorRevision Capture(DefinitionFormModel form) =>
        new(InputRevision: form.InputRevision, Generation: form.CurrentSecretGeneration);

    internal bool IsCurrent(DefinitionFormModel form) =>
        Generation == form.CurrentSecretGeneration && InputRevision == form.InputRevision;
}
