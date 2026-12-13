namespace Configurator.Terminal.Operations;

using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Composes and consumes bundles on a worker while keeping answer-derived bytes scoped to the operation.</summary>
internal sealed class TerminalBundleWorker
{
    private readonly IProtectedArtifactWriter _writer;
    private readonly string _baseDirectory;
    private readonly Func<CancellationToken, Task>? _beforePublication;
    private readonly Func<CancellationToken, Task>? _beforePreparation;
    private readonly Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>,
        CancellationToken, Task<TerminalArtifactResult>> _publishBundle;
    private readonly Action<ProtectedArtifactBundleOutcome> _recordOutcome;
    private readonly Func<long> _readGeneration;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
    internal string? ProbeDirectory { get; set; }
#endif

    internal TerminalBundleWorker(
        IProtectedArtifactWriter writer, string baseDirectory,
        Func<CancellationToken, Task>? beforePublication,
        Func<CancellationToken, Task>? beforePreparation,
        Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>,
            CancellationToken, Task<TerminalArtifactResult>>? publishBundle,
        Action<ProtectedArtifactBundleOutcome> recordOutcome, Func<long> readGeneration)
    {
        _writer = writer;
        _recordOutcome = recordOutcome;
        _readGeneration = readGeneration;
        _baseDirectory = baseDirectory;
        _beforePublication = beforePublication;
        _beforePreparation = beforePreparation;
        _publishBundle = publishBundle ?? (async (artifacts, directory, observe, token) =>
        {
            ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
                writer, artifacts, directory, observe, token).ConfigureAwait(continueOnCapturedContext: false);
            return new(result.Outcomes, result.CompletionCode, result.CleanupFailed);
        });
    }

    internal static async Task<TerminalPreparationOutcome> PrepareLocalAsync(
        LocalEnvWorkspace local, long revision, string[] ids, long generation, CancellationToken cancellationToken)
    {
        try
        {
            var receipt = await Task.Run(async () =>
                await local.PrepareAsync(ids, draft: false, cancellationToken: cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
                cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (receipt is not { Succeeded: true, IsDraft: false })
                return new()
                {
                    Code = cancellationToken.IsCancellationRequested ? TerminalPreparationCode.Cancelled :
                        receipt is null ? TerminalPreparationCode.Retired : TerminalPreparationCode.Invalid
                };
            return new()
            {
                Code = TerminalPreparationCode.Ready,
                InputRevision = revision,
                Generation = generation,
                ArtifactCount = receipt.ArtifactIds.Count,
                LocalReceipt = receipt,
                CancellationToken = cancellationToken
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new() { Code = TerminalPreparationCode.Cancelled };
        }
    }

    internal async Task<TerminalPreparationOutcome> PrepareAsync(
        PreparationDefinition definition, AnswerSnapshot snapshot, string[] selected,
        DefinitionOutputExportContext exportContext, long generation, CancellationToken cancellationToken)
    {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-end");
        Configurator.Engineering.MeasureNativePreparation.Mark("dispatch");
#endif
        try
        {
            int count = await Task.Run(async () =>
            {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                Configurator.Engineering.MeasureNativePreparation.Mark("worker-start");
#endif
                if (_beforePreparation is not null) await _beforePreparation(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                using DefinitionBundleResult bundle = DefinitionBundleComposer.Compose(
                    definition, selected, snapshot, cancellationToken);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                Configurator.Engineering.MeasureNativePreparation.Mark("composition-end");
#endif
                return bundle.Succeeded ? bundle.Artifacts.Count : 0;
            }, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            return new()
            {
                Code = count > 0 ? TerminalPreparationCode.Ready : TerminalPreparationCode.Invalid,
                InputRevision = snapshot.InputRevision,
                Generation = generation,
                ArtifactCount = count,
                ExportContext = exportContext,
                CancellationToken = cancellationToken
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new() { Code = TerminalPreparationCode.Cancelled };
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Settle preparation with a value-free failure outcome without treating caller cancellation as a fault.
            return new() { Code = TerminalPreparationCode.Failed };
        }
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        finally
        {
            Configurator.Engineering.MeasureNativePreparation.Mark("physical-settled");
        }
#endif
    }

    internal bool ProtectedOutputAvailable => _writer.IsAvailable;

    internal async Task<TerminalArtifactResult> PublishAsync(
        DefinitionFormModel form, LocalEnvWorkspace? workspace, TerminalPreparation? prepared, string[] selected,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (prepared?.InputRevision != form.InputRevision || selected.Length == 0)
            return Outcome(selected, ProtectedArtifactStatus.InvalidRequest);
        if (!_writer.IsAvailable)
            return Outcome(selected, ProtectedArtifactStatus.UnsupportedPlatform);
        if (workspace is { } local)
            return prepared.LocalReceipt is { } receipt
                ? await PublishLocalAsync(local, receipt, selected, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)
                : Outcome(selected, ProtectedArtifactStatus.InvalidRequest);

#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-start");
#endif
        var snapshot = form.Snapshot();
        if (snapshot.InputRevision != prepared.InputRevision)
            return Outcome(selected, ProtectedArtifactStatus.InvalidRequest);
        PreparationDefinition definition = form.Definition;
        long generation = _readGeneration();
        return await PublishBundleAsync(definition, snapshot, selected, generation, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private async Task<TerminalArtifactResult> PublishBundleAsync(
        PreparationDefinition definition, AnswerSnapshot snapshot, string[] selected, long generation,
        CancellationToken cancellationToken)
    {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-end");
        Configurator.Engineering.MeasureNativePreparation.Mark("dispatch");
#endif
        return await Task.Run(async () =>
        {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("worker-start");
#endif
            using DefinitionBundleResult bundle = DefinitionBundleComposer.Compose(definition, selected, snapshot, cancellationToken);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("composition-end");
#endif
            if (!bundle.Succeeded || generation != _readGeneration())
                return Outcome(selected, ProtectedArtifactStatus.InvalidRequest);
            if (_beforePublication is not null) await _beforePublication(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("consumer-start");
            TerminalArtifactResult result = await _publishBundle(bundle.Artifacts, ProbeDirectory ?? _baseDirectory,
                _recordOutcome, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            Configurator.Engineering.MeasureNativePreparation.Mark("consumer-end");
            return result;
#else
            return await _publishBundle(bundle.Artifacts, _baseDirectory, _recordOutcome, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
#endif
        }, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private Task<TerminalArtifactResult> PublishLocalAsync(LocalEnvWorkspace local, LocalPreparationReceipt receipt,
        string[] selected, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        TerminalArtifactResult? result = null;
        await local.ExportAsync(receipt, async (artifacts, token) =>
        {
            if (_beforePublication is not null) await _beforePublication(token).ConfigureAwait(continueOnCapturedContext: false);
            token.ThrowIfCancellationRequested();
            result = await _publishBundle(artifacts, _baseDirectory, _recordOutcome, token).ConfigureAwait(continueOnCapturedContext: false);
        }, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        return result ?? Outcome(selected, ProtectedArtifactStatus.InvalidRequest);
    }, cancellationToken);

    private static TerminalArtifactResult Outcome(IEnumerable<string> selected, ProtectedArtifactStatus status) =>
        new(selected.Select(id => new ProtectedArtifactBundleOutcome(id, ProtectedArtifactCommitResult.NotInstalled(status))));
}
