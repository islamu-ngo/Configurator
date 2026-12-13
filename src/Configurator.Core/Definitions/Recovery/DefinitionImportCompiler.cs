namespace Configurator.Core.Definitions;

using System.Text.Json;
using static Configurator.Core.Definitions.DefinitionImportProjection;

/// <summary>Resolves assignment ownership and the context required for a reversible projection.</summary>
internal sealed class DefinitionImportCompiler(PreparationDefinition definition, string artifactId, AnswerSnapshot? context)
{
    internal sealed class AssignmentScope
    {
        internal bool Assigned { get; set; }
        private Dictionary<string, AssignmentScope> Children { get; } = new(StringComparer.Ordinal);
        internal bool HasAssignments => Assigned || Children.Count > 0;
        internal bool IsLeafAssignment => Assigned && Children.Count == 0;

        internal AssignmentScope Descend(string segment)
        {
            if (!Children.TryGetValue(segment, out AssignmentScope? next))
                Children.Add(segment, next = new AssignmentScope());
            return next;
        }
    }

    private readonly Dictionary<DefinitionPath, JsonElement> _contextValues = [];
    private readonly AssignmentScope _assignments = new();
    internal (DefinitionImportProjection? Projection, string Code) Result { get; private set; } = (null, "import-unsupported");
    internal DefinitionValidationResult? Context { get; private set; }
    internal HashSet<string>? Unknown { get; private set; }
    internal bool? Verdict { get; set; }

    internal void SetContext(DefinitionValidationResult result)
    {
        Context = result;
        Unknown = result.UndecidedRoots
            .Concat(result.Fields.Where(field => field.HasError).Select(field => field.Definition.Name))
            .ToHashSet(StringComparer.Ordinal);
    }

    internal IEnumerator<CompileStep> CompileSteps()
    {
        ArtifactDefinition? artifact = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId);
        if (artifact is null || artifact.Format is not
            (DefinitionArtifactFormat.Json or DefinitionArtifactFormat.Yaml or DefinitionArtifactFormat.Dotenv)) yield break;
        Result = (null, "inverse-unsupported");
        if (artifact.HasExpressions) yield break;
        bool scopedArtifact = definition.Deployment?.Recipes.SelectMany(recipe => recipe.Scopes)
            .Any(scope => scope.ArtifactIds.Contains(artifactId, StringComparer.Ordinal)) == true;
        if (scopedArtifact)
        {
            foreach (var step in AdmitDeployment(definition.Deployment!)) yield return step;
            if (Verdict != true) yield break;
        }
        foreach (var step in CompileArtifact(artifact, scopedArtifact)) yield return step;
    }

    private IEnumerable<CompileStep> AdmitDeployment(DefinitionDeployment deployment)
    {
        if (context is null)
        {
            Result = (null, "context-required");
            yield break;
        }
        yield return new(CompileEffect.ValidateContext);
        if (!ContextValid())
        {
            Result = (null, "context-invalid");
            yield break;
        }
        var selected = Context!.ConfigurationContext;
        if (selected is { IsReady: false })
        {
            Result = (null, "context-unresolved");
            yield break;
        }
        if (selected is null || !selected.EligibleArtifactIds.Contains(artifactId, StringComparer.Ordinal))
        {
            Result = (null, "context-artifact-ineligible");
            yield break;
        }
        foreach (var step in CaptureControls(deployment)) yield return step;
        if (Verdict != true) Result = (null, "context-unresolved");
    }

    private IEnumerable<CompileStep> CaptureControls(DefinitionDeployment deployment)
    {
        if (deployment.When is { } condition)
        {
            using var guard = EvaluateGuardSteps(condition);
            while (guard.MoveNext()) yield return guard.Current;
            if (Verdict != true) yield break;
        }
        using (var recipe = CaptureContextSteps(deployment.RecipePath))
            while (recipe.MoveNext()) yield return recipe.Current;
        if (Verdict != true) yield break;
        using var scope = CaptureContextSteps(deployment.ScopePath);
        while (scope.MoveNext()) yield return scope.Current;
    }

    private IEnumerable<CompileStep> CompileArtifact(ArtifactDefinition artifact, bool scopedArtifact)
    {
        JsonElement projection = artifact.Projection;
        if (artifact.Format == DefinitionArtifactFormat.Dotenv && projection.GetProperty("op").GetString() != "object")
            yield break;
        if (projection.TryGetProperty("when", out JsonElement condition))
        {
            if (!scopedArtifact && condition.GetProperty("op").GetString() == "equals")
            {
                if (!TryInferSelector(condition)) yield break;
            }
            else
            {
                using var guard = EvaluateGuardSteps(condition);
                while (guard.MoveNext()) yield return guard.Current;
                if (Verdict != true)
                {
                    Result = (null, "context-unresolved");
                    yield break;
                }
            }
        }
        foreach (var step in CompileInstructions(artifact)) yield return step;
    }

    private bool TryInferSelector(JsonElement condition)
    {
        JsonElement reference = condition.GetProperty("reference");
        if (reference.GetProperty("scope").GetString() != "root") return false;
        DefinitionPath selector = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
        if (selector.Segments.Count != 1) return false;
        DefinitionNode? selected = SourceNode(definition.Configuration, selector, out _, out bool publicPath);
        JsonElement selectorValue = condition.GetProperty("value");
        if (selected is null || !publicPath || selected.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence ||
            selected.Keywords.TryGetProperty("x-configurator", out var metadata) && metadata.TryGetProperty("applicableWhen", out _) ||
            !DefinitionValidator.ValueValid(selected, selectorValue)) return false;
        if (!Reserve(selector))
        {
            Result = (null, "inverse-ambiguous");
            return false;
        }
        _contextValues.Add(selector, selectorValue);
        return true;
    }

    private IEnumerable<CompileStep> CompileInstructions(ArtifactDefinition artifact)
    {
        var compiler = new DefinitionImportInstructionCompiler(this, artifact.Format, context);
        using (var steps = compiler.CompileRoot(artifact.Projection, definition.Configuration, _assignments))
            while (steps.MoveNext())
            {
                if (steps.Current is { } guard)
                {
                    using var evaluation = EvaluateGuardSteps(guard.Condition);
                    while (evaluation.MoveNext()) yield return evaluation.Current;
                    guard.Active = Verdict;
                }
                else yield return new(CompileEffect.Charge);
            }
        if (compiler.Ambiguous) Result = (null, "inverse-ambiguous");
        if (compiler.Root is not { } root) yield break;
        // The YAML codec admits only object documents.
        if (artifact.Format == DefinitionArtifactFormat.Yaml && artifact.Projection.GetProperty("op").GetString() is not ("object" or "copy"))
            yield break;
        Result = (new(artifact, root, _contextValues), "inverse-supported");
    }

    private bool Reserve(DefinitionPath path)
    {
        AssignmentScope position = _assignments;
        foreach (string segment in path.Segments)
        {
            if (position.Assigned) return false;
            position = position.Descend(segment);
        }
        if (position.HasAssignments) return false;
        position.Assigned = true;
        return true;
    }

    private IEnumerator<CompileStep> CaptureContextSteps(DefinitionPath path)
    {
        yield return new(CompileEffect.Charge);
        foreach (string _ in path.Segments) yield return new(CompileEffect.Charge);
        Verdict = CaptureContextValue(path);
    }

    private bool CaptureContextValue(DefinitionPath path)
    {
        var contextValidation = Context;
        if (_contextValues.TryGetValue(path, out JsonElement captured))
            return contextValidation is not null && contextValidation.TryGetEffectiveValue(path, out JsonElement observed)
                && JsonElement.DeepEquals(element1: captured, element2: observed);
        DefinitionNode? schema = SourceNode(definition.Configuration, path, out _, out bool publicPath);
        if (!CanCapture(schema, path, publicPath) ||
            contextValidation is null || !contextValidation.TryGetEffectiveValue(path, out JsonElement value) ||
            !DefinitionValidator.ValueValid(schema!, value) || !Reserve(path)) return false;
        _contextValues.Add(path, value);
        return true;
    }

    private bool CanCapture(DefinitionNode? schema, DefinitionPath path, bool publicPath) =>
        schema is not null && publicPath && path.Segments.Count != 0 &&
        schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) &&
        Unknown?.Contains(path.Segments[0]) != true;

    private IEnumerator<CompileStep> EvaluateGuardSteps(JsonElement condition)
    {
        yield return new(CompileEffect.Charge);
        Verdict = null;
        if (context is null) yield break;
        if (Context is null) yield return new(CompileEffect.ValidateContext);
        if (!ContextValid()) yield break;
        foreach (JsonElement reference in DefinitionValidator.EnumerateConditionReferences(condition))
        {
            if (reference.GetProperty("scope").GetString() == "root")
            {
                using var capture = CaptureContextSteps(DefinitionPath.Parse(reference.GetProperty("path").GetString()!));
                while (capture.MoveNext()) yield return capture.Current;
                if (Verdict == true) continue;
            }
            Verdict = null;
            yield break;
        }
        yield return new(CompileEffect.Predicate, condition);
    }

    private bool ContextValid() => !Context!.Diagnostics.Any(item => item.Code is "field-unknown" or "answer-omission" or "validation-limit");
}
