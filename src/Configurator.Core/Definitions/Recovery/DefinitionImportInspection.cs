namespace Configurator.Core.Definitions;

using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;

internal static class DefinitionImportInspection
{
    internal sealed class Result(string artifactId, string code, DefinitionImportCompatibility compatibility,
        bool completed, bool coverage, bool inventory, bool autofill, List<DefinitionImportFinding> findings,
        DefinitionImportWork work, DefinitionImportEvidence? evidence, string? refusal)
    {
        internal DefinitionImportFacts Facts() => new(artifactId: artifactId, code: code, compatibility, completed: completed, coverage: coverage, inventory: inventory,
            autofill: autofill, findings, workUnits: work.Units, inverseNodes: work.InverseNodes, validationNodes: work.ValidationNodes);
        internal string Code => code;
        internal DefinitionImportEvidence? Evidence => evidence;
        internal string? Refusal => refusal;
    }

    private enum InspectionEffect { Visit, Finding, Compare, ProbeAutofill }

    private readonly record struct InspectionStep(InspectionEffect Effect, DefinitionImportFinding? Finding = null,
        JsonElement Supplied = default, JsonElement Effective = default);

    internal static Result Inspect(PreparationDefinition definition, string artifactId, ReadOnlyMemory<byte> bytes,
        AnswerSnapshot? context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        cancellationToken.ThrowIfCancellationRequested();
        var work = new DefinitionImportWork(cancellationToken);
        var scan = new DefinitionImportFindings(definition, artifactId, work);
        try
        {
            var (projection, code) = DefinitionImportProjection.Compile(definition, artifactId, work, context);
            if (projection is null) return scan.Terminal(code, DefinitionImportCompatibility.Unsupported);
            JsonElement input = DefinitionImportInput.Parse(projection.Artifact, bytes, cancellationToken);
            DefinitionImportEvidence evidence = projection.Recover(definition, input, work, scan.Record);
            scan.Evidence = evidence;
            DefinitionValidationResult validation = DefinitionValidationSession.Run(definition, new DefinitionEvaluationInput(evidence.Answers),
                draft: false, cancellationToken, observations: evidence, work: work, diagnosticObserved: Observe);
            Settle(scan, definition, evidence, validation, work, cancellationToken);

            void Observe(DefinitionDiagnostic diagnostic)
            {
                if (scan.Describe(diagnostic) is { } finding)
                    scan.Record(finding.At(evidence.Source(finding.Root, finding.Segments, work)));
            }
        }
        catch (DefinitionException exception) when (exception.Code == DefinitionDiagnosticCodes.AssessmentLimit) { scan.Exhaust(); }
        catch (Exception exception) when (InvalidInspectionInput(exception))
        {
            // Containment reason: Reject malformed input without disclosing partial findings.
            return scan.Terminal("input-invalid", DefinitionImportCompatibility.InvalidInput);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return scan.Complete();
    }

    private static void Settle(DefinitionImportFindings scan, PreparationDefinition definition, DefinitionImportEvidence evidence,
        DefinitionValidationResult validation, DefinitionImportWork work, CancellationToken cancellationToken)
    {
        using var steps = SettleInspection(scan, definition, evidence, validation);
        while (steps.MoveNext())
        {
            var step = steps.Current;
            switch (step.Effect)
            {
                case InspectionEffect.Visit: work.Visit(); break;
                case InspectionEffect.Finding: scan.Record(step.Finding!); break;
                case InspectionEffect.Compare: scan.Retained = DefinitionImportRetention.RetainsMembers(supplied: step.Supplied, effective: step.Effective, work); break;
                case InspectionEffect.ProbeAutofill:
                    scan.Autofill = DefinitionImport.Merge(definition, evidence, EmptyImportAnswers(), null, cancellationToken, work).Succeeded;
                    break;
            }
        }
    }

    internal static async ValueTask<Result> InspectAsync(PreparationDefinition definition, string artifactId,
        ReadOnlyMemory<byte> bytes, AnswerSnapshot? context,
        Func<CancellationToken, ValueTask>? cooperativeYield, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        cancellationToken.ThrowIfCancellationRequested();
        if (cooperativeYield is not null)
        {
            await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        var work = new DefinitionImportWork(cancellationToken, cooperativeYield);
        var scan = new DefinitionImportFindings(definition, artifactId, work);
        try
        {
            var (projection, code) = await DefinitionImportProjection.CompileAsync(definition, artifactId, work, context)
                .ConfigureAwait(continueOnCapturedContext: false);
            if (projection is null)
                return scan.Terminal(code, DefinitionImportCompatibility.Unsupported);
            JsonElement input = await DefinitionImportInput.ParseAsync(projection!.Artifact, bytes, work, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            DefinitionImportEvidence recovered = await projection.RecoverAsync(definition, input, work, scan.RecordAsync).ConfigureAwait(continueOnCapturedContext: false);
            scan.Evidence = recovered;
            DefinitionValidationResult validation = await DefinitionValidator.ValidateSuppliedAsync(definition, recovered, work,
                diagnostic => RecordDiagnostic(recovered, diagnostic), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            await SettleAsync(scan, definition, recovered, validation, work, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (DefinitionException exception) when (exception.Code == DefinitionDiagnosticCodes.AssessmentLimit)
        {
            scan.Exhaust();
        }
        catch (Exception exception) when (InvalidInspectionInput(exception))
        {
            // Containment reason: Reject an unreadable or malformed assessment input without returning partial compatibility findings.
            return scan.Terminal("input-invalid", DefinitionImportCompatibility.InvalidInput);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return scan.Complete();

        async ValueTask RecordDiagnostic(DefinitionImportEvidence observed, DefinitionDiagnostic diagnostic)
        {
            if (scan.Describe(diagnostic) is { } finding)
                await scan.RecordAsync(finding.At(await observed.SourceAsync(finding.Root, finding.Segments, work)
                    .ConfigureAwait(continueOnCapturedContext: false))).ConfigureAwait(continueOnCapturedContext: false);
        }
    }

    private static async ValueTask SettleAsync(DefinitionImportFindings scan, PreparationDefinition definition,
        DefinitionImportEvidence recovered, DefinitionValidationResult validation, DefinitionImportWork work,
        CancellationToken cancellationToken)
    {
        using var steps = SettleInspection(scan, definition, recovered, validation);
        while (steps.MoveNext())
        {
            var step = steps.Current;
            switch (step.Effect)
            {
                case InspectionEffect.Visit:
                    await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case InspectionEffect.Finding:
                    await scan.RecordAsync(step.Finding!).ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case InspectionEffect.Compare:
                    scan.Retained = await DefinitionImportRetention.RetainsMembersAsync(supplied: step.Supplied, effective: step.Effective, work).ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case InspectionEffect.ProbeAutofill:
                    scan.Autofill = (await DefinitionImport.MergeAsync(definition, recovered, EmptyImportAnswers(), null, work, null, cancellationToken)
                        .ConfigureAwait(continueOnCapturedContext: false)).Succeeded;
                    break;
            }
        }
    }

    private static bool InvalidInspectionInput(Exception exception) => exception is CompositionException or JsonException
        or DefinitionException or OverflowException or InvalidOperationException or DecoderFallbackException;

    private static AnswerSnapshot EmptyImportAnswers() => new(0, new Dictionary<string, JsonElement>());

    private static IEnumerator<InspectionStep> SettleInspection(DefinitionImportFindings scan, PreparationDefinition definition,
        DefinitionImportEvidence evidence, DefinitionValidationResult validation)
    {
        foreach (var step in UnresolvedFindings(scan, definition, evidence, validation)) yield return step;
        foreach (DefinitionPath path in evidence.Assignments)
        {
            yield return new(InspectionEffect.Visit);
            if (!evidence.TryValue(path, out JsonElement supplied)) continue;
            if (validation.TryGetEffectiveValue(path, out JsonElement effective))
            {
                yield return new(InspectionEffect.Compare, Supplied: supplied, Effective: effective);
                if (scan.Retained) continue;
            }
            // Unresolved activity cannot silently discard represented input.
            scan.Coverage = false;
            yield return new(InspectionEffect.Finding, Finding: new(DefinitionImportFindingKind.Unassessed, "mapping-unresolved",
                evidence.Source(path), DefinitionImportProjection.SchemaLocation(definition, path)));
        }
        scan.Refusal = AutofillRefusal(scan);
        if (scan.Refusal is null) yield return new(InspectionEffect.ProbeAutofill);
    }

    private static string? AutofillRefusal(DefinitionImportFindings scan) =>
        scan.Findings.Any(item => item.Code == "alias-conflict") ? "alias-conflict"
            : scan.Findings.Any(item => item.Kind == DefinitionImportFindingKind.StructuralOutputChange ||
                item.Code == "input-unrecognized") ? "inverse-unsupported" : null;

    private static IEnumerable<InspectionStep> UnresolvedFindings(DefinitionImportFindings scan, PreparationDefinition definition,
        DefinitionImportEvidence evidence, DefinitionValidationResult validation)
    {
        foreach (string name in validation.UnresolvedFields)
        {
            yield return new(InspectionEffect.Visit);
            FieldDefinition? field = definition.Fields.FirstOrDefault(item => item.Name == name);
            if (field is null || scan.Findings.Any(item => item.Kind == DefinitionImportFindingKind.Unassessed && item.Schema?.FieldId == field.Id)) continue;
            scan.Coverage = false;
            yield return new(InspectionEffect.Finding, Finding: new(DefinitionImportFindingKind.Unassessed, "condition-unobserved",
                evidence.Source(DefinitionPath.FromSegments([name])), new(field.Id, [])));
        }
    }
}
