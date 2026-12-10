namespace Configurator.Presentation;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Core.Definitions;

/// <summary>Detached operation facts never grant access to recovered private values.</summary>
public sealed record DefinitionImportComparisonResult(bool Succeeded, string Code, DefinitionImportFacts? Report = null);

public sealed record DefinitionImportSchemaExplanation(
    string FieldId, string Title, string? Help, IReadOnlyList<string> Path);

public sealed partial class DefinitionFormModel
{
    private DefinitionImportAssessment<DefinitionImportFacts>? _importComparison;
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
    internal long[] ReadImportOwnershipProbeState()
    {
        lock (_gate) return [_importGeneration, _importComparison is null ? 0 : 1, _disposed ? 1 : 0];
    }
#endif
    private long _importGeneration;
    private long _importComparisonRevision;
    private string? _importAutofillCode;
    private DefinitionImportSchemaLocation? _importAutofillSchema;

    public event EventHandler? ImportComparisonChanged;

    public DefinitionImportFacts? ImportComparison
    {
        get { lock (_gate) return _importComparison?.Report; }
    }

    public string? ImportAutofillCode
    {
        get { lock (_gate) return _importAutofillCode; }
    }

    public DefinitionImportSchemaLocation? ImportAutofillSchema
    {
        get { lock (_gate) return _importAutofillSchema; }
    }

    public bool CanAdoptImportComparison
    {
        get { lock (_gate) return _importComparison is not null && _importAutofillCode == "import-ready"; }
    }

    /// <summary>Inspects one local file without committing drafts, changing answers or retiring prepared output.</summary>
    public async Task<DefinitionImportComparisonResult> CompareAsync(string artifactId,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>>> read,
        Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        long revision;
        long generation;
        using (BeginMutation())
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            RetireImportComparison();
            if (SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                return new(Succeeded: false, "import-secret-consent-required");
            revision = InputRevision;
            generation = _importGeneration;
        }
        ReadOnlyMemory<byte> bytes = default;
        DefinitionImportAssessment<DefinitionImportFacts>? assessment = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            bytes = await read(cancellationToken);
            lock (_gate)
                if (!ImportIsCurrent(generation: generation, revision: revision, cancellationToken))
                    return new(Succeeded: false, "import-stale");
            AnswerSnapshot snapshot;
            HashSet<string> defaults;
            lock (_gate)
            {
                if (!ImportIsCurrent(generation: generation, revision: revision, cancellationToken))
                    return new(Succeeded: false, "import-stale");
                snapshot = Snapshot();
                defaults = ReplaceableImportDefaults();
            }
            assessment = await DefinitionImport.ReviewAsync(Definition, artifactId, bytes, snapshot,
                cooperativeYield is null ? null : YieldCurrent, cancellationToken);
            DefinitionImportResult? autofill = assessment.Report.ExecutionCompleted
                ? cooperativeYield is null
                    ? assessment.AssessAutofill(snapshot, defaults, cancellationToken)
                    : await assessment.AssessAutofillAsync(snapshot, defaults, YieldCurrent, cancellationToken)
                : null;
            using (BeginMutation())
            {
                if (!ImportIsCurrent(generation: generation, revision: revision, cancellationToken))
                    return new(Succeeded: false, "import-stale");
                DefinitionImportFacts report = assessment.Report;
                if (!report.ExecutionCompleted)
                    return new(Succeeded: false, report.Code, report);
                DefinitionImportResult checkedAutofill = CheckAutofillStorage(autofill!);
                _importAutofillCode = checkedAutofill.Code;
                _importAutofillSchema = checkedAutofill.Succeeded ? null : checkedAutofill.Schema;
                _importComparisonRevision = revision;
                _importComparison = assessment;
                assessment = null;
                NotifyImportComparison();
                return new(Succeeded: true, report.Code, report);
            }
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
            assessment?.Dispose();
            if (MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> storage))
                CryptographicOperations.ZeroMemory(storage.AsSpan());
        }

        async ValueTask YieldCurrent(CancellationToken token)
        {
            await cooperativeYield!(token);
            lock (_gate)
                if (!ImportIsCurrent(generation: generation, revision: revision, token)) throw new OperationCanceledException();
        }
    }

    /// <summary>Invalidates pending inspection and releases the single retained private proposal.</summary>
    public void ClearImportComparison()
    {
        using (BeginMutation()) RetireImportComparison();
    }

    public DefinitionImportResult AdoptImportComparison()
    {
        using (BeginMutation(PresentationStrings.Get(key: "UndoActionImport", locale: Locale)))
        {
            if (_disposed || _importComparison is null || _importComparisonRevision != InputRevision)
                return new(Succeeded: false, null, "import-stale");
            if (SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                return new(Succeeded: false, null, "import-secret-consent-required");
            DefinitionImportResult result = AssessCurrentAutofill(_importComparison);
            if (!result.Succeeded)
            {
                _importAutofillCode = result.Code;
                _importAutofillSchema = result.Schema;
                NotifyImportComparison();
                return result;
            }
            return AdoptImportedResult(result, revision: _importComparisonRevision, generation: _importGeneration, CancellationToken.None);
        }
    }

    /// <summary>Reassesses outside the mutation gate, then adopts only the still-current proposal.</summary>
    public async Task<DefinitionImportResult> AdoptImportComparisonAsync(
        Func<CancellationToken, ValueTask> cooperativeYield, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cooperativeYield);
        DefinitionImportAssessment<DefinitionImportFacts> assessment;
        AnswerSnapshot snapshot;
        HashSet<string> defaults;
        long revision;
        long generation;
        using (BeginMutation())
        {
            if (_disposed || _importComparison is null || _importComparisonRevision != InputRevision)
                return new(Succeeded: false, null, "import-stale");
            if (SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                return new(Succeeded: false, null, "import-secret-consent-required");
            assessment = _importComparison;
            revision = InputRevision;
            generation = _importGeneration;
            snapshot = Snapshot();
            defaults = ReplaceableImportDefaults();
        }
        DefinitionImportResult result;
        try
        {
            result = await assessment.AssessAutofillAsync(snapshot, defaults, YieldCurrent, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return new(Succeeded: false, null, cancellationToken.IsCancellationRequested ? "import-cancelled" : "import-stale");
        }
        using (BeginMutation(PresentationStrings.Get(key: "UndoActionImport", locale: Locale)))
        {
            if (!ImportIsCurrent(generation: generation, revision: revision, cancellationToken) ||
                !ReferenceEquals(objA: assessment, objB: _importComparison))
                return new(Succeeded: false, null, "import-stale");
            result = CheckAutofillStorage(result);
            if (!result.Succeeded)
            {
                _importAutofillCode = result.Code;
                _importAutofillSchema = result.Schema;
                NotifyImportComparison();
                return result;
            }
            return AdoptImportedResult(result, revision: revision, generation: generation, cancellationToken);
        }

        async ValueTask YieldCurrent(CancellationToken token)
        {
            await cooperativeYield(token);
            lock (_gate)
                if (!ImportIsCurrent(generation: generation, revision: revision, token) ||
                    !ReferenceEquals(objA: assessment, objB: _importComparison)) throw new OperationCanceledException();
        }
    }

    /// <summary>Returns declared schema guidance only; imported ordinals never resolve current workspace entities.</summary>
    public DefinitionImportSchemaExplanation? ExplainImportFinding(DefinitionImportFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        lock (_gate)
        {
            if (_disposed || _importComparison is null ||
                !_importComparison.Report.Findings.Any(current => ReferenceEquals(objA: current, objB: finding)) ||
                finding.Schema is not { } location) return null;
            return ExplainImportSchemaCore(location);
        }
    }

    /// <summary>Projects a Core schema-safe import location into declared localized metadata, stopping strictly before dynamic map entries.</summary>
    public DefinitionImportSchemaExplanation? ExplainImportSchema(DefinitionImportSchemaLocation? location)
    {
        if (location is null) return null;
        lock (_gate)
        {
            return _disposed ? null : ExplainImportSchemaCore(location);
        }
    }

    private DefinitionImportSchemaExplanation? ExplainImportSchemaCore(DefinitionImportSchemaLocation location)
    {
        FieldDefinition? field = Definition.Fields.FirstOrDefault(item => item.Id == location.FieldId);
        if (field is null) return null;
        DefinitionNode schema = field.Node;
        var path = new List<string> { field.Id };
        foreach (string name in location.RelativePath)
        {
            if (schema.Type != DefinitionNodeType.Mapping || !schema.Properties.TryGetValue(name, out DefinitionNode? child))
                break;
            path.Add(name);
            schema = child;
        }
        return new(FieldId: field.Id, Title: field.Title, Help: field.Help, path.AsReadOnly());
    }

    private DefinitionImportResult AssessCurrentAutofill(DefinitionImportAssessment<DefinitionImportFacts> assessment)
    {
        DefinitionImportResult result = assessment.AssessAutofill(Snapshot(), ReplaceableImportDefaults());
        return CheckAutofillStorage(result);
    }

    private DefinitionImportResult CheckAutofillStorage(DefinitionImportResult result)
    {
        if (!result.Succeeded) return result;
        if (!HasImportStorage(result.Answers!))
            return new(Succeeded: false, null, "import-workspace-unsupported");
        if (_editing.RootInput.InvalidPaths.Count > 0)
            return new(Succeeded: false, null, "answer-conflict") { Diagnostic = new(Code: "answer-conflict", FieldId: "") };
        DefinitionFieldInput? pending = Fields.FirstOrDefault(field =>
            result.ProvidedFields.Contains(field.Definition.Id) && field.InputDiagnosticCode is not null);
        if (pending is null) return result;
        DefinitionDiagnostic? firstDiagnostic = pending.InputDiagnostics.FirstOrDefault();
        DefinitionPath conflictPath = firstDiagnostic is { RelativePath.Count: > 0 }
            ? DefinitionPath.FromSegments([pending.Definition.Name, .. firstDiagnostic.RelativePath])
            : DefinitionPath.FromSegments([pending.Definition.Name]);
        return DefinitionImport.Conflict(Definition, conflictPath, InputRevision);
    }

    private HashSet<string> ReplaceableImportDefaults() =>
        Fields.Where(field => field.IsPristineDefault &&
            !Omitted.Any(path => path.Segments[0] == field.Definition.Name))
            .Select(field => field.Definition.Id).ToHashSet(StringComparer.Ordinal);

    private bool HasImportStorage(AnswerSnapshot answers)
    {
        DefinitionNode schema = Definition.Configuration;
        if (schema.Variants.Count > 0)
        {
            if (DefinitionValidator.SelectVariant(schema, System.Text.Json.JsonSerializer.SerializeToElement(answers.Values)) is not { } branch)
                return false;
            schema = branch;
        }
        return answers.Values.Keys.All(name => schema.Properties.ContainsKey(name) || schema.AdditionalProperties is not null);
    }

    private bool ImportIsCurrent(long generation, long revision, CancellationToken cancellationToken) =>
        !_disposed && !cancellationToken.IsCancellationRequested && _importGeneration == generation &&
        InputRevision == revision && SessionPrivacy != DefinitionSessionPrivacy.BrowserNoSecrets;

    private void RetireImportComparison()
    {
        _importGeneration = checked(_importGeneration + 1);
        DefinitionImportAssessment<DefinitionImportFacts>? previous = _importComparison;
        _importComparison = null;
        _importAutofillCode = null;
        _importAutofillSchema = null;
        previous?.Dispose();
        if (previous is not null) NotifyImportComparison();
    }

    private void NotifyImportComparison()
    {
        OnPropertyChanged(nameof(ImportComparison));
        OnPropertyChanged(nameof(ImportAutofillCode));
        OnPropertyChanged(nameof(ImportAutofillSchema));
        OnPropertyChanged(nameof(CanAdoptImportComparison));
        Notify(() => ImportComparisonChanged?.Invoke(this, EventArgs.Empty));
    }
}
