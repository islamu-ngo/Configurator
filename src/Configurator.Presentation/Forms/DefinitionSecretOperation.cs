namespace Configurator.Presentation;

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Configurator.Core.Definitions;
using Configurator.Core.Secrets;

internal enum SecretSessionRetirement
{
    ResultRetired,
    ConsentChanged,
    FormDisposed
}

public sealed record DefinitionSecretOperationResult
{
    public required bool Succeeded { get; init; }
    public required string Code { get; init; }
    public bool HasGeneratedPassword { get; init; }
    public bool ObserverFailed { get; init; }

    internal static DefinitionSecretOperationResult Failure(string code) => new() { Succeeded = false, Code = code };

    internal static DefinitionSecretOperationResult AfterFailure(DefinitionSecretOperationResult? committed,
        bool observerFailed, ref string terminalCode)
    {
        // Mutation disposal can fail after commit. Preserve that result and its password custody.
        if (observerFailed)
        {
            terminalCode = "secret-observer-failed";
            return committed is not null ? committed with { ObserverFailed = true }
                : new() { Succeeded = false, Code = terminalCode, ObserverFailed = true };
        }
        if (committed is not null) return committed;
        terminalCode = "secret-generation-failed";
        return Failure(terminalCode);
    }
}

public sealed record DefinitionSecretOperation(bool IsRunning, string Code, bool HasGeneratedPassword,
    [property: JsonIgnore] string? EditorIdentity = null)
{
    public override string ToString() => $"{nameof(DefinitionSecretOperation)}:{Code}:Running={IsRunning}";
}

public sealed partial class DefinitionFormModel
{
    internal object SyncGate => _lifetime.Gate;
    internal long CurrentSecretGeneration => _lifetime.SecretOperations.Generation;
    internal void NotifyAfterMutation(Action notification) => _lifetime.Mutations.Notify(notification);
    public DefinitionSecretOperation SecretOperation => _lifetime.SecretOperations.Current;
    public DefinitionSecretGeneratorSession? CreateSecretGeneratorSession(IReadOnlyList<string> path) =>
        _lifetime.SecretOperations.CreateSession(path);
    public DefinitionSecretGeneratorSession? CreateSecretGeneratorSession(DefinitionPath path) =>
        _lifetime.SecretOperations.CreateSession(path);
    internal bool CanGenerateSecretFromSession(DefinitionPath path) => _lifetime.SecretOperations.CanGenerateFromSession(path);
    internal void UnregisterSecretSession(DefinitionSecretGeneratorSession session) => _lifetime.SecretOperations.Unregister(session);
    public bool CanGenerateSecret(IReadOnlyList<string> path) => _lifetime.SecretOperations.CanGenerate(path);
    public bool CanGenerateSecret(DefinitionPath path) => _lifetime.SecretOperations.CanGenerate(path);

    /// <summary>Copies transient input, applies only to the captured editor revision, and owns any original password until dismissal.</summary>
    public Task<DefinitionSecretOperationResult> GenerateSecretAsync(IReadOnlyList<string> path,
        ReadOnlyMemory<char> input = default, Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default) =>
        _lifetime.SecretOperations.GenerateAsync(path, input, cooperativeYield, cancellationToken);
    /// <summary>Generates through the same custody and revision fence at literal configuration coordinates.</summary>
    public Task<DefinitionSecretOperationResult> GenerateSecretAsync(DefinitionPath location,
        ReadOnlyMemory<char> input = default, Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default) =>
        _lifetime.SecretOperations.GenerateAsync(location, null, input, cooperativeYield, cancellationToken);
    /// <summary>Generates using validated <see cref="SecretGenerationOptions"/> through the same custody and revision fence.</summary>
    public Task<DefinitionSecretOperationResult> GenerateSecretAsync(IReadOnlyList<string> path,
        SecretGenerationOptions options, ReadOnlyMemory<char> input = default,
        Func<CancellationToken, ValueTask>? cooperativeYield = null, CancellationToken cancellationToken = default) =>
        _lifetime.SecretOperations.GenerateAsync(path, options, input, cooperativeYield, cancellationToken);

    /// <summary>Explicit custody transfer to the caller; subsequent clearing cannot erase this string or clipboard copies.</summary>
    public string? CopyGeneratedPassword() => _lifetime.SecretOperations.CopyGeneratedPassword();
    public void DismissSecretResult() => _lifetime.SecretOperations.Dismiss();
    internal DefinitionSecretOperationResult CommitGeneratedSecretResult(DefinitionPath location, string identity,
        ref SecretGenerationResult? result, CancellationToken cancellationToken) =>
        _lifetime.SecretOperations.Commit(location, identity, ref result, cancellationToken);
    internal bool TryReadGeneratedValue(DefinitionPath location, SecretGenerationResult result, out JsonElement value) =>
        _lifetime.SecretOperations.TryReadGeneratedValue(location, result, out value);

    private sealed class SecretOperations(FormLifetime lifetime)
    {
        private long _secretGeneration;
        private bool _secretRunning;
        private SecretGenerationResult? _secretResult;
        private DefinitionSecretOperation _secretOperation = new(IsRunning: false, "secret-idle", HasGeneratedPassword: false);
        private readonly List<DefinitionSecretGeneratorSession> _secretSessions = [];

        internal long Generation => _secretGeneration;
        internal DefinitionSecretOperation Current { get { lock (lifetime.Gate) return _secretOperation; } }

        internal DefinitionSecretGeneratorSession? CreateSession(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return CreateSession(lifetime.Form.DataPath(path));
            }
        }

        internal DefinitionSecretGeneratorSession? CreateSession(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryRootMetadata(path.Segments, out DefinitionFormIndex.Node node, out _) ||
                    node.Schema.Secret is not { } specification ||
                    lifetime.Form.Facts.EditorState(path)?.IsActive != true)
                {
                    return null;
                }

                SecretGenerationBounds bounds = SecretGenerationBounds.From(specification);
                if (!bounds.SupportsOptions && bounds.ExactByteCount == 0)
                    return null;

                string identity = lifetime.Form.GetEditorIdentity(path);
                var session = new DefinitionSecretGeneratorSession(lifetime.Form, path, identity, specification, bounds);
                _secretSessions.Add(session);
                return session;
            }
        }

        internal bool CanGenerateFromSession(DefinitionPath path) => !lifetime.Disposed && !_secretRunning && SecretEligible(path);

        internal void Unregister(DefinitionSecretGeneratorSession session) => _secretSessions.Remove(session);

        internal void NotifySessions(SecretSessionRetirement reason)
        {
            if (_secretSessions.Count == 0) return;
            foreach (DefinitionSecretGeneratorSession session in _secretSessions.ToArray())
                session.RetireFromForm(reason);
        }

        internal bool CanGenerate(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate) return !lifetime.Disposed && !_secretRunning && SecretEligible(lifetime.Form.DataPath(path));
        }

        internal bool CanGenerate(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate) return !_secretRunning && SecretEligible(path);
        }

        private bool SecretEligible(DefinitionPath path)
        {
            if (lifetime.Disposed || !lifetime.Form.TryRootMetadata(path.Segments, out DefinitionFormIndex.Node node, out bool inheritedSecret) ||
                lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets &&
                    DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret) ||
                lifetime.Form.Facts.EditorState(path)?.IsActive != true) return false;
            return DefinitionSecretOperations.Resolve(lifetime.Form.Definition, lifetime.Omitted,
                lifetime.Form.Facts.Validation, path, out _) is not null;
        }

        internal Task<DefinitionSecretOperationResult> GenerateAsync(IReadOnlyList<string> path,
            ReadOnlyMemory<char> input, Func<CancellationToken, ValueTask>? cooperativeYield,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(path);
            DefinitionPath location;
            lock (lifetime.Gate)
            {
                if (lifetime.Disposed) return Task.FromResult(DefinitionSecretOperationResult.Failure("secret-operation-unavailable"));
                location = lifetime.Form.DataPath(path);
            }
            return GenerateAsync(location, null, input, cooperativeYield, cancellationToken);
        }

        internal Task<DefinitionSecretOperationResult> GenerateAsync(IReadOnlyList<string> path,
            SecretGenerationOptions options, ReadOnlyMemory<char> input,
            Func<CancellationToken, ValueTask>? cooperativeYield, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(path);
            ArgumentNullException.ThrowIfNull(options);
            DefinitionPath location;
            lock (lifetime.Gate)
            {
                if (lifetime.Disposed) return Task.FromResult(DefinitionSecretOperationResult.Failure("secret-operation-unavailable"));
                location = lifetime.Form.DataPath(path);
            }
            return GenerateAsync(location, options, input, cooperativeYield, cancellationToken);
        }

        internal async Task<DefinitionSecretOperationResult> GenerateAsync(DefinitionPath location, SecretGenerationOptions? options,
            ReadOnlyMemory<char> input, Func<CancellationToken, ValueTask>? cooperativeYield, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(location);
            SecretGenerationRequest? request = null;
            SecretGenerationResult? result = null;
            DefinitionSecretOperationResult? committed = null;
            string terminalCode = "secret-generation-failed";
            DefinitionSecretOperationResult Reject(string code)
            {
                terminalCode = code;
                return DefinitionSecretOperationResult.Failure(code);
            }
            try
            {
                if (!TryStartGeneration(location, input, out request, out string? rejection, cancellationToken))
                    return DefinitionSecretOperationResult.Failure(rejection);
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                result = await Task.Run(() => request.Generate(options), cancellationToken)
                    .ConfigureAwait(continueOnCapturedContext: true);
                if (cooperativeYield is not null) await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
                using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionGenerateSecret", locale: lifetime.Form.Locale)))
                {
                    if (SecretCommitRejection(location, request, cancellationToken) is { } failure)
                        return Reject(failure);
                    committed = Commit(location, request.Identity, ref result, cancellationToken);
                    if (!committed.Succeeded) terminalCode = committed.Code;
                    return committed;
                }
            }
            catch (OperationCanceledException) { return Reject("secret-cancelled"); }
            catch (AggregateException)
            {
                return DefinitionSecretOperationResult.AfterFailure(committed, observerFailed: true, ref terminalCode);
            }
            catch (Exception exception) when (Configurator.Core.ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Preserve a committed secret result or return a fixed failure code without exposing generator details.
                return DefinitionSecretOperationResult.AfterFailure(committed, observerFailed: false, ref terminalCode);
            }
            finally
            {
                string? identity = request?.Identity;
                request?.Dispose();
                result?.Dispose();
                if (identity is not null) FinishGeneration(identity: identity, terminalCode: terminalCode);
            }
        }

        private bool TryStartGeneration(DefinitionPath location, ReadOnlyMemory<char> input,
            [NotNullWhen(true)] out SecretGenerationRequest? request,
            [NotNullWhen(false)] out string? rejection, CancellationToken cancellationToken)
        {
            using (lifetime.Form.BeginMutation())
            {
                request = null;
                rejection = SecretRejection(location, input, cancellationToken);
                if (rejection is not null) return false;

                Retire();
                // The caller must be able to clear the copied input even if a notification throws.
                request = new(lifetime.Form.GetEditorSchema(location)!.Secret!, lifetime.Form.GetEditorIdentity(location),
                    SecretEditorRevision.Capture(lifetime.Form), input.ToArray());
                _secretRunning = true;
                _secretOperation = new(IsRunning: true, "secret-running", HasGeneratedPassword: false, request.Identity);
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.SecretOperation));
                lifetime.InvalidateView();
                return true;
            }
        }

        private string? SecretRejection(DefinitionPath location, ReadOnlyMemory<char> input, CancellationToken cancellationToken)
        {
            if (_secretRunning) return "secret-busy";
            if (!SecretEligible(location)) return "secret-operation-unavailable";
            if (cancellationToken.IsCancellationRequested) return "secret-cancelled";
            return input.Length > 65536 || Encoding.UTF8.GetByteCount(input.Span) > 65536 ? "secret-input-limit" : null;
        }

        private string? SecretCommitRejection(DefinitionPath location, SecretGenerationRequest request, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) return "secret-cancelled";
            if (lifetime.Disposed || !request.Revision.IsCurrent(lifetime.Form) ||
                !SecretEligible(location) || lifetime.Form.GetEditorIdentity(location) != request.Identity)
                return "secret-stale";
            return null;
        }

        private void FinishGeneration(string identity, string terminalCode)
        {
            try
            {
                using (lifetime.Form.BeginMutation())
                {
                    _secretRunning = false;
                    if (_secretOperation.IsRunning) _secretOperation = new(IsRunning: false, terminalCode, HasGeneratedPassword: false, identity);
                    if (!lifetime.Disposed)
                    {
                        lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.SecretOperation));
                        lifetime.InvalidateView();
                    }
                }
            }
            catch (AggregateException) { /* Observer failure cannot undo a committed answer or prevent cleanup. */ }
        }

        internal string? CopyGeneratedPassword()
        {
            lock (lifetime.Gate) return lifetime.Disposed ? null : _secretResult?.GeneratedPassword?.CopyValue();
        }

        internal void Dismiss()
        {
            using (lifetime.Form.BeginMutation())
            {
                Retire();
                if (!lifetime.Disposed) lifetime.InvalidateView();
            }
        }

        internal DefinitionSecretOperationResult Commit(DefinitionPath location, string identity,
            ref SecretGenerationResult? result, CancellationToken cancellationToken)
        {
            if (result is null || !result.Succeeded || result.Output is null)
                return DefinitionSecretOperationResult.Failure(result?.ErrorCode ?? "secret-generation-failed");
            if (!TryReadGeneratedValue(location, result, out JsonElement value))
                return DefinitionSecretOperationResult.Failure("secret-generated-value-invalid");
            AnswerSnapshot candidate = DefinitionSecretOperations.Replace(lifetime.Form.Snapshot(), lifetime.Form.Facts.Validation, location, value);
            DefinitionValidationResult candidateValidation = DefinitionValidator.Validate(lifetime.Form.Definition, candidate, cancellationToken);
            if (DefinitionSecretOperations.Resolve(lifetime.Form.Definition, candidate.Omitted, candidateValidation, location, out _) is null)
                return DefinitionSecretOperationResult.Failure("secret-generated-value-invalid");
            if (!lifetime.Form.SetValue(location, value))
                return DefinitionSecretOperationResult.Failure("secret-apply-failed");
            RecordGeneratedOrigin(location);
            bool hasGeneratedPassword = result.GeneratedPassword is not null;
            if (hasGeneratedPassword)
                _secretResult = result;
            else
                result.Dispose();
            result = null;
            _secretOperation = new(IsRunning: false, "secret-generated", hasGeneratedPassword, identity);
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.SecretOperation));
            lifetime.InvalidateView();
            return new() { Succeeded = true, Code = "secret-generated", HasGeneratedPassword = hasGeneratedPassword };
        }

        internal bool TryReadGeneratedValue(DefinitionPath location, SecretGenerationResult result, out JsonElement value)
        {
            value = JsonSerializer.SerializeToElement(result.Output!.CopyValue());
            DefinitionNode? schema = lifetime.Form.GetEditorSchema(location.Segments);
            return schema is not null && DefinitionValidator.ValueValid(schema, value);
        }

        private void RecordGeneratedOrigin(DefinitionPath location)
        {
            if (lifetime.Form.TryOrdinaryRootPath(location.Segments, out string[] ordinary))
                lifetime.Form.Fields[lifetime.Index!.FieldPosition(ordinary[0])].RecordOrigin(ordinary, DefinitionAnswerOrigin.Generated);
            else lifetime.RootEdits.RecordRootOrigin(location.Segments, DefinitionAnswerOrigin.Generated);
            lifetime.Facts = null;
        }

        internal void Retire()
        {
            _secretGeneration = checked(_secretGeneration + 1);
            _secretResult?.Dispose();
            _secretResult = null;
            _secretOperation = new(_secretRunning, "secret-retired", HasGeneratedPassword: false);
            NotifySessions(SecretSessionRetirement.ResultRetired);
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.SecretOperation));
        }
    }
}

internal sealed class SecretGenerationRequest(DefinitionSecretSpecification specification, string identity,
    SecretEditorRevision revision, char[] input) : IDisposable
{
    internal string Identity { get; } = identity;
    internal SecretEditorRevision Revision { get; } = revision;

    internal SecretGenerationResult Generate(SecretGenerationOptions? options) => options is not null
        ? SecretGenerator.Generate(specification, options, input)
        : SecretGenerator.Generate(specification, input);

    public void Dispose() => CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(input.AsSpan()));
}
