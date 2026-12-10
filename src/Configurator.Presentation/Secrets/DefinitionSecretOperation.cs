namespace Configurator.Presentation;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Configurator.Core.Definitions;
using Configurator.Core.Secrets;

public sealed record DefinitionSecretOperationResult(bool Succeeded, string Code, bool HasGeneratedPassword = false,
    bool ObserverFailed = false);
public sealed record DefinitionSecretOperation(bool IsRunning, string Code, bool HasGeneratedPassword,
    [property: JsonIgnore] string? EditorIdentity = null)
{
    public override string ToString() => $"{nameof(DefinitionSecretOperation)}:{Code}:Running={IsRunning}";
}

public sealed partial class DefinitionFormModel
{
    private long _secretGeneration;
    private bool _secretRunning;
    private SecretGenerationResult? _secretResult;
    private DefinitionSecretOperation _secretOperation = new(IsRunning: false, "secret-idle", HasGeneratedPassword: false);
    private readonly List<DefinitionSecretGeneratorSession> _secretSessions = [];

    internal object SyncGate => _gate;
    internal long CurrentSecretGeneration => _secretGeneration;
    internal void NotifyAfterMutation(Action notification) => Notify(notification);

    public DefinitionSecretOperation SecretOperation { get { lock (_gate) return _secretOperation; } }

    public DefinitionSecretGeneratorSession? CreateSecretGeneratorSession(IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return CreateSecretGeneratorSession(DataPath(path));
        }
    }

    public DefinitionSecretGeneratorSession? CreateSecretGeneratorSession(DefinitionPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!TryRootMetadata(path.Segments, out DefinitionFormIndex.Node node, out _) ||
                node.Schema.Secret is not { } specification ||
                Facts.EditorState(path)?.IsActive != true)
            {
                return null;
            }

            SecretGenerationBounds bounds = SecretGenerationBounds.From(specification);
            if (!bounds.SupportsOptions && bounds.ExactByteCount == 0)
                return null;

            string identity = GetEditorIdentity(path);
            var session = new DefinitionSecretGeneratorSession(this, path, identity, specification, bounds);
            _secretSessions.Add(session);
            return session;
        }
    }

    internal bool CanGenerateSecretFromSession(DefinitionPath path) => !_disposed && !_secretRunning && SecretEligible(path);

    internal void UnregisterSecretSession(DefinitionSecretGeneratorSession session) => _secretSessions.Remove(session);

    private void NotifySecretSessions(bool consentChanged, bool formDisposed)
    {
        if (_secretSessions.Count == 0) return;
        foreach (DefinitionSecretGeneratorSession session in _secretSessions.ToArray())
            session.RetireFromForm(consentChanged: consentChanged, formDisposed: formDisposed);
    }

    public bool CanGenerateSecret(IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate) return !_disposed && !_secretRunning && SecretEligible(DataPath(path));
    }

    public bool CanGenerateSecret(DefinitionPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate) return !_secretRunning && SecretEligible(path);
    }

    private bool SecretEligible(DefinitionPath path)
    {
        if (_disposed || !TryRootMetadata(path.Segments, out DefinitionFormIndex.Node node, out bool inheritedSecret) ||
            SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets &&
                DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret) ||
            Facts.EditorState(path)?.IsActive != true) return false;
        return DefinitionSecretOperations.Resolve(Definition, Omitted,
            Facts.Validation, path, out _) is not null;
    }

    /// <summary>Copies transient input, applies only to the captured editor revision, and owns any original password until dismissal.</summary>
    public Task<DefinitionSecretOperationResult> GenerateSecretAsync(IReadOnlyList<string> path,
        ReadOnlyMemory<char> input = default, Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        DefinitionPath location;
        lock (_gate)
        {
            if (_disposed) return Task.FromResult(new DefinitionSecretOperationResult(Succeeded: false, "secret-operation-unavailable"));
            location = DataPath(path);
        }
        return GenerateSecretAsync(location, null, input, cooperativeYield, cancellationToken);
    }

    /// <summary>Generates through the same custody and revision fence at literal configuration coordinates.</summary>
    public Task<DefinitionSecretOperationResult> GenerateSecretAsync(DefinitionPath location,
        ReadOnlyMemory<char> input = default, Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default) =>
        GenerateSecretAsync(location, null, input, cooperativeYield, cancellationToken);

    /// <summary>Generates using validated <see cref="SecretGenerationOptions"/> through the same custody and revision fence.</summary>
    public Task<DefinitionSecretOperationResult> GenerateSecretAsync(IReadOnlyList<string> path,
        SecretGenerationOptions options, ReadOnlyMemory<char> input = default,
        Func<CancellationToken, ValueTask>? cooperativeYield = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);
        DefinitionPath location;
        lock (_gate)
        {
            if (_disposed) return Task.FromResult(new DefinitionSecretOperationResult(Succeeded: false, "secret-operation-unavailable"));
            location = DataPath(path);
        }
        return GenerateSecretAsync(location, options, input, cooperativeYield, cancellationToken);
    }

    private async Task<DefinitionSecretOperationResult> GenerateSecretAsync(DefinitionPath location,
        SecretGenerationOptions? options, ReadOnlyMemory<char> input = default,
        Func<CancellationToken, ValueTask>? cooperativeYield = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        DefinitionSecretSpecification specification;
        string? identity = null;
        long revision, generation;
        char[]? ownedInput = null;
        bool started = false;
        SecretGenerationResult? result = null;
        DefinitionSecretOperationResult? committed = null;
        string terminalCode = "secret-generation-failed";
        DefinitionSecretOperationResult Reject(string code)
        {
            terminalCode = code;
            return new(Succeeded: false, code);
        }
        try
        {
            using (BeginMutation())
            {
                if (_secretRunning) return new(Succeeded: false, "secret-busy");
                if (!SecretEligible(location)) return new(Succeeded: false, "secret-operation-unavailable");
                if (cancellationToken.IsCancellationRequested) return new(Succeeded: false, "secret-cancelled");
                if (input.Length > 65536 || Encoding.UTF8.GetByteCount(input.Span) > 65536)
                    return new(Succeeded: false, "secret-input-limit");
                RetireSecretResult();
                specification = GetEditorSchema(location)!.Secret!;
                identity = GetEditorIdentity(location);
                revision = InputRevision;
                generation = _secretGeneration;
                ownedInput = input.ToArray();
                _secretRunning = started = true;
                _secretOperation = new(IsRunning: true, "secret-running", HasGeneratedPassword: false, identity);
                OnPropertyChanged(nameof(SecretOperation));
                OnViewChanged();
            }
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            result = await Task.Run(() => options is not null
                ? SecretGenerator.Generate(specification, options, ownedInput)
                : SecretGenerator.Generate(specification, ownedInput), cancellationToken);
            if (cooperativeYield is not null) await cooperativeYield(cancellationToken);
            using (BeginMutation(PresentationStrings.Get(key: "UndoActionGenerateSecret", locale: Locale)))
            {
                if (cancellationToken.IsCancellationRequested) return Reject("secret-cancelled");
                if (_disposed || generation != _secretGeneration || revision != InputRevision ||
                    !SecretEligible(location) || GetEditorIdentity(location) != identity)
                    return Reject("secret-stale");
                committed = CommitGeneratedSecretResult(location, identity, ref result, cancellationToken);
                if (!committed.Succeeded)
                    terminalCode = committed.Code;
                return committed;
            }
        }
        catch (OperationCanceledException) { return Reject("secret-cancelled"); }
        catch (AggregateException)
        {
            terminalCode = "secret-observer-failed";
            return committed is not null ? committed with { ObserverFailed = true }
                : new(Succeeded: false, "secret-observer-failed", ObserverFailed: true);
        }
        catch (Exception)
        {
            // Containment reason: Preserve a committed secret result or return a fixed failure code without exposing generator details.
            return committed ?? Reject("secret-generation-failed");
        }
        finally
        {
            if (ownedInput is not null) CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(ownedInput.AsSpan()));
            result?.Dispose();
            if (started)
            {
                try
                {
                    using (BeginMutation())
                    {
                        _secretRunning = false;
                        if (_secretOperation.IsRunning) _secretOperation = new(IsRunning: false, terminalCode, HasGeneratedPassword: false, identity);
                        if (!_disposed)
                        {
                            OnPropertyChanged(nameof(SecretOperation));
                            OnViewChanged();
                        }
                    }
                }
                catch (AggregateException) { /* Observer failure cannot undo a committed answer or prevent cleanup. */ }
            }
        }
    }

    /// <summary>Explicit custody transfer to the caller; subsequent clearing cannot erase this string or clipboard copies.</summary>
    public string? CopyGeneratedPassword()
    {
        lock (_gate) return _disposed ? null : _secretResult?.GeneratedPassword?.CopyValue();
    }

    public void DismissSecretResult()
    {
        using (BeginMutation())
        {
            RetireSecretResult();
            if (!_disposed) OnViewChanged();
        }
    }

    internal DefinitionSecretOperationResult CommitGeneratedSecretResult(DefinitionPath location, string identity,
        ref SecretGenerationResult? result, CancellationToken cancellationToken)
    {
        if (result is null || !result.Succeeded || result.Output is null)
            return new(Succeeded: false, result?.ErrorCode ?? "secret-generation-failed");
        JsonElement value = JsonSerializer.SerializeToElement(result.Output.CopyValue());
        DefinitionNode? schema = GetEditorSchema(location.Segments);
        if (schema is null || !DefinitionValidator.ValueValid(schema, value))
            return new(Succeeded: false, "secret-generated-value-invalid");
        AnswerSnapshot candidate = DefinitionSecretOperations.Replace(Snapshot(), Facts.Validation, location, value);
        DefinitionValidationResult candidateValidation = DefinitionValidator.Validate(Definition, candidate, cancellationToken);
        if (DefinitionSecretOperations.Resolve(Definition, candidate.Omitted, candidateValidation, location, out _) is null)
            return new(Succeeded: false, "secret-generated-value-invalid");
        if (!SetValue(location, value))
            return new(Succeeded: false, "secret-apply-failed");
        if (TryOrdinaryRootPath(location.Segments, out string[] ordinary))
            Fields[_index!.FieldPositions[ordinary[0]]].RecordOrigin(ordinary, DefinitionAnswerOrigin.Generated);
        else RecordRootOrigin(location.Segments, DefinitionAnswerOrigin.Generated);
        _facts = null;
        bool hasGeneratedPassword = result.GeneratedPassword is not null;
        if (hasGeneratedPassword)
            _secretResult = result;
        else
            result.Dispose();
        result = null;
        _secretOperation = new(IsRunning: false, "secret-generated", hasGeneratedPassword, identity);
        OnPropertyChanged(nameof(SecretOperation));
        OnViewChanged();
        return new(Succeeded: true, "secret-generated", hasGeneratedPassword);
    }

    private void RetireSecretResult()
    {
        _secretGeneration = checked(_secretGeneration + 1);
        _secretResult?.Dispose();
        _secretResult = null;
        _secretOperation = new(_secretRunning, "secret-retired", HasGeneratedPassword: false);
        NotifySecretSessions(consentChanged: false, formDisposed: false);
        OnPropertyChanged(nameof(SecretOperation));
    }
}
