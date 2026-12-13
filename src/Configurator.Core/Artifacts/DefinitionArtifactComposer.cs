namespace Configurator.Core.Artifacts;

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

public static class DefinitionArtifactComposer
{
    private static readonly ActivitySource PreparationDiagnostics = new("Configurator.Core.Preparation");

    /// <summary>
    /// Emits a synchronous point observation through ActivityStarted, with only admitted metadata.
    /// The activity's Parent is the caller's ambient activity; disposal restores it before preparation continues.
    /// Activity duration measures notification overhead, not the named preparation operation.
    /// </summary>
    internal static void ObservePreparation(string name, bool? draft = null, string? artifactId = null)
    {
        using Activity? activity = PreparationDiagnostics.CreateActivity(name, ActivityKind.Internal);
        if (activity is null) return;
        if (draft is { } draftMode) activity.SetTag("draft", draftMode);
        if (artifactId is not null) activity.SetTag("artifact.id", artifactId);
        activity.Start();
    }

    public static DefinitionArtifactResult Compose(
        PreparationDefinition definition, string artifactId, AnswerSnapshot answers,
        CancellationToken cancellationToken = default)
        => ComposeCore(definition, artifactId, answers, draft: false, [], cancellationToken);

    internal static DefinitionArtifactResult ComposeCore(PreparationDefinition definition, string artifactId,
        AnswerSnapshot answers, bool draft, List<DefinitionDraftCompletion> completions,
        CancellationToken cancellationToken = default)
        => new ValidatedComposition(definition, answers, draft, cancellationToken).Compose(artifactId, completions);

    /// <summary>Owns validation for exactly one definition, answer snapshot and mode; callers cannot supply validation.</summary>
    internal sealed class ValidatedComposition
    {
        private readonly object _batch = new();
        private readonly PreparationDefinition _definition;
        private readonly long _inputRevision;
        private readonly bool _draft;
        private readonly CancellationToken _cancellationToken;
        private readonly DefinitionValidationResult _validation;
        private readonly CooperativeYieldGate? _yieldGate;

        internal ValidatedComposition(PreparationDefinition definition, AnswerSnapshot answers, bool draft,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(answers);
            _definition = definition;
            _inputRevision = answers.InputRevision;
            _draft = draft;
            _cancellationToken = cancellationToken;
            _validation = draft ? DefinitionValidator.ValidateDraft(definition, answers, cancellationToken)
                : DefinitionValidator.Validate(definition, answers, cancellationToken);
        }

        internal ValidatedComposition(PreparationDefinition definition, DefinitionEvaluationInput answers,
            CancellationToken cancellationToken)
        {
            _definition = definition;
            _inputRevision = answers.InputRevision;
            _cancellationToken = cancellationToken;
            _validation = DefinitionValidator.Validate(definition, answers, cancellationToken);
        }

        private ValidatedComposition(PreparationDefinition definition, long inputRevision, bool draft,
            DefinitionValidationResult validation, CooperativeYieldGate? yieldGate, CancellationToken cancellationToken)
        {
            _definition = definition;
            _inputRevision = inputRevision;
            _draft = draft;
            _validation = validation;
            _yieldGate = yieldGate;
            _cancellationToken = cancellationToken;
        }

        internal static async ValueTask<ValidatedComposition> CreateAsync(PreparationDefinition definition, AnswerSnapshot answers,
            bool draft, CooperativeYieldGate? yieldGate, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(answers);
            cancellationToken.ThrowIfCancellationRequested();
            DefinitionValidationResult validation = await DefinitionValidator.ValidateCooperativeAsync(
                definition, answers, draft, yieldGate, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            return new ValidatedComposition(definition, answers.InputRevision, draft, validation, yieldGate, cancellationToken);
        }

        internal DefinitionValidationResult Validation => _validation;
        private readonly DefinitionExpressionBudget _expressions = new();

        internal DefinitionArtifactResult Compose(string artifactId, List<DefinitionDraftCompletion> completions)
        {
            var execution = new ProjectionExecution();
            try
            {
                using var steps = Steps(artifactId, completions, execution);
                while (steps.MoveNext())
                    if (steps.Current is { } result) return result;
                throw new InvalidOperationException("artifact-projection-result-missing");
            }
            catch (DefinitionException exception) { return execution.Failure(exception.Code); }
            catch (CompositionException) { return new(null, [new(Code: DefinitionDiagnosticCodes.ArtifactLimit, FieldId: "")]); }
        }

        internal async ValueTask<DefinitionArtifactResult> ComposeAsync(string artifactId, List<DefinitionDraftCompletion> completions)
        {
            var execution = new ProjectionExecution();
            try
            {
                using var steps = Steps(artifactId, completions, execution);
                while (steps.MoveNext())
                {
                    if (steps.Current is { } result) return result;
                    if (_yieldGate is not null) await _yieldGate.StepAsync().ConfigureAwait(continueOnCapturedContext: false);
                }
                throw new InvalidOperationException("artifact-projection-result-missing");
            }
            catch (DefinitionException exception) { return execution.Failure(exception.Code); }
            catch (CompositionException) { return new(null, [new(Code: DefinitionDiagnosticCodes.ArtifactLimit, FieldId: "")]); }
        }

        // A null step is one cooperative checkpoint. A result always ends the projection.
        private IEnumerator<DefinitionArtifactResult?> Steps(string artifactId, List<DefinitionDraftCompletion> completions,
            ProjectionExecution execution)
        {
            ArgumentNullException.ThrowIfNull(artifactId);
            _cancellationToken.ThrowIfCancellationRequested();
            ArtifactDefinition? artifact = _definition.Artifacts.SingleOrDefault(item => item.Id == artifactId);
            if (artifact is null)
            {
                yield return execution.Failure(DefinitionDiagnosticCodes.ArtifactUnknown);
                yield break;
            }
            if (Refusal(artifact, execution) is { } refusal)
            {
                yield return refusal;
                yield break;
            }

            var projection = new ArtifactProjection(_definition, artifact, _draft, completions, _validation,
                _expressions, _cancellationToken);
            execution.Projection = projection;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            ObservePreparation("ProjectionStarted");
#endif
            using var buffer = new ZeroingByteBufferWriter();
            bool include;
            using (var writer = new Utf8JsonWriter(buffer))
            {
                using var projected = projection.Project(writer);
                while (projected.MoveNext() && projected.Current == ProjectionStep.Checkpoint) yield return null;
                include = projected.Current.IsIncluded();
            }

            // Writer disposal commits any pending bytes before serialization reads the buffer.
            if (!include)
            {
                yield return execution.Failure(DefinitionDiagnosticCodes.ArtifactOmitted);
                yield break;
            }
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            ObservePreparation("ProjectionCompleted");
#endif
            yield return Serialize(artifact, buffer, completions);
        }

        private DefinitionArtifactResult? Refusal(ArtifactDefinition artifact, ProjectionExecution execution)
        {
            if (!_validation.IsReady) return new(null, _validation.Diagnostics);
            if (!IsEligible(artifact.Id)) return execution.Failure(DefinitionDiagnosticCodes.ArtifactContext);

            // Refuse undecided protected dependencies before evaluating even an ancestor's when.
            foreach (DefinitionPath path in artifact.SecretDependencies)
                if (_validation.IsPathUndecided(path) || !_validation.TryGetEffectiveValue(path, out _))
                    return execution.Failure(_draft ? DefinitionDiagnosticCodes.DraftDependencyUnresolved
                        : DefinitionDiagnosticCodes.ExpressionUnavailable);
            return null;
        }

        private DefinitionArtifactResult Serialize(ArtifactDefinition artifact, ZeroingByteBufferWriter buffer,
            List<DefinitionDraftCompletion> completions)
        {
            _cancellationToken.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            ObservePreparation("SerializationStarted");
#endif
            if (buffer.WrittenCount > CompositionLimits.DefaultAggregateSourceBytes)
                throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactLimit);

            using JsonDocument? document = artifact.Format == DefinitionArtifactFormat.Json
                ? null : JsonDocument.Parse(buffer.WrittenMemory);
            byte[]? bytes = null;
            try
            {
                if (document is not null)
                {
                    bytes = SerializeDocument(document.RootElement, artifact, completions);
                    if (_draft && completions.Count > 0 && artifact.Format == DefinitionArtifactFormat.Dotenv)
                    {
                        byte[] original = bytes;
                        bytes = Encoding.UTF8.GetBytes("# Draft: fill deferred secret keys before use.\n" + Encoding.UTF8.GetString(original));
                        CryptographicOperations.ZeroMemory(original);
                    }
                    if (bytes.Length > CompositionLimits.DefaultAggregateSourceBytes)
                        throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactLimit);
                }
                _cancellationToken.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                ObservePreparation("SerializationCompleted");
#endif
                ObservePreparation("ArtifactComposed", artifactId: artifact.Id);
                bytes ??= buffer.WrittenSpan.ToArray();
                var result = new DefinitionArtifactResult(new(_batch, artifact, _inputRevision, bytes), _validation.Diagnostics);
                bytes = null;
                return result;
            }
            finally
            {
                if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
            }
        }

        private byte[] SerializeDocument(JsonElement value, ArtifactDefinition artifact,
            List<DefinitionDraftCompletion> completions) => artifact.Format switch
            {
                DefinitionArtifactFormat.Yaml => DefinitionArtifactSerializer.WriteYaml(value),
                DefinitionArtifactFormat.Dotenv => DefinitionArtifactSerializer.WriteDotenv(value, artifact,
                    _definition.Configuration, _draft, completions, _cancellationToken),
                DefinitionArtifactFormat.Markdown => DefinitionArtifactSerializer.WriteMarkdown(value),
                _ => throw new DefinitionException(DefinitionDiagnosticCodes.FormatInvalid)
            };

        internal bool IsEligible(string artifactId) => _validation.ConfigurationContext is not { } context
            || context.EligibleArtifactIds.Contains(artifactId, StringComparer.Ordinal);

        internal IReadOnlyList<DefinitionDiagnostic> ValidationDiagnostics => _validation.Diagnostics;
    }

    private sealed class ProjectionExecution
    {
        internal ArtifactProjection? Projection { get; set; }
        internal DefinitionArtifactResult Failure(string code) =>
            new(null, [new(Code: code, FieldId: Projection?.UnresolvedField ?? "")]);
    }
}
