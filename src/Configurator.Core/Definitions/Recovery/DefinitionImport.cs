namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;

public static class DefinitionImport
{
    public static DefinitionEditableProjection CaptureEditableScope(PreparationDefinition definition, string artifactId,
        AnswerSnapshot answers, CancellationToken cancellationToken = default) =>
        DefinitionEditableProjection.Capture(definition, artifactId, answers, cancellationToken);

    /// <summary>Resolves strict inverse support under the captured answers; deployment destinations require explicit context.</summary>
    public static DefinitionImportCapability GetCapability(PreparationDefinition definition, string artifactId,
        AnswerSnapshot? context = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        try
        {
            var compiled = DefinitionImportProjection.Compile(definition, artifactId, new(CancellationToken.None), context);
            return new(compiled.Projection is not null, compiled.Code);
        }
        catch (DefinitionException exception) when (exception.Code == DefinitionDiagnosticCodes.AssessmentLimit)
        {
            return new(supported: false, "inverse-limit");
        }
    }

    public static bool CanImport(PreparationDefinition definition, string artifactId, AnswerSnapshot? context = null) =>
        GetCapability(definition, artifactId, context).StrictAutofillSupported;

    /// <summary>Inspects one ordinary artifact under captured context without initializing imported values or mutating the workspace.</summary>
    public static DefinitionImportAssessment<DefinitionImportReport> Inspect(Definition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return PackInspection(definition, context, DefinitionImportInspection.Inspect(definition.Preparation, artifactId, bytes, context, cancellationToken));
    }

    /// <summary>Yields before inspection and in bounded traversal, normalization and materialization slices; completed callbacks keep execution synchronous.</summary>
    public static ValueTask<DefinitionImportAssessment<DefinitionImportReport>> InspectAsync(Definition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, Func<CancellationToken, ValueTask> cooperativeYield,
        AnswerSnapshot? context = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cooperativeYield);
        return InspectPackedAsync(definition, artifactId, bytes, context, cooperativeYield, cancellationToken);
    }

    private static async ValueTask<DefinitionImportAssessment<DefinitionImportReport>> InspectPackedAsync(Definition packed, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context, Func<CancellationToken, ValueTask>? cooperativeYield,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(packed);
        var scan = await DefinitionImportInspection.InspectAsync(packed.Preparation, artifactId, bytes, context, cooperativeYield, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
        return PackInspection(packed, context, scan);
    }

    private static DefinitionImportAssessment<DefinitionImportReport> PackInspection(Definition packed, AnswerSnapshot? context, DefinitionImportInspection.Result scan) =>
        new(new DefinitionImportReport(packed, scan.Facts()), packed.Preparation, scan.Evidence, scan.Refusal, context?.InputRevision);

    /// <summary>Reviews recoverable input without issuing a release-bound report.</summary>
    public static async ValueTask<DefinitionImportAssessment<DefinitionImportFacts>> ReviewAsync(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context, Func<CancellationToken, ValueTask>? cooperativeYield,
        CancellationToken cancellationToken)
    {
        var scan = await DefinitionImportInspection.InspectAsync(definition, artifactId, bytes, context, cooperativeYield, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
        return new(scan.Facts(), definition, scan.Evidence, scan.Refusal, context?.InputRevision);
    }

    public static DefinitionImportResult Assess(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot current, IReadOnlySet<DefinitionFieldId>? replaceableDefaults = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        var scan = DefinitionImportInspection.Inspect(definition, artifactId, bytes, current, default);
        if (scan.Evidence is null || scan.Refusal is not null) return new(Succeeded: false, null, scan.Refusal ?? scan.Code);
        return Merge(definition, scan.Evidence, current, replaceableDefaults, default);
    }

    internal static DefinitionImportResult Merge(PreparationDefinition definition, DefinitionImportEvidence evidence,
        AnswerSnapshot current, IReadOnlySet<DefinitionFieldId>? replaceableDefaults, CancellationToken cancellationToken,
        DefinitionImportWork? work = null)
    {
        bool ownsWork = work is null;
        work ??= new(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var merge = new DefinitionImportMerge(definition, evidence, current, replaceableDefaults);
        try
        {
            using var steps = merge.Steps(cancellationToken);
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case DefinitionImportMerge.Effect.Visit:
                        work.Visit();
                        break;
                    case DefinitionImportMerge.Effect.Snapshot:
                        merge.Candidate = new(checked(current.InputRevision + 1), merge.Values, current.Omitted);
                        break;
                    case DefinitionImportMerge.Effect.Validate:
                        merge.Validation = DefinitionValidationSession.Run(definition, new DefinitionEvaluationInput(merge.Candidate),
                            draft: false, cancellationToken, work: work);
                        break;
                    case DefinitionImportMerge.Effect.Compare:
                        merge.Retained = DefinitionImportRetention.RetainsMembers(supplied: step.Supplied, effective: step.Effective, work);
                        break;
                }
            }
            return merge.Result;
        }
        catch (DefinitionException exception) when (ownsWork && exception.Code == DefinitionDiagnosticCodes.AssessmentLimit)
        {
            return Failed(DefinitionDiagnosticCodes.AssessmentLimit);
        }
        catch (Exception exception) when (InvalidMergeInput(exception))
        {
            // Containment reason: Return a failed import rather than a candidate built from partially decoded values.
            return Failed(DefinitionDiagnosticCodes.InputInvalid);
        }
    }

    internal static async ValueTask<DefinitionImportResult> MergeAsync(PreparationDefinition definition, DefinitionImportEvidence evidence,
        AnswerSnapshot current, IReadOnlySet<DefinitionFieldId>? replaceableDefaults, DefinitionImportWork? work,
        Func<CancellationToken, ValueTask>? cooperativeYield, CancellationToken cancellationToken)
    {
        bool ownsWork = work is null;
        work ??= new(cancellationToken, cooperativeYield);
        cancellationToken.ThrowIfCancellationRequested();
        var merge = new DefinitionImportMerge(definition, evidence, current, replaceableDefaults);
        try
        {
            using var steps = merge.Steps(cancellationToken);
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case DefinitionImportMerge.Effect.Visit:
                        await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case DefinitionImportMerge.Effect.Snapshot:
                        merge.Candidate = work.CooperativeYield is { } yield
                            ? await AnswerSnapshot.CreateAsync(checked(current.InputRevision + 1), merge.Values, current.Omitted,
                                yield, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)
                            : new(checked(current.InputRevision + 1), merge.Values, current.Omitted);
                        break;
                    case DefinitionImportMerge.Effect.Validate:
                        merge.Validation = await DefinitionValidator.ValidateImportAsync(definition, merge.Candidate, work, cancellationToken)
                            .ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case DefinitionImportMerge.Effect.Compare:
                        merge.Retained = await DefinitionImportRetention.RetainsMembersAsync(supplied: step.Supplied, effective: step.Effective, work).ConfigureAwait(continueOnCapturedContext: false);
                        break;
                }
            }
            return merge.Result;
        }
        catch (DefinitionException exception) when (ownsWork && exception.Code == DefinitionDiagnosticCodes.AssessmentLimit)
        {
            return Failed(DefinitionDiagnosticCodes.AssessmentLimit);
        }
        catch (Exception exception) when (InvalidMergeInput(exception))
        {
            // Containment reason: Return a failed import rather than a candidate built from partially decoded values.
            return Failed(DefinitionDiagnosticCodes.InputInvalid);
        }
    }

    private static bool InvalidMergeInput(Exception exception) => exception is CompositionException or JsonException or OverflowException
        or InvalidOperationException or DefinitionException { Code: not DefinitionDiagnosticCodes.AssessmentLimit };

    internal static bool TryDotenvValue(DefinitionNode field, string text, out JsonElement value)
    {
        value = default;
        if (field.Type == DefinitionNodeType.Text)
        {
            value = JsonSerializer.SerializeToElement(text, CoreJsonContext.Default.String);
            return true;
        }
        if (field.Type == DefinitionNodeType.Boolean && text is "true" or "false")
        {
            value = JsonSerializer.SerializeToElement(text == "true", CoreJsonContext.Default.Boolean);
            return true;
        }
        if (field.Type == DefinitionNodeType.WholeNumber && long.TryParse(text, NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out long integer))
        {
            value = JsonSerializer.SerializeToElement(integer, CoreJsonContext.Default.Int64);
            return value.GetRawText() == text;
        }
        if (field.Type == DefinitionNodeType.Number && decimal.TryParse(text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number))
        {
            value = JsonSerializer.SerializeToElement(number, CoreJsonContext.Default.Decimal);
            return value.GetRawText() == text;
        }
        return false;
    }

    /// <summary>Resolves an exact answer path, stopping at the last declared schema property.</summary>
    public static DefinitionImportResult Conflict(PreparationDefinition definition, DefinitionPath path)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(path);
        return Failed(DefinitionDiagnosticCodes.AnswerConflict, DefinitionImportProjection.SchemaLocation(definition, path));
    }

    internal static DefinitionImportResult Failed(string code, DefinitionImportSchemaLocation? schema = null,
        string? diagnosticCode = null) =>
        new(Succeeded: false, null, code)
        {
            Diagnostic = schema is null ? null : new DefinitionDiagnostic(Code: diagnosticCode ?? code, FieldId: schema.FieldId.ToString()),
            Schema = schema
        };
}
