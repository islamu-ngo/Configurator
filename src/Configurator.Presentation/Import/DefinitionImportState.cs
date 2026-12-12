namespace Configurator.Presentation;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Core.Definitions;

/// <summary>Detached operation facts never grant access to recovered private values.</summary>
public sealed record DefinitionImportComparisonResult(bool Succeeded, string Code, DefinitionImportFacts? Report = null);

public sealed partial class DefinitionFormModel
{
    public event EventHandler? ImportComparisonChanged;
    public DefinitionImportFacts? ImportComparison => _lifetime.Imports.Report;
    public string? ImportAutofillCode => _lifetime.Imports.AutofillCode;
    public DefinitionImportSchemaLocation? ImportAutofillSchema => _lifetime.Imports.AutofillSchema;
    public bool CanAdoptImportComparison => _lifetime.Imports.CanAdopt;
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
    internal long[] ReadImportOwnershipProbeState() => _lifetime.Imports.ReadOwnership();
#endif

    /// <summary>Inspects one local file without committing drafts, changing answers or retiring prepared output.</summary>
    public Task<DefinitionImportComparisonResult> CompareAsync(string artifactId,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>>> read, Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default) => _lifetime.Imports.CompareAsync(artifactId, read, cooperativeYield, cancellationToken);
    /// <summary>Invalidates pending inspection and releases the single retained private proposal.</summary>
    public void ClearImportComparison() => _lifetime.Imports.Clear();
    public DefinitionImportResult AdoptImportComparison() => _lifetime.Imports.Adopt();
    /// <summary>Reassesses outside the mutation gate, then adopts only the still-current proposal.</summary>
    public Task<DefinitionImportResult> AdoptImportComparisonAsync(
        Func<CancellationToken, ValueTask> cooperativeYield, CancellationToken cancellationToken = default) =>
        _lifetime.Imports.AdoptAsync(cooperativeYield, cancellationToken);
    /// <summary>Returns declared schema guidance only. Imported ordinals never resolve current workspace entities.</summary>
    public DefinitionImportSchemaExplanation? ExplainImportFinding(DefinitionImportFinding finding) => _lifetime.Imports.ExplainFinding(finding);
    /// <summary>Stops before dynamic map entries when projecting a schema location into declared localized metadata.</summary>
    public DefinitionImportSchemaExplanation? ExplainImportSchema(DefinitionImportSchemaLocation? location) => _lifetime.Imports.ExplainSchema(location);

    private sealed class ImportSession(FormLifetime lifetime) : IDisposable
    {
        private DefinitionImportAssessment<DefinitionImportFacts>? _comparison;
        private long _comparisonRevision;
        private string? _autofillCode;
        private DefinitionImportSchemaLocation? _autofillSchema;

        internal long Generation { get; private set; }
        internal DefinitionImportFacts? Report { get { lock (lifetime.Gate) return _comparison?.Report; } }
        internal string? AutofillCode { get { lock (lifetime.Gate) return _autofillCode; } }
        internal DefinitionImportSchemaLocation? AutofillSchema { get { lock (lifetime.Gate) return _autofillSchema; } }
        internal bool CanAdopt { get { lock (lifetime.Gate) return _comparison is not null && _autofillCode == "import-ready"; } }
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
        internal long[] ReadOwnership()
        {
            lock (lifetime.Gate) return [Generation, _comparison is null ? 0 : 1, lifetime.Disposed ? 1 : 0];
        }
#endif

        internal DefinitionImportSchemaExplanation? ExplainFinding(DefinitionImportFinding finding)
        {
            ArgumentNullException.ThrowIfNull(finding);
            lock (lifetime.Gate)
            {
                if (lifetime.Disposed || _comparison is null ||
                    !_comparison.Report.Findings.Any(current => ReferenceEquals(objA: current, objB: finding)) ||
                    finding.Schema is not { } location) return null;
                return DefinitionImportSchemaExplanation.Resolve(lifetime.Form.Definition, location);
            }
        }

        internal DefinitionImportSchemaExplanation? ExplainSchema(DefinitionImportSchemaLocation? location)
        {
            if (location is null) return null;
            lock (lifetime.Gate)
            {
                return lifetime.Disposed ? null : DefinitionImportSchemaExplanation.Resolve(lifetime.Form.Definition, location);
            }
        }

        internal async Task<DefinitionImportComparisonResult> CompareAsync(string artifactId,
            Func<CancellationToken, Task<ReadOnlyMemory<byte>>> read,
            Func<CancellationToken, ValueTask>? cooperativeYield,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(read);
            long revision;
            long generation;
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                Retire();
                if (lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                    return new(Succeeded: false, "import-secret-consent-required");
                revision = lifetime.Form.InputRevision;
                generation = Generation;
            }
            ReadOnlyMemory<byte> bytes = default;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                bytes = await read(cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
                return await ReviewImportAsync(artifactId, bytes, generation: generation, revision: revision,
                    cooperativeYield, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            }
            catch (OperationCanceledException)
            {
                return new(Succeeded: false, cancellationToken.IsCancellationRequested ? "import-cancelled" : "import-stale");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Containment reason: Return a value-free read failure rather than exposing the import source or access exception.
                return new(Succeeded: false, "import-read-failed");
            }
            finally
            {
                if (MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> storage))
                    CryptographicOperations.ZeroMemory(storage.AsSpan());
            }
        }

        private async Task<DefinitionImportComparisonResult> ReviewImportAsync(string artifactId, ReadOnlyMemory<byte> bytes,
            long generation, long revision, Func<CancellationToken, ValueTask>? cooperativeYield, CancellationToken cancellationToken)
        {
            AnswerSnapshot snapshot;
            HashSet<DefinitionFieldId> defaults;
            lock (lifetime.Gate)
            {
                if (!IsCurrent(generation: generation, revision: revision, cancellationToken))
                    return new(Succeeded: false, "import-stale");
                snapshot = lifetime.Form.Snapshot();
                defaults = ReplaceableDefaults();
            }
            DefinitionImportAssessment<DefinitionImportFacts>? assessment = null;
            try
            {
                assessment = await DefinitionImport.ReviewAsync(lifetime.Form.Definition, artifactId, bytes, snapshot,
                    cooperativeYield is null ? null : YieldCurrent, cancellationToken)
                    .ConfigureAwait(continueOnCapturedContext: true);
                DefinitionImportResult? autofill = assessment.Report.ExecutionCompleted
                    ? cooperativeYield is null
                        ? assessment.AssessAutofill(snapshot, defaults, cancellationToken)
                        : await assessment.AssessAutofillAsync(snapshot, defaults, YieldCurrent, cancellationToken)
                            .ConfigureAwait(continueOnCapturedContext: true)
                    : null;
                using (lifetime.Form.BeginMutation())
                {
                    return PublishImport(ref assessment, autofill, generation: generation, revision: revision, cancellationToken);
                }
            }
            finally
            {
                assessment?.Dispose();
            }

            async ValueTask YieldCurrent(CancellationToken token)
            {
                await cooperativeYield!(token).ConfigureAwait(continueOnCapturedContext: true);
                lock (lifetime.Gate)
                    if (!IsCurrent(generation: generation, revision: revision, token)) throw new OperationCanceledException();
            }
        }

        private DefinitionImportComparisonResult PublishImport(ref DefinitionImportAssessment<DefinitionImportFacts>? assessment,
            DefinitionImportResult? autofill, long generation, long revision, CancellationToken cancellationToken)
        {
            if (!IsCurrent(generation: generation, revision: revision, cancellationToken))
                return new(Succeeded: false, "import-stale");
            DefinitionImportFacts report = assessment!.Report;
            if (!report.ExecutionCompleted)
                return new(Succeeded: false, report.Code, report);
            DefinitionImportResult checkedAutofill = CheckAutofillStorage(autofill!);
            _autofillCode = checkedAutofill.Code;
            _autofillSchema = checkedAutofill.Succeeded ? null : checkedAutofill.Schema;
            _comparisonRevision = revision;
            _comparison = assessment;
            assessment = null;
            NotifyImportComparison();
            return new(Succeeded: true, report.Code, report);
        }

        internal void Clear()
        {
            using (lifetime.Form.BeginMutation()) Retire();
        }

        internal DefinitionImportResult Adopt()
        {
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionImport", locale: lifetime.Form.Locale)))
            {
                if (lifetime.Disposed || _comparison is null || _comparisonRevision != lifetime.Form.InputRevision)
                    return new(Succeeded: false, null, "import-stale");
                if (lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                    return new(Succeeded: false, null, "import-secret-consent-required");
                DefinitionImportResult result = AssessCurrentAutofill(_comparison);
                return CompleteImport(result, revision: _comparisonRevision, generation: Generation, CancellationToken.None);
            }
        }

        internal async Task<DefinitionImportResult> AdoptAsync(
            Func<CancellationToken, ValueTask> cooperativeYield, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(cooperativeYield);
            DefinitionImportAssessment<DefinitionImportFacts> assessment;
            AnswerSnapshot snapshot;
            HashSet<DefinitionFieldId> defaults;
            long revision;
            long generation;
            using (lifetime.Form.BeginMutation())
            {
                if (lifetime.Disposed || _comparison is null || _comparisonRevision != lifetime.Form.InputRevision)
                    return new(Succeeded: false, null, "import-stale");
                if (lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                    return new(Succeeded: false, null, "import-secret-consent-required");
                assessment = _comparison;
                revision = lifetime.Form.InputRevision;
                generation = Generation;
                snapshot = lifetime.Form.Snapshot();
                defaults = ReplaceableDefaults();
            }
            DefinitionImportResult result;
            try
            {
                result = await assessment.AssessAutofillAsync(snapshot, defaults, YieldCurrent, cancellationToken)
                    .ConfigureAwait(continueOnCapturedContext: true);
            }
            catch (OperationCanceledException)
            {
                return new(Succeeded: false, null, cancellationToken.IsCancellationRequested ? "import-cancelled" : "import-stale");
            }
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionImport", locale: lifetime.Form.Locale)))
            {
                if (!StillCurrent(cancellationToken)) return new(Succeeded: false, null, "import-stale");
                return CompleteImport(CheckAutofillStorage(result), revision: revision, generation: generation, cancellationToken);
            }

            bool StillCurrent(CancellationToken token) =>
                IsCurrent(generation: generation, revision: revision, token) &&
                ReferenceEquals(objA: assessment, objB: _comparison);

            async ValueTask YieldCurrent(CancellationToken token)
            {
                await cooperativeYield(token).ConfigureAwait(continueOnCapturedContext: true);
                lock (lifetime.Gate)
                    if (!StillCurrent(token)) throw new OperationCanceledException();
            }
        }

        private DefinitionImportResult CompleteImport(DefinitionImportResult result, long revision, long generation,
            CancellationToken cancellationToken)
        {
            if (result.Succeeded) return lifetime.AnswerSession.AdoptImportedResult(result, revision: revision, generation: generation, cancellationToken);
            _autofillCode = result.Code;
            _autofillSchema = result.Schema;
            NotifyImportComparison();
            return result;
        }

        private DefinitionImportResult AssessCurrentAutofill(DefinitionImportAssessment<DefinitionImportFacts> assessment)
        {
            DefinitionImportResult result = assessment.AssessAutofill(lifetime.Form.Snapshot(), ReplaceableDefaults());
            return CheckAutofillStorage(result);
        }

        private DefinitionImportResult CheckAutofillStorage(DefinitionImportResult result) =>
            DefinitionImportStorage.CheckAutofill(lifetime.Form.Definition, lifetime.Editing, result);

        internal HashSet<DefinitionFieldId> ReplaceableDefaults() =>
            lifetime.Form.Fields.Where(field => field.IsPristineDefault &&
                !lifetime.Omitted.Any(path => path.Segments[0] == field.Definition.Name))
                .Select(field => field.Definition.Id).ToHashSet();

        internal bool HasStorage(AnswerSnapshot answers) =>
            DefinitionImportStorage.Supports(lifetime.Form.Definition.Configuration, answers);

        internal bool IsCurrent(long generation, long revision, CancellationToken cancellationToken) =>
            !lifetime.Disposed && !cancellationToken.IsCancellationRequested && Generation == generation &&
            lifetime.Form.InputRevision == revision && lifetime.Form.SessionPrivacy != DefinitionSessionPrivacy.BrowserNoSecrets;

        public void Dispose() => Retire();

        internal void Retire()
        {
            Generation = checked(Generation + 1);
            DefinitionImportAssessment<DefinitionImportFacts>? previous = _comparison;
            _comparison = null;
            _autofillCode = null;
            _autofillSchema = null;
            previous?.Dispose();
            if (previous is not null) NotifyImportComparison();
        }

        private void NotifyImportComparison()
        {
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.ImportComparison));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.ImportAutofillCode));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.ImportAutofillSchema));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.CanAdoptImportComparison));
            lifetime.Mutations.Notify(() => lifetime.Form.ImportComparisonChanged?.Invoke(lifetime.Form, EventArgs.Empty));
        }
    }
}

internal static class DefinitionImportStorage
{
    internal static DefinitionImportResult CheckAutofill(PreparationDefinition definition, DefinitionEditingState editing,
        DefinitionImportResult result)
    {
        if (!result.Succeeded) return result;
        if (!Supports(definition.Configuration, result.Answers!))
            return new(Succeeded: false, null, "import-workspace-unsupported");
        if (editing.RootInput.InvalidPaths.Count > 0)
            return new(Succeeded: false, null, "answer-conflict") { Diagnostic = new(Code: "answer-conflict", FieldId: "") };
        DefinitionFieldInput? pending = editing.Fields.FirstOrDefault(field =>
            result.ProvidedFields.Contains(field.Definition.Id) && field.InputDiagnosticCode is not null);
        if (pending is null) return result;
        DefinitionDiagnostic? firstDiagnostic = pending.InputDiagnostics.FirstOrDefault();
        DefinitionPath conflictPath = firstDiagnostic is { RelativePath.Count: > 0 }
            ? DefinitionPath.FromSegments([pending.Definition.Name, .. firstDiagnostic.RelativePath])
            : DefinitionPath.FromSegments([pending.Definition.Name]);
        return DefinitionImport.Conflict(definition, conflictPath);
    }

    internal static bool Supports(DefinitionNode schema, AnswerSnapshot answers)
    {
        if (schema.Variants.Count > 0)
        {
            if (DefinitionValidator.SelectVariant(schema, System.Text.Json.JsonSerializer.SerializeToElement(answers.Values)) is not { } branch)
                return false;
            schema = branch;
        }
        return answers.Values.Keys.All(name => schema.Properties.ContainsKey(name) || schema.AdditionalProperties is not null);
    }
}
