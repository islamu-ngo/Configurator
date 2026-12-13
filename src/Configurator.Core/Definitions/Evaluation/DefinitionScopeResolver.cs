namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Resolves admitted deployment metadata against one immutable answer snapshot.</summary>
public static class DefinitionScopeResolver
{
    public static DefinitionConfigurationContext? Resolve(PreparationDefinition definition, AnswerSnapshot answers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
        cancellationToken.ThrowIfCancellationRequested();
        if (definition.Deployment is null) return null;
        try { return Resolve(definition, new DefinitionEvaluationInput(answers), new(CompositionLimits.Default), cancellationToken); }
        catch (CompositionException) { throw new DefinitionException(DefinitionDiagnosticCodes.ValidationLimit); }
        catch (DefinitionException exception) when (exception.Code == "path-limit")
        { throw new DefinitionException(DefinitionDiagnosticCodes.ValidationLimit); }
    }

    internal static DefinitionConfigurationContext? Resolve(PreparationDefinition definition, DefinitionEvaluationInput answers,
        CompositionBudget budget, CancellationToken cancellationToken)
    {
        return definition.Deployment is { } deployment ? new Evaluation(definition, answers, budget, cancellationToken).Resolve(deployment) : null;
    }

    private sealed class Evaluation(PreparationDefinition definition, DefinitionEvaluationInput answers, CompositionBudget budget, CancellationToken cancellationToken)
    {
        private readonly DefinitionScopeTree _tree = new(budget, cancellationToken);
        private readonly Dictionary<DefinitionPath, JsonElement> _values = [];
        private readonly HashSet<DefinitionPath> _included = [];
        private readonly HashSet<DefinitionPath> _expanded = [];
        private readonly HashSet<DefinitionPath> _observed = [];
        private readonly HashSet<DefinitionPath> _uncertain = [];
        private readonly Dictionary<string, JsonElement> _rootValues = new(StringComparer.Ordinal);
        private readonly HashSet<string> _unknownRoots = new(StringComparer.Ordinal);
        private readonly HashSet<DefinitionPath> _unknownLocations = [];
        private bool _unresolvedDependencies;

        internal DefinitionConfigurationContext? Resolve(DefinitionDeployment deployment)
        {
            _tree.Index(definition.Configuration, answers);
            Add(deployment.RecipePath, descendants: false);
            Add(deployment.ScopePath, descendants: false);
            bool? applicable = true;
            if (deployment.When is { } when)
            {
                IncludeReferences(when, null);
                Observe();
                applicable = DefinitionValidator.EvaluateCondition(when, _rootValues, _unknownRoots, unresolvedLocations: _unknownLocations);
                if (applicable == false) return null;
            }
            else Observe();
            string? recipeId = Selection(deployment.RecipePath);
            string? scopeId = Selection(deployment.ScopePath);
            DefinitionDeploymentRecipe? recipe = deployment.Recipes.SingleOrDefault(item => item.Id == recipeId);
            DefinitionDeploymentScope? scope = recipe?.Scopes.SingleOrDefault(item => item.Id == scopeId);
            if (applicable is null || scope is null)
                return new(recipeId: recipe?.Id, scopeId: scope?.Id, ready: false, [], _included);
            ExpandScope(scope);
            CloseScope();
            return new(recipeId: recipeId, scopeId: scopeId, ready: true, scope.ArtifactIds, _included, scope.PrimaryArtifactId, _unresolvedDependencies);
        }

        private void ExpandScope(DefinitionDeploymentScope scope)
        {
            foreach (DefinitionPath path in scope.PrerequisitePaths) Add(path, descendants: true);
            foreach (string artifactId in scope.ArtifactIds)
                foreach (DefinitionScopeReference reference in definition.ScopeIndex.ArtifactReferences(artifactId))
                    ExpandReference(reference, 0, []);
        }

        private void CloseScope()
        {
            bool changed;
            do
            {
                Observe();
                _unresolvedDependencies = false;
                int before = _included.Count;
                foreach (DefinitionPath path in _included.ToArray())
                {
                    _tree.Charge(path);
                    if (_tree.Schema(path) is not { } schema) continue;
                    foreach (JsonElement condition in DefinitionValidator.NodeConditions(schema))
                        IncludeReferences(condition, _tree.ItemLocation(path));
                    if (schema.Discriminator is { } discriminator)
                        Add(DefinitionPath.FromSegments(path.Segments.Append(discriminator)), descendants: true);
                    if (schema.Type == DefinitionNodeType.Mapping) CloseRelationships(path, schema);
                }
                changed = _included.Count != before;
            } while (changed);
        }

        private string? Selection(DefinitionPath path) => _values.TryGetValue(path, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private void ExpandReference(DefinitionScopeReference reference, int index, string[] prefix)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index == reference.Segments.Count) { Add(DefinitionPath.FromSegments(prefix), reference.Descendants); return; }
            DefinitionScopeSegment segment = reference.Segments[index];
            if (!segment.Repeated) ExpandReference(reference, index + 1, [.. prefix, segment.Name]);
            else
            {
                DefinitionPath parent = DefinitionPath.FromSegments(prefix);
                Add(parent, descendants: false);
                int rows = _tree.RowCount(parent);
                for (int row = 0; row < rows; row++)
                    ExpandReference(reference, index + 1, [.. prefix, row.ToString(CultureInfo.InvariantCulture)]);
            }
        }

        private void Add(DefinitionPath path, bool descendants)
        {
            _tree.Charge(path);
            for (int length = 0; length <= path.Segments.Count; length++)
                _included.Add(DefinitionPath.FromSegments(path.Segments.Take(length)));
            if (!descendants || !_expanded.Add(path)) return;
            var pending = new Stack<DefinitionPath>();
            pending.Push(path);
            while (pending.TryPop(out DefinitionPath? candidate))
            {
                _tree.Charge(candidate);
                _included.Add(candidate);
                foreach (DefinitionPath child in _tree.Children(candidate))
                    if (_expanded.Add(child)) pending.Push(child);
            }
        }

        private void IncludeReferences(JsonElement condition, DefinitionPath? itemLocation)
        {
            if (condition.TryGetProperty("operands", out var operands))
            {
                foreach (JsonElement operand in operands.EnumerateArray()) IncludeReferences(operand, itemLocation);
                return;
            }
            JsonElement reference = condition.GetProperty("reference");
            DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
            if (reference.GetProperty("scope").GetString() == "item")
            {
                if (itemLocation is null) throw new DefinitionException(DefinitionDiagnosticCodes.ReferenceContext);
                path = DefinitionPath.FromSegments(itemLocation.Segments.Concat(path.Segments));
            }
            Add(path, descendants: true);
        }

        private void CloseRelationships(DefinitionPath path, DefinitionNode schema)
        {
            JsonElement keywords = schema.Keywords;
            if (keywords.TryGetProperty("dependentRequired", out var dependencies))
                IncludeDependencies(path, dependencies);
            if (!keywords.TryGetProperty("if", out var guard)) return;
            HashSet<string> controllers = Controllers(guard);
            string[] targets = keywords.GetProperty("then").GetProperty("required").EnumerateArray().Select(item => item.GetString()!)
                .Concat(keywords.TryGetProperty("else", out var alternative)
                    ? alternative.GetProperty("required").EnumerateArray().Select(item => item.GetString()!) : []).ToArray();
            if (!controllers.Concat(targets).Any(name => _included.Contains(DefinitionPath.FromSegments(path.Segments.Append(name))))) return;
            foreach (string name in controllers) Add(DefinitionPath.FromSegments(path.Segments.Append(name)), descendants: true);
            if (controllers.Any(name => !_observed.Contains(DefinitionPath.FromSegments(path.Segments.Append(name))))) return;
            bool? holds = EvaluateGuard(path, guard, controllers);
            if (holds is null) { _unresolvedDependencies = true; return; }
            IncludeSelectedBranch(path, keywords, holds.Value);
        }

        private void IncludeSelectedBranch(DefinitionPath path, JsonElement keywords, bool holds)
        {
            JsonElement? branch = holds ? keywords.GetProperty("then")
                : keywords.TryGetProperty("else", out var otherwise) ? otherwise : null;
            if (branch is { } selected)
                foreach (JsonElement name in selected.GetProperty("required").EnumerateArray())
                    Add(DefinitionPath.FromSegments(path.Segments.Append(name.GetString()!)), descendants: true);
        }

        private void IncludeDependencies(DefinitionPath path, JsonElement dependencies)
        {
            foreach (JsonProperty dependency in dependencies.EnumerateObject())
            {
                DefinitionPath trigger = DefinitionPath.FromSegments(path.Segments.Append(dependency.Name));
                if (!_included.Contains(trigger)) continue;
                if (Uncertain(trigger)) { _unresolvedDependencies = true; continue; }
                if (!_values.ContainsKey(trigger)) continue;
                foreach (JsonElement target in dependency.Value.EnumerateArray())
                    Add(DefinitionPath.FromSegments(path.Segments.Append(target.GetString()!)), descendants: true);
            }
        }

        private static HashSet<string> Controllers(JsonElement guard)
        {
            var controllers = new HashSet<string>(StringComparer.Ordinal);
            if (guard.TryGetProperty("required", out var required))
                controllers.UnionWith(required.EnumerateArray().Select(item => item.GetString()!));
            if (guard.TryGetProperty("properties", out var properties))
                controllers.UnionWith(properties.EnumerateObject().Select(item => item.Name));
            return controllers;
        }

        private bool? EvaluateGuard(DefinitionPath path, JsonElement guard, HashSet<string> controllers)
        {
            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            var unknown = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in controllers)
            {
                DefinitionPath child = DefinitionPath.FromSegments(path.Segments.Append(name));
                if (Uncertain(child)) unknown.Add(name);
                if (_values.TryGetValue(child, out var value)) values.Add(name, value);
            }
            return DefinitionValidator.EvaluateGuard(guard, values, unknown);
        }

        private bool Uncertain(DefinitionPath path)
        {
            foreach (DefinitionPath uncertain in _uncertain)
            {
                _tree.Charge(uncertain);
                if (uncertain.Overlaps(path)) return true;
            }
            return false;
        }

        private void Observe()
        {
            DefinitionValidationResult result = DefinitionValidator.ObserveScope(definition, answers, _included, budget, cancellationToken);
            _observed.Clear();
            _observed.UnionWith(_included);
            _values.Clear();
            _rootValues.Clear();
            _unknownRoots.Clear();
            _uncertain.Clear();
            _uncertain.UnionWith(result.UncertainLocations);
            foreach ((string name, JsonElement value) in result.Values)
            {
                _rootValues.Add(name, value);
                IndexValues(DefinitionPath.FromSegments([name]), value);
            }
            _unknownRoots.UnionWith(result.UndecidedRoots);
            _unknownLocations.Clear();
            _unknownLocations.UnionWith(result.UndecidedLocations);
            _unknownRoots.UnionWith(result.Fields.Where(field => field.HasError).Select(field => field.Definition.Name));
        }

        private void IndexValues(DefinitionPath path, JsonElement value)
        {
            _tree.Charge(path);
            _values[path] = value;
            if (value.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty property in value.EnumerateObject())
                    IndexValues(DefinitionPath.FromSegments(path.Segments.Append(property.Name)), property.Value);
            else if (value.ValueKind == JsonValueKind.Array)
            {
                int index = 0;
                foreach (JsonElement item in value.EnumerateArray())
                    IndexValues(DefinitionPath.FromSegments(path.Segments.Append((index++).ToString(CultureInfo.InvariantCulture))), item);
            }
        }
    }
}
