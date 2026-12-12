namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;

using static Configurator.Core.Definitions.DefinitionLocalValueRules;
using static Configurator.Core.Definitions.DefinitionValidationElements;
using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationObservedValues(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates)
{
    internal enum Effect { Visit, ValidateNode, Emit, ObserveOnly, Materialize, CheckValue, FindDuplicate, MappingDependencies, MappingPredicate, MappingGuard }

    internal readonly record struct Step
    {
        internal required Effect Kind { get; init; }
        internal DefinitionDiagnostic? Diagnostic { get; init; }
        internal JsonNode? Node { get; init; }
        internal DefinitionNode? Schema { get; init; }
        internal JsonElement Element { get; init; }
        internal bool Complete { get; init; }

        internal static Step Emit(DefinitionDiagnostic diagnostic) => new() { Kind = Effect.Emit, Diagnostic = diagnostic };
    }

    internal sealed class Resolution
    {
        internal (bool Present, JsonNode? Value, bool Valid) Result { get; set; }
        internal JsonElement Element { get; set; }
        internal bool Valid { get; set; }
        internal int Duplicate { get; set; }
        internal IEnumerable<string> Dependencies { get; set; } = [];
        internal bool? Verdict { get; set; }
        internal DefinitionValidationObservedMapping.Context? MappingContext { get; set; }
        internal string? Member { get; set; }
        internal IReadOnlySet<string>? Unknown { get; set; }
    }

    internal (bool Present, JsonNode? Value, bool Valid) Resolve(DefinitionNode schema, JsonNode? value,
        bool present, string[] location, string fieldId, string[] safePath, bool active, bool required,
        FieldSensitivity inherited, DefinitionLocationSegment[]? correction = null)
    {
        var resolution = new Resolution();
        using var steps = ResolveSteps(resolution, schema, value, present, location, fieldId, safePath, active: active, @required: required, inherited,
            row: null, rowUnknown: null, correction, null);
        while (steps.MoveNext()) Settle(steps.Current, resolution);
        return resolution.Result;
    }

    private void Settle(Step step, Resolution resolution)
    {
        switch (step.Kind)
        {
            case Effect.Visit:
                state.Work!.Visit();
                break;
            case Effect.ValidateNode:
                state.Work!.Validation();
                break;
            case Effect.Emit:
                state.Emit(step.Diagnostic!);
                break;
            case Effect.ObserveOnly:
                state.SynchronousObserver?.Invoke(step.Diagnostic!);
                break;
            case Effect.Materialize:
                resolution.Element = Element(step.Node, state.Work);
                break;
            case Effect.CheckValue:
                resolution.Valid = LocalValueValid(step.Schema!, step.Element, step.Complete, state.Work);
                break;
            case Effect.FindDuplicate:
                resolution.Duplicate = DuplicateIndex(step.Schema!, step.Element, state.Work);
                break;
            default:
                SettleMapping(step, resolution);
                break;
        }
    }

    private void SettleMapping(Step step, Resolution resolution)
    {
        switch (step.Kind)
        {
            case Effect.MappingDependencies:
                var context = resolution.MappingContext!;
                string member = resolution.Member!;
                resolution.Dependencies = context.Row is null
                    ? SiblingDependencies(SchemaReferencePaths(step.Schema!, state.Work), context.Location, member, context.Schema)
                    : SchemaReferences(step.Schema!, "item", state.Work)
                        .Where(dependency => context.Schema.Properties.ContainsKey(dependency) && dependency != member);
                break;
            case Effect.MappingPredicate:
                var predicateContext = resolution.MappingContext!;
                resolution.Verdict = predicates.Evaluate(step.Element, resolution.Unknown!,
                    predicateContext.Row is { } rowValue ? Element(rowValue, state.Work) : null,
                    predicateContext.RowUnknown, predicateContext.RowLocation);
                break;
            case Effect.MappingGuard:
                resolution.Verdict = DefinitionValidationGuards.EvaluateGuard(step.Element, (JsonObject)step.Node!, resolution.Unknown!,
                    resolution.MappingContext!.ObservedPath, state.InvalidLocations, state.Observations, state.Work);
                break;
        }
    }

    internal async ValueTask<(bool Present, JsonNode? Value, bool Valid)> ResolveAsync(DefinitionNode schema,
        JsonNode? value, bool present, string[] location, string fieldId,
        string[] safePath, bool active, bool required, FieldSensitivity inherited,
        JsonObject? row = null, HashSet<string>? rowUnknown = null,
        DefinitionLocationSegment[]? correction = null, DefinitionPath? rowLocation = null)
    {
        var resolution = new Resolution();
        using var steps = ResolveSteps(resolution, schema, value, present, location, fieldId, safePath, active: active, @required: required, inherited,
            row, rowUnknown, correction, rowLocation);
        while (steps.MoveNext())
            await SettleAsync(steps.Current, resolution).ConfigureAwait(continueOnCapturedContext: false);
        return resolution.Result;
    }

    private async ValueTask SettleAsync(Step step, Resolution resolution)
    {
        switch (step.Kind)
        {
            case Effect.Visit:
                await state.Work!.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
                break;
            case Effect.ValidateNode:
                await state.Work!.ValidationAsync().ConfigureAwait(continueOnCapturedContext: false);
                break;
            case Effect.Emit:
                await state.EmitAsync(step.Diagnostic!).ConfigureAwait(continueOnCapturedContext: false);
                break;
            case Effect.ObserveOnly:
                if (state.DiagnosticObserved is { } observe)
                    await observe(step.Diagnostic!).ConfigureAwait(continueOnCapturedContext: false);
                break;
            case Effect.Materialize:
                resolution.Element = await ElementAsync(step.Node, state.Work).ConfigureAwait(continueOnCapturedContext: false);
                break;
            case Effect.CheckValue:
                resolution.Valid = await LocalValueValidAsync(step.Schema!, step.Element, step.Complete, state.Work)
                    .ConfigureAwait(continueOnCapturedContext: false);
                break;
            case Effect.FindDuplicate:
                resolution.Duplicate = await DuplicateIndexAsync(step.Schema!, step.Element, state.Work)
                    .ConfigureAwait(continueOnCapturedContext: false);
                break;
            default:
                await SettleMappingAsync(step, resolution).ConfigureAwait(continueOnCapturedContext: false);
                break;
        }
    }

    private async ValueTask SettleMappingAsync(Step step, Resolution resolution)
    {
        switch (step.Kind)
        {
            case Effect.MappingDependencies:
                var context = resolution.MappingContext!;
                string member = resolution.Member!;
                resolution.Dependencies = context.Row is null
                    ? SiblingDependencies(await DefinitionValidationReferences.SchemaReferencePathsAsync(step.Schema!, state.Work).ConfigureAwait(continueOnCapturedContext: false),
                        context.Location, member, context.Schema)
                    : (await DefinitionValidationReferences.SchemaReferencesAsync(step.Schema!, "item", state.Work).ConfigureAwait(continueOnCapturedContext: false))
                        .Where(dependency => context.Schema.Properties.ContainsKey(dependency) && dependency != member);
                break;
            case Effect.MappingPredicate:
                var predicateContext = resolution.MappingContext!;
                resolution.Verdict = await predicates.EvaluateAsync(step.Element, resolution.Unknown!,
                    predicateContext.Row is { } rowValue
                        ? await ElementAsync(rowValue, state.Work).ConfigureAwait(continueOnCapturedContext: false) : null,
                    predicateContext.RowUnknown, predicateContext.RowLocation).ConfigureAwait(continueOnCapturedContext: false);
                break;
            case Effect.MappingGuard:
                resolution.Verdict = await DefinitionValidationGuards.EvaluateGuardAsync(step.Element, (JsonObject)step.Node!, resolution.Unknown!,
                    state.Observations, state.Work, resolution.MappingContext!.ObservedPath, state.InvalidLocations)
                    .ConfigureAwait(continueOnCapturedContext: false);
                break;
        }
    }

    internal IEnumerator<Step> ResolveSteps(Resolution resolution, DefinitionNode schema,
        JsonNode? value, bool present, string[] location, string fieldId,
        string[] safePath, bool active, bool required, FieldSensitivity inherited,
        JsonObject? row, HashSet<string>? rowUnknown, DefinitionLocationSegment[]? correction, DefinitionPath? rowLocation) =>
        new DefinitionObservedNode(state, constraints, predicates, this, resolution, schema, value, present,
            location, fieldId, safePath, active: active, @required: required, inherited, row, rowUnknown, correction ?? [], rowLocation).Steps();
}
