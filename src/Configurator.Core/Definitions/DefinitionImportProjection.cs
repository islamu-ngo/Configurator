namespace Configurator.Core.Definitions;

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;

/// <summary>Compiles presence-preserving assignments with bounded scalar-alias agreement.</summary>
internal sealed class DefinitionImportProjection
{
    private sealed record Instruction
    {
        internal required JsonElement Projection { get; init; }
        internal required DefinitionPath? Path { get; init; }
        internal required DefinitionNode? Schema { get; init; }
        internal required ReadOnlyCollection<(string Name, Instruction Child)> Children { get; init; }
        internal required bool AlwaysEmitted { get; init; }
        internal required bool IsAlias { get; init; }
    }

    private sealed class AssignmentScope
    {
        internal bool Assigned { get; set; }
        internal Dictionary<string, AssignmentScope> Children { get; } = new(StringComparer.Ordinal);
        internal bool HasAssignments => Assigned || Children.Count > 0;
    }

    private sealed class InstructionResolution
    {
        internal Instruction? Value { get; set; }
    }

    private sealed record GuardEvaluation(JsonElement Condition)
    {
        internal bool? Active { get; set; }
    }

    private readonly Instruction _root;
    private readonly IReadOnlyDictionary<DefinitionPath, JsonElement> _context;
    internal ArtifactDefinition Artifact { get; }

    private DefinitionImportProjection(ArtifactDefinition artifact, Instruction root,
        IReadOnlyDictionary<DefinitionPath, JsonElement> context)
    {
        Artifact = artifact;
        _root = root;
        _context = new ReadOnlyDictionary<DefinitionPath, JsonElement>(
            context.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()));
    }

    private enum CompileEffect { Charge, ValidateContext, Predicate }

    private readonly record struct CompileStep(CompileEffect Effect, JsonElement Condition = default);

    private sealed class Compilation
    {
        internal (DefinitionImportProjection? Projection, string Code) Result { get; set; } = (null, "import-unsupported");
        internal DefinitionValidationResult? Context { get; set; }
        internal HashSet<string>? Unknown { get; private set; }
        internal bool? Verdict { get; set; }

        internal void SetContext(DefinitionValidationResult result)
        {
            Context = result;
            Unknown = result.UndecidedRoots
                .Concat(result.Fields.Where(field => field.HasError).Select(field => field.Definition.Name))
                .ToHashSet(StringComparer.Ordinal);
        }
    }

    internal static (DefinitionImportProjection? Projection, string Code) Compile(
        PreparationDefinition definition, string artifactId, DefinitionImportWork work, AnswerSnapshot? context = null)
    {
        var compilation = new Compilation();
        try
        {
            using var steps = CompileProjection(compilation, definition, artifactId, context);
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case CompileEffect.Charge:
                        work.Inverse();
                        break;
                    case CompileEffect.ValidateContext:
                        compilation.SetContext(DefinitionValidationSession.Run(definition, new DefinitionEvaluationInput(context!),
                            draft: false, work.CancellationToken, work: work));
                        break;
                    case CompileEffect.Predicate:
                        var resolved = compilation.Context!;
                        compilation.Verdict = DefinitionValidator.EvaluateCondition(step.Condition, resolved.Values, compilation.Unknown,
                            deferredLocations: resolved.DeferredLocations, work: work, unresolvedLocations: resolved.UndecidedLocations);
                        break;
                }
            }
        }
        catch (DefinitionException exception) when (exception.Code == "path-limit") { }
        return compilation.Result;
    }

    internal static async ValueTask<(DefinitionImportProjection? Projection, string Code)> CompileAsync(
        PreparationDefinition definition, string artifactId, DefinitionImportWork work, AnswerSnapshot? context = null)
    {
        var compilation = new Compilation();
        try
        {
            using var steps = CompileProjection(compilation, definition, artifactId, context);
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case CompileEffect.Charge:
                        await work.InverseAsync().ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case CompileEffect.ValidateContext:
                        compilation.SetContext(await DefinitionValidator.ValidateImportAsync(definition, context!, work, work.CancellationToken)
                            .ConfigureAwait(continueOnCapturedContext: false));
                        break;
                    case CompileEffect.Predicate:
                        var resolved = compilation.Context!;
                        compilation.Verdict = await DefinitionValidator.EvaluateConditionAsync(step.Condition, resolved.Values, compilation.Unknown,
                            deferredLocations: resolved.DeferredLocations, work: work, unresolvedLocations: resolved.UndecidedLocations)
                            .ConfigureAwait(continueOnCapturedContext: false);
                        break;
                }
            }
        }
        catch (DefinitionException exception) when (exception.Code == "path-limit") { }
        return compilation.Result;
    }

    private static IEnumerator<CompileStep> CompileProjection(Compilation compilation, PreparationDefinition definition,
        string artifactId, AnswerSnapshot? context)
    {
        ArtifactDefinition? artifact = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId);
        if (artifact is null || artifact.Format is not (DefinitionArtifactFormat.Json or DefinitionArtifactFormat.Yaml or DefinitionArtifactFormat.Dotenv)) yield break;
        compilation.Result = (null, "inverse-unsupported");
        if (artifact.HasExpressions) yield break;
        bool ambiguous = false;
        var contextValues = new Dictionary<DefinitionPath, JsonElement>();
        var assignments = new AssignmentScope();
        var scalarAssignments = new Dictionary<DefinitionPath, (DefinitionPath Parent, JsonElement? Condition)>();
        bool scopedArtifact = definition.Deployment?.Recipes.SelectMany(recipe => recipe.Scopes)
            .Any(scope => scope.ArtifactIds.Contains(artifactId, StringComparer.Ordinal)) == true;
        if (definition.Deployment is { } deployment)
        {
            if (scopedArtifact)
            {
                if (context is null)
                {
                    compilation.Result = (null, "context-required");
                    yield break;
                }
                yield return new(CompileEffect.ValidateContext);
                if (!ContextValid())
                {
                    compilation.Result = (null, "context-invalid");
                    yield break;
                }
            }
            if (compilation.Context?.ConfigurationContext is { } selected)
            {
                if (!selected.IsReady)
                {
                    compilation.Result = (null, "context-unresolved");
                    yield break;
                }
                if (!selected.EligibleArtifactIds.Contains(artifactId, StringComparer.Ordinal))
                {
                    compilation.Result = (null, "context-artifact-ineligible");
                    yield break;
                }
                if (deployment.When is { } deploymentCondition)
                {
                    using var guard = EvaluateGuardSteps(deploymentCondition);
                    while (guard.MoveNext()) yield return guard.Current;
                    if (compilation.Verdict != true)
                    {
                        compilation.Result = (null, "context-unresolved");
                        yield break;
                    }
                }
                using var capture = CaptureControls();
                while (capture.MoveNext()) yield return capture.Current;
                if (compilation.Verdict != true)
                {
                    compilation.Result = (null, "context-unresolved");
                    yield break;
                }

                IEnumerator<CompileStep> CaptureControls()
                {
                    using (var recipe = CaptureContextSteps(DefinitionPath.Parse(deployment.RecipePointer)))
                        while (recipe.MoveNext()) yield return recipe.Current;
                    if (compilation.Verdict != true) yield break;
                    using var scope = CaptureContextSteps(DefinitionPath.Parse(deployment.ScopePointer));
                    while (scope.MoveNext()) yield return scope.Current;
                }
            }
            else if (scopedArtifact && context is not null)
            {
                compilation.Result = (null, "context-artifact-ineligible");
                yield break;
            }
        }
        JsonElement projection = artifact.Projection;
        if (artifact.Format == DefinitionArtifactFormat.Dotenv && projection.GetProperty("op").GetString() != "object") yield break;
        if (projection.TryGetProperty("when", out JsonElement condition))
        {
            bool inferSelector = !scopedArtifact && condition.GetProperty("op").GetString() == "equals";
            if (!inferSelector)
            {
                using var guard = EvaluateGuardSteps(condition);
                while (guard.MoveNext()) yield return guard.Current;
                if (compilation.Verdict != true)
                {
                    compilation.Result = (null, "context-unresolved");
                    yield break;
                }
            }
            else
            {
                if (condition.GetProperty("reference").GetProperty("scope").GetString() != "root") yield break;
                DefinitionPath selector = DefinitionPath.Parse(condition.GetProperty("reference").GetProperty("path").GetString()!);
                if (selector.Segments.Count != 1) yield break;
                DefinitionNode? selected = SourceNode(definition.Configuration, selector, out _, out bool publicPath);
                JsonElement selectorValue = condition.GetProperty("value");
                if (selected is null || !publicPath || selected.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence ||
                    selected.Keywords.TryGetProperty("x-configurator", out var metadata) && metadata.TryGetProperty("applicableWhen", out _) ||
                    !DefinitionValidator.ValueValid(selected, selectorValue)) yield break;
                if (!Reserve(selector))
                {
                    compilation.Result = (null, "inverse-ambiguous");
                    yield break;
                }
                contextValues.Add(selector, selectorValue);
            }
        }
        var resolution = new InstructionResolution();
        using (var steps = CompileSteps(resolution, projection, definition.Configuration, item: false, assignments,
            DefinitionPath.Parse(""), guardResolved: true))
            while (steps.MoveNext())
            {
                if (steps.Current is { } guard)
                {
                    using var evaluation = EvaluateGuardSteps(guard.Condition);
                    while (evaluation.MoveNext()) yield return evaluation.Current;
                    guard.Active = compilation.Verdict;
                }
                else yield return new(CompileEffect.Charge);
            }
        if (ambiguous) compilation.Result = (null, "inverse-ambiguous");
        if (resolution.Value is not { } root) yield break;
        // The existing YAML codec admits object documents, not scalar/sequence documents.
        if (artifact.Format == DefinitionArtifactFormat.Yaml && projection.GetProperty("op").GetString() is not ("object" or "copy")) yield break;
        compilation.Result = (new(artifact, root, contextValues), "inverse-supported");

        // A null step charges the inverse budget before traversal resumes; a guard step supplies its decision before the child is visited.
        IEnumerator<GuardEvaluation?> CompileSteps(InstructionResolution resolution, JsonElement projection, DefinitionNode scope, bool item,
            AssignmentScope assigned, DefinitionPath target, bool guardResolved = false, bool objectMember = false)
        {
            resolution.Value = null;
            yield return null;
            if (!guardResolved && projection.TryGetProperty("when", out _)) yield break;
            string op = projection.GetProperty("op").GetString()!;
            var children = new List<(string, Instruction)>();
            DefinitionPath? path = null;
            DefinitionNode? schema = null;
            bool emitted = true;
            bool isAlias = false;
            if (op is "copy" or "repeat")
            {
                JsonElement reference = projection.GetProperty("reference");
                if (reference.GetProperty("scope").GetString() != (item ? "item" : "root")) yield break;
                path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
                schema = SourceNode(scope, path, out emitted, out _);
                if (schema is null) yield break;
                // Schema activation is evaluated after recovery so a file can supply its own mapped controllers.
                AssignmentScope position = assigned;
                foreach (string segment in path.Segments)
                {
                    yield return null;
                    if (position.Assigned)
                    {
                        ambiguous = true;
                        yield break;
                    }
                    if (!position.Children.TryGetValue(segment, out AssignmentScope? next))
                        position.Children.Add(segment, next = new AssignmentScope());
                    position = next;
                }
                bool scalarAlias = !item && objectMember && op == "copy" && !schema.IsNullable && schema.Variants.Count == 0 &&
                    schema.Type is DefinitionNodeType.Text or DefinitionNodeType.Boolean or DefinitionNodeType.WholeNumber or DefinitionNodeType.Number;
                DefinitionPath parent = DefinitionPath.FromSegments(target.Segments.Take(target.Segments.Count - 1));
                JsonElement? condition = projection.TryGetProperty("when", out JsonElement guard) ? guard : null;
                if (position.HasAssignments)
                {
                    yield return null;
                    // A shared output parent fixes inherited guards; only identical scalar copies may agree as aliases.
                    if (!scalarAlias || !position.Assigned || position.Children.Count != 0 ||
                        !scalarAssignments.TryGetValue(path, out var previous) || previous.Parent != parent ||
                        (previous.Condition is { } prior ? condition is not { } current || !JsonElement.DeepEquals(element1: prior, element2: current) : condition is not null))
                    {
                        ambiguous = true;
                        yield break;
                    }
                    isAlias = true;
                }
                else if (scalarAlias) scalarAssignments.Add(path, (parent, condition));
                position.Assigned = true;
                if (artifact.Format == DefinitionArtifactFormat.Dotenv && (op != "copy" || target.Segments.Count != 1 ||
                    !DotenvCompoundValue.IsEncoded(projection) &&
                    (schema.IsNullable || schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence))) yield break;
            }
            switch (op)
            {
                case "copy": break;
                case "literal":
                    if (artifact.Format == DefinitionArtifactFormat.Dotenv && projection.GetProperty("value").ValueKind
                        is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null) yield break;
                    break;
                case "index":
                    if (!item) yield break;
                    break;
                case "object":
                    if (artifact.Format == DefinitionArtifactFormat.Dotenv && target.Segments.Count != 0) yield break;
                    var memberResolution = new InstructionResolution();
                    foreach (JsonProperty member in projection.GetProperty("members").EnumerateObject())
                    {
                        if (member.Value.TryGetProperty("when", out JsonElement memberCondition))
                        {
                            if (item || context is null) yield break;
                            var guard = new GuardEvaluation(memberCondition);
                            yield return guard;
                            if (guard.Active is not { } active) yield break;
                            if (!active) continue;
                        }
                        using var memberSteps = CompileSteps(memberResolution, member.Value, scope, item, assigned,
                            DefinitionPath.FromSegments(target.Segments.Append(member.Name)), compilation.Context is not null, objectMember: true);
                        while (memberSteps.MoveNext()) yield return memberSteps.Current;
                        if (memberResolution.Value is not { } child) yield break;
                        children.Add((member.Name, child));
                    }
                    break;
                case "list":
                    if (artifact.Format == DefinitionArtifactFormat.Dotenv) yield break;
                    var entryResolution = new InstructionResolution();
                    int index = 0;
                    foreach (JsonElement entry in projection.GetProperty("items").EnumerateArray())
                    {
                        string ordinal = (index++).ToString(CultureInfo.InvariantCulture);
                        using var entrySteps = CompileSteps(entryResolution, entry, scope, item, assigned,
                            DefinitionPath.FromSegments(target.Segments.Append(ordinal)));
                        while (entrySteps.MoveNext()) yield return entrySteps.Current;
                        // Omitted list elements shift every subsequent position.
                        if (entryResolution.Value is not { AlwaysEmitted: true } child) yield break;
                        children.Add((ordinal, child));
                    }
                    break;
                case "repeat":
                    if (schema!.Type != DefinitionNodeType.Sequence || schema.IsNullable) yield break;
                    var rowAssignments = new AssignmentScope();
                    var rowResolution = new InstructionResolution();
                    using (var rowSteps = CompileSteps(rowResolution, projection.GetProperty("item"), schema.Items!, item: true, rowAssignments,
                        DefinitionPath.FromSegments(target.Segments.Append("0"))))
                        while (rowSteps.MoveNext()) yield return rowSteps.Current;
                    if (rowResolution.Value is not { AlwaysEmitted: true } row || !rowAssignments.HasAssignments ||
                        row.Path?.Segments.Count != 0 && (schema.Items!.Type != DefinitionNodeType.Mapping || schema.Items.IsNullable))
                        yield break;
                    children.Add(("", row));
                    break;
                default: yield break;
            }
            resolution.Value = new()
            {
                Projection = projection,
                Path = path,
                Schema = schema,
                Children = children.AsReadOnly(),
                AlwaysEmitted = emitted,
                IsAlias = isAlias
            };
        }

        bool Reserve(DefinitionPath path)
        {
            AssignmentScope position = assignments;
            foreach (string segment in path.Segments)
            {
                if (position.Assigned) return false;
                if (!position.Children.TryGetValue(segment, out AssignmentScope? next))
                    position.Children.Add(segment, next = new AssignmentScope());
                position = next;
            }
            if (position.HasAssignments) return false;
            position.Assigned = true;
            return true;
        }

        IEnumerator<CompileStep> CaptureContextSteps(DefinitionPath path)
        {
            yield return new(CompileEffect.Charge);
            foreach (string _ in path.Segments) yield return new(CompileEffect.Charge);
            compilation.Verdict = CaptureContextValue(path);
        }

        bool CaptureContextValue(DefinitionPath path)
        {
            var contextValidation = compilation.Context;
            if (contextValues.TryGetValue(path, out JsonElement captured))
                return contextValidation is not null && contextValidation.TryGetEffectiveValue(path, out JsonElement observed)
                    && JsonElement.DeepEquals(element1: captured, element2: observed);
            DefinitionNode? schema = SourceNode(definition.Configuration, path, out _, out bool publicPath);
            if (schema is null || !publicPath || path.Segments.Count == 0 ||
                schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence ||
                compilation.Unknown?.Contains(path.Segments[0]) == true ||
                contextValidation is null || !contextValidation.TryGetEffectiveValue(path, out JsonElement value) ||
                !DefinitionValidator.ValueValid(schema, value) || !Reserve(path)) return false;
            contextValues.Add(path, value);
            return true;
        }

        IEnumerator<CompileStep> EvaluateGuardSteps(JsonElement condition)
        {
            yield return new(CompileEffect.Charge);
            compilation.Verdict = null;
            if (context is null) yield break;
            if (compilation.Context is null) yield return new(CompileEffect.ValidateContext);
            if (!ContextValid()) yield break;
            foreach (JsonElement reference in DefinitionValidator.EnumerateConditionReferences(condition))
            {
                if (reference.GetProperty("scope").GetString() == "root")
                {
                    using var capture = CaptureContextSteps(DefinitionPath.Parse(reference.GetProperty("path").GetString()!));
                    while (capture.MoveNext()) yield return capture.Current;
                    if (compilation.Verdict == true) continue;
                }
                compilation.Verdict = null;
                yield break;
            }
            yield return new(CompileEffect.Predicate, condition);
        }

        bool ContextValid() => !compilation.Context!.Diagnostics.Any(item => item.Code is "field-unknown" or "answer-omission" or "validation-limit");
    }

    private enum RecoveryEffect { Charge, Finding, CheckAlias }

    private readonly record struct RecoveryStep(RecoveryEffect Effect, DefinitionImportFinding? Finding = null,
        DefinitionNode? Schema = null, JsonElement Value = default);

    private sealed class Recovery
    {
        internal Dictionary<DefinitionPath, JsonElement> Assignments { get; } = [];
        internal Dictionary<DefinitionPath, DefinitionImportObservation> Observations { get; } = [];
        internal bool AliasValid { get; set; }

        internal Dictionary<string, JsonElement> BuildValues()
        {
            if (Assignments.Keys.All(path => path.Segments.Count == 1))
                return Assignments.ToDictionary(pair => pair.Key.Segments[0], pair => pair.Value, StringComparer.Ordinal);
            JsonElement recovered = Build(Assignments);
            if (recovered.ValueKind != JsonValueKind.Object) throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
            return recovered.EnumerateObject().ToDictionary(member => member.Name, member => member.Value, StringComparer.Ordinal);
        }

        internal DefinitionImportEvidence Complete(AnswerSnapshot snapshot) =>
            new(snapshot, Assignments.Keys.ToArray(), Observations);
    }

    internal DefinitionImportEvidence Recover(PreparationDefinition definition, JsonElement input,
        DefinitionImportWork work, Action<DefinitionImportFinding> finding)
    {
        var recovery = new Recovery();
        using var steps = RecoverSteps(recovery, definition, input, work.CancellationToken);
        while (steps.MoveNext())
        {
            var step = steps.Current;
            switch (step.Effect)
            {
                case RecoveryEffect.Charge: work.Inverse(); break;
                case RecoveryEffect.Finding: finding(step.Finding!); break;
                case RecoveryEffect.CheckAlias:
                    recovery.AliasValid = DefinitionValidator.LocalValueValid(step.Schema!, step.Value, complete: true, work);
                    break;
            }
        }
        return recovery.Complete(new(0, recovery.BuildValues()));
    }

    internal async ValueTask<DefinitionImportEvidence> RecoverAsync(PreparationDefinition definition, JsonElement input,
        DefinitionImportWork work, Func<DefinitionImportFinding, ValueTask> finding)
    {
        var recovery = new Recovery();
        using (var steps = RecoverSteps(recovery, definition, input, work.CancellationToken))
            while (steps.MoveNext())
            {
                var step = steps.Current;
                switch (step.Effect)
                {
                    case RecoveryEffect.Charge:
                        await work.InverseAsync().ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case RecoveryEffect.Finding:
                        await finding(step.Finding!).ConfigureAwait(continueOnCapturedContext: false);
                        break;
                    case RecoveryEffect.CheckAlias:
                        recovery.AliasValid = await DefinitionValidator.LocalValueValidAsync(step.Schema!, step.Value, work: work)
                            .ConfigureAwait(continueOnCapturedContext: false);
                        break;
                }
            }
        var values = recovery.BuildValues();
        AnswerSnapshot snapshot = work.CooperativeYield is { } cooperativeYield
            ? await AnswerSnapshot.CreateAsync(0, values, null, cooperativeYield, work.CancellationToken).ConfigureAwait(continueOnCapturedContext: false)
            : new(0, values);
        return recovery.Complete(snapshot);
    }

    private IEnumerator<RecoveryStep> RecoverSteps(Recovery recovery, PreparationDefinition definition, JsonElement input,
        CancellationToken cancellationToken)
    {
        var assignments = recovery.Assignments;
        var observations = recovery.Observations;
        var compoundBudget = new CompositionBudget(CompositionLimits.Default);
        foreach ((DefinitionPath path, JsonElement value) in _context)
        {
            assignments.Add(path, value);
            observations.Add(path, new()
            {
                State = DefinitionImportObservationState.ContextDerivedValue,
                CompleteSubtree = true,
                CompleteContainer = true,
                Source = null
            });
            yield return new(RecoveryEffect.Finding,
                Finding: new(DefinitionImportFindingKind.ContextDerivedValue, "context-derived", null, SchemaLocation(definition, path)));
        }
        using (var steps = Walk(_root, input, present: true, [], DefinitionPath.Parse(""), assignments, null))
            while (steps.MoveNext()) yield return steps.Current;

        IEnumerator<RecoveryStep> Walk(Instruction instruction, JsonElement value, bool present, int[] source,
            DefinitionPath scope, Dictionary<DefinitionPath, JsonElement> target, int? row)
        {
            yield return new(RecoveryEffect.Charge);
            string op = instruction.Projection.GetProperty("op").GetString()!;
            DefinitionPath? concrete = instruction.Path is null ? null
                : DefinitionPath.FromSegments(scope.Segments.Concat(instruction.Path.Segments));
            var origin = new DefinitionImportSourceLocation(source);
            if (op == "copy")
            {
                if (present && Artifact.Format == DefinitionArtifactFormat.Dotenv)
                {
                    if (DotenvCompoundValue.IsEncoded(instruction.Projection))
                        value = DotenvCompoundValue.Decode(instruction.Projection, instruction.Schema!,
                            value.GetString()!, compoundBudget, cancellationToken);
                    else if (DefinitionImport.TryDotenvValue(instruction.Schema!, value.GetString()!, out JsonElement converted))
                        value = converted;
                    else yield return new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.InvalidSuppliedValue,
                        "value-invalid", origin, SchemaLocation(definition, concrete!)));
                }
                if (instruction.IsAlias && observations.TryGetValue(concrete!, out DefinitionImportObservation? prior))
                {
                    bool conflict = (prior.State == DefinitionImportObservationState.ObservedValue) != present;
                    if (!conflict && present)
                    {
                        conflict = !target.TryGetValue(instruction.Path!, out JsonElement first) ||
                            !JsonElement.DeepEquals(element1: first, element2: value);
                        if (!conflict)
                        {
                            yield return new(RecoveryEffect.CheckAlias, Schema: instruction.Schema, Value: value);
                            conflict = !recovery.AliasValid;
                        }
                    }
                    if (conflict)
                        yield return new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.StructuralOutputChange,
                            "alias-conflict", origin, SchemaLocation(definition, concrete!)));
                    yield break;
                }
                observations[concrete!] = new()
                {
                    State = present ? DefinitionImportObservationState.ObservedValue : DefinitionImportObservationState.ObservedAbsence,
                    CompleteSubtree = true,
                    CompleteContainer = true,
                    Source = origin
                };
                if (present)
                {
                    target.Add(instruction.Path!, value);
                    using var steps = Account(instruction.Schema!, value, concrete!, source);
                    while (steps.MoveNext()) yield return steps.Current;
                }
                yield break;
            }
            if (op == "repeat")
            {
                if (!present)
                {
                    observations[concrete!] = new()
                    {
                        State = DefinitionImportObservationState.ObservedAbsence,
                        CompleteSubtree = true,
                        CompleteContainer = true,
                        Source = origin
                    };
                    yield break;
                }
                if (value.ValueKind != JsonValueKind.Array) { yield return Structural(); yield break; }
                observations[concrete!] = new()
                {
                    State = DefinitionImportObservationState.ObservedValue,
                    CompleteSubtree = false,
                    CompleteContainer = true,
                    Source = origin
                };
                var rows = new JsonArray();
                int index = 0;
                foreach (JsonElement element in value.EnumerateArray())
                {
                    var rowValues = new Dictionary<DefinitionPath, JsonElement>();
                    DefinitionPath rowPath = DefinitionPath.FromSegments(concrete!.Segments.Append(index.ToString(CultureInfo.InvariantCulture)));
                    observations[rowPath] = new()
                    {
                        State = DefinitionImportObservationState.ObservedValue,
                        CompleteSubtree = false,
                        CompleteContainer = false,
                        Source = new DefinitionImportSourceLocation([.. source, index])
                    };
                    using (var steps = Walk(instruction.Children[0].Child, element, present: true, [.. source, index], rowPath, rowValues, index))
                        while (steps.MoveNext()) yield return steps.Current;
                    rows.Add(JsonNode.Parse(Build(rowValues).GetRawText()));
                    index++;
                }
                target.Add(instruction.Path!, JsonSerializer.SerializeToElement(rows));
                yield break;
            }
            if (op is "literal" or "index")
            {
                if (op == "literal")
                {
                    JsonElement expected = instruction.Projection.GetProperty("value");
                    if (Artifact.Format == DefinitionArtifactFormat.Dotenv && expected.ValueKind != JsonValueKind.String)
                        expected = JsonSerializer.SerializeToElement(expected.GetRawText());
                    if (!present || !JsonElement.DeepEquals(element1: value, element2: expected))
                        yield return Structural();
                }
                else if (!present || value.ValueKind != JsonValueKind.Number ||
                    !value.TryGetInt32(out int ordinal) || ordinal != row)
                    yield return Structural();
                yield break;
            }
            if (op == "object")
            {
                if (!present || value.ValueKind != JsonValueKind.Object) { yield return Structural(); yield break; }
                var members = value.EnumerateObject().Select((member, index) => (member, index))
                    .ToDictionary(entry => entry.member.Name, StringComparer.Ordinal);
                foreach ((string name, Instruction child) in instruction.Children)
                {
                    bool exists = members.Remove(name, out var entry);
                    using var steps = Walk(child, exists ? entry.member.Value : default, exists,
                        exists ? [.. source, entry.index] : source, scope, target, row);
                    while (steps.MoveNext()) yield return steps.Current;
                }
                foreach (var entry in members.Values)
                    yield return new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.UnrecognizedInput,
                        "input-unrecognized", new DefinitionImportSourceLocation([.. source, entry.index]), null));
                yield break;
            }
            if (!present || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != instruction.Children.Count)
            {
                yield return Structural();
                yield break;
            }
            for (int index = 0; index < instruction.Children.Count; index++)
            {
                using var steps = Walk(instruction.Children[index].Child, value[index], present: true, [.. source, index], scope, target, row);
                while (steps.MoveNext()) yield return steps.Current;
            }

            RecoveryStep Structural() => new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.StructuralOutputChange, "output-structure",
                origin, concrete is null ? null : SchemaLocation(definition, concrete)));
        }

        IEnumerator<RecoveryStep> Account(DefinitionNode schema, JsonElement value, DefinitionPath path, int[] source)
        {
            yield return new(RecoveryEffect.Charge);
            observations[path] = new()
            {
                State = DefinitionImportObservationState.ObservedValue,
                CompleteSubtree = true,
                CompleteContainer = true,
                Source = new DefinitionImportSourceLocation(source)
            };
            if (schema.Variants.Count > 0)
            {
                if (DefinitionValidator.SelectVariant(schema, value) is not { } branch) yield break;
                schema = branch;
            }
            if (schema.Type == DefinitionNodeType.Mapping && value.ValueKind == JsonValueKind.Object)
            {
                int index = 0;
                var mapEntries = new List<string>();
                foreach (JsonProperty member in value.EnumerateObject())
                {
                    if (!schema.Properties.TryGetValue(member.Name, out DefinitionNode? child))
                    {
                        child = schema.AdditionalProperties;
                        if (child is not null) mapEntries.Add(member.Name);
                    }
                    if (child is null)
                        yield return new(RecoveryEffect.Finding, Finding: new(DefinitionImportFindingKind.UnrecognizedInput,
                            "value-unrecognized", new DefinitionImportSourceLocation([.. source, index]), null));
                    else
                    {
                        using var steps = Account(child, member.Value, DefinitionPath.FromSegments(path.Segments.Append(member.Name)), [.. source, index]);
                        while (steps.MoveNext()) yield return steps.Current;
                    }
                    index++;
                }
                if (schema.AdditionalProperties is not null)
                {
                    mapEntries.Sort(StringComparer.Ordinal);
                    observations[path] = observations[path] with { MapEntries = mapEntries.AsReadOnly() };
                }
            }
            else if (schema.Type == DefinitionNodeType.Sequence && value.ValueKind == JsonValueKind.Array)
            {
                int index = 0;
                foreach (JsonElement item in value.EnumerateArray())
                {
                    using (var steps = Account(schema.Items!, item, DefinitionPath.FromSegments(path.Segments.Append(
                        index.ToString(CultureInfo.InvariantCulture))), [.. source, index]))
                        while (steps.MoveNext()) yield return steps.Current;
                    index++;
                }
            }
        }
    }

    private static JsonElement Build(Dictionary<DefinitionPath, JsonElement> assignments)
    {
        if (assignments.TryGetValue(DefinitionPath.Parse(""), out JsonElement whole)) return whole;
        var root = new JsonObject();
        foreach ((DefinitionPath path, JsonElement value) in assignments)
        {
            JsonObject container = root;
            for (int index = 0; index < path.Segments.Count - 1; index++)
            {
                string name = path.Segments[index];
                if (container[name] is not JsonObject child) container[name] = child = new JsonObject();
                container = child;
            }
            container[path.Segments[^1]] = JsonNode.Parse(value.GetRawText());
        }
        return JsonSerializer.SerializeToElement(root);
    }

    internal static DefinitionImportSchemaLocation? SchemaLocation(PreparationDefinition definition, DefinitionPath path)
    {
        if (path.Segments.Count == 0) return null;
        FieldDefinition? field = definition.Fields.FirstOrDefault(candidate => candidate.Name == path.Segments[0]);
        if (field is null) return null;
        DefinitionNode schema = field.Node;
        var relative = new List<string>();
        foreach (string segment in path.Segments.Skip(1))
        {
            if (schema.Type != DefinitionNodeType.Mapping || !schema.Properties.TryGetValue(segment, out DefinitionNode? child)) break;
            relative.Add(segment);
            schema = child;
        }
        return new(field.Id, relative);
    }

    internal static DefinitionNode? SourceNode(DefinitionNode root, DefinitionPath path,
        out bool required, out bool publicPath)
    {
        DefinitionNode node = root;
        required = true;
        publicPath = FieldDefinition.SensitivityOf(root) == FieldSensitivity.Public;
        foreach (string segment in path.Segments)
        {
            if (node.Type != DefinitionNodeType.Mapping) return null;
            required &= node.Required.Contains(segment, StringComparer.Ordinal);
            if (node.Properties.TryGetValue(segment, out DefinitionNode? child)) node = child;
            else if (node.AdditionalProperties is { } additional) node = additional;
            else return null;
            publicPath &= FieldDefinition.SensitivityOf(node) == FieldSensitivity.Public;
            required &= !(node.Keywords.TryGetProperty("x-configurator", out var metadata) && metadata.TryGetProperty("applicableWhen", out _));
        }
        return node;
    }

    internal static bool IsPrefix(DefinitionPath prefix, DefinitionPath path) =>
        prefix.Segments.Count <= path.Segments.Count &&
        prefix.Segments.SequenceEqual(path.Segments.Take(prefix.Segments.Count), StringComparer.Ordinal);
}
