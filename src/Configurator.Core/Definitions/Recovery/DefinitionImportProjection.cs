namespace Configurator.Core.Definitions;

using System.Collections.ObjectModel;
using System.Text.Json;

/// <summary>Compiles presence-preserving assignments with bounded scalar-alias agreement.</summary>
internal sealed class DefinitionImportProjection
{
    internal sealed record Instruction
    {
        internal required JsonElement Projection { get; init; }
        internal required DefinitionPath? Path { get; init; }
        internal required DefinitionNode? Schema { get; init; }
        internal required ReadOnlyCollection<(string Name, Instruction Child)> Children { get; init; }
        internal required bool AlwaysEmitted { get; init; }
        internal required bool IsAlias { get; init; }
    }

    private readonly Instruction _root;
    private readonly IReadOnlyDictionary<DefinitionPath, JsonElement> _context;
    internal ArtifactDefinition Artifact { get; }

    internal DefinitionImportProjection(ArtifactDefinition artifact, Instruction root,
        IReadOnlyDictionary<DefinitionPath, JsonElement> context)
    {
        Artifact = artifact;
        _root = root;
        _context = new ReadOnlyDictionary<DefinitionPath, JsonElement>(
            context.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()));
    }

    internal enum CompileEffect { Charge, ValidateContext, Predicate }

    internal readonly record struct CompileStep(CompileEffect Effect, JsonElement Condition = default);

    internal static (DefinitionImportProjection? Projection, string Code) Compile(
        PreparationDefinition definition, string artifactId, DefinitionImportWork work, AnswerSnapshot? context = null)
    {
        var compilation = new DefinitionImportCompiler(definition, artifactId, context);
        try
        {
            using var steps = compilation.CompileSteps();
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
        var compilation = new DefinitionImportCompiler(definition, artifactId, context);
        try
        {
            using var steps = compilation.CompileSteps();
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

    internal enum RecoveryEffect { Charge, Finding, CheckAlias }

    internal readonly record struct RecoveryStep(RecoveryEffect Effect, DefinitionImportFinding? Finding = null,
        DefinitionNode? Schema = null, JsonElement Value = default);

    internal DefinitionImportEvidence Recover(PreparationDefinition definition, JsonElement input,
        DefinitionImportWork work, Action<DefinitionImportFinding> finding)
    {
        var recovery = new DefinitionImportRecovery(Artifact.Format, definition, work.CancellationToken);
        using var steps = recovery.RecoverSteps(_root, _context, input);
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
        var recovery = new DefinitionImportRecovery(Artifact.Format, definition, work.CancellationToken);
        using (var steps = recovery.RecoverSteps(_root, _context, input))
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
}
