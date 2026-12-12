namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Composition;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal static class DefinitionGraphAdmission
{
    internal sealed class ApplicabilityGraph(DefinitionNode root, SortedSet<string> capabilities)
    {
        // location is the addressable root path of scope, or null inside list items and map entries;
        // enclosing is the deepest addressable ancestor, used to reject references into the own collection.
        internal void ValidateScope(DefinitionNode scope, DefinitionNode? item, IReadOnlyList<string>? location,
            IReadOnlyList<string> enclosing)
        {
            ValidateRequiredness(scope);
            foreach (DefinitionNode branch in scope.Variants)
                ValidateScope(scope: branch, item: ReferenceEquals(objA: scope, objB: item) ? branch : item, location: location, enclosing: enclosing);
            var dependencies = InspectMembers(scope: scope, item: item, location: location, enclosing: enclosing);
            if (scope.Items is { } row) ValidateScope(scope: row, item: row, location: null, enclosing: location ?? enclosing);
            if (scope.AdditionalProperties is { } map) ValidateScope(scope: map, item: item, location: null, enclosing: location ?? enclosing);
            RejectCycles(scope, dependencies);
        }

        private static void ValidateRequiredness(DefinitionNode scope)
        {
            // Requiredness belongs to a named mapping member; list items, map entries and branches have none.
            if (scope.Variants.Concat(scope.Items is null ? [] : [scope.Items])
                    .Concat(scope.AdditionalProperties is null ? [] : [scope.AdditionalProperties])
                    .Any(child => child.Keywords.TryGetProperty("x-configurator", out JsonElement extension)
                        && extension.TryGetProperty("requiredWhen", out _)))
                throw new DefinitionException(DefinitionDiagnosticCodes.ConditionContext);
        }

        private Dictionary<string, string[]> InspectMembers(DefinitionNode scope, DefinitionNode? item,
            IReadOnlyList<string>? location, IReadOnlyList<string> enclosing)
        {
            var dependencies = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach ((string name, DefinitionNode node) in scope.Properties)
            {
                IReadOnlyList<string>? childLocation = location is null ? null : [.. location, name];
                IReadOnlyList<string> childEnclosing = childLocation ?? enclosing;
                CheckConditions(node: node, item: item, childEnclosing);
                string[] references = [];
                if (ReferenceEquals(objA: scope, objB: item))
                    references = DefinitionValidator.SchemaReferences(node, "item").Where(scope.Properties.ContainsKey).ToArray();
                else if (location is not null)
                    references = DefinitionValidator.SiblingDependencies(
                        DefinitionValidator.SchemaReferencePaths(node),
                        location, name, scope).ToArray();
                dependencies.Add(name, references);
                ValidateScope(scope: node, item: item, location: childLocation, enclosing: childEnclosing);
            }
            return dependencies;
        }

        private void CheckConditions(DefinitionNode node, DefinitionNode? item, IReadOnlyList<string> childEnclosing)
        {
            foreach (JsonElement condition in DefinitionValidator.NodeConditions(node))
            {
                ValidateCondition(condition, root, capabilities, item);
                foreach (DefinitionPath reference in DefinitionValidator.ConditionReferencePaths(condition, "root"))
                    if (Related(reference: reference.Segments, location: childEnclosing)) throw new DefinitionException(DefinitionDiagnosticCodes.ActivationCycle);
            }
        }

        private static void RejectCycles(DefinitionNode scope, Dictionary<string, string[]> dependencies)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in scope.Properties.Keys) Visit(name);

            void Visit(string name)
            {
                if (visited.Contains(name)) return;
                if (!visiting.Add(name)) throw new DefinitionException(DefinitionDiagnosticCodes.ActivationCycle);
                foreach (string reference in dependencies[name]) Visit(reference);
                visiting.Remove(name);
                visited.Add(name);
            }
        }

        // A reference is self-referential when it targets the node itself, an ancestor or a descendant.
        private static bool Related(IReadOnlyList<string> reference, IReadOnlyList<string> location)
        {
            int shared = Math.Min(val1: reference.Count, val2: location.Count);
            return shared > 0 && reference.Take(shared).SequenceEqual(location.Take(shared), StringComparer.Ordinal);
        }
    }

    internal sealed class ConstraintGraph(SortedSet<string> capabilities, CompositionBudget budget)
    {
        private int _count;

        internal void Inspect(DefinitionNode configuration)
        {
            if (configuration.Variants.Count == 0) Visit(node: configuration, root: configuration, item: null);
            else
            {
                Register(configuration);
                foreach (DefinitionNode branch in configuration.Variants)
                {
                    Validate(node: configuration, root: branch, item: null);
                    Visit(node: branch, root: branch, item: null);
                }
            }
        }

        private void Visit(DefinitionNode node, DefinitionNode root, DefinitionNode? item)
        {
            Register(node);
            if (node.Variants.Count == 0) Validate(node: node, root: root, item: item);
            foreach (DefinitionNode branch in node.Variants)
            {
                DefinitionNode? scopedItem = ReferenceEquals(objA: node, objB: item) ? branch : item;
                Validate(node: node, root: root, item: scopedItem);
                Visit(node: branch, root: root, item: scopedItem);
            }
            foreach (DefinitionNode child in node.Properties.Values) Visit(node: child, root: root, item: item);
            if (node.Items is { } rows) Visit(node: rows, root: root, item: rows);
            if (node.AdditionalProperties is { } entries) Visit(node: entries, root: root, item: entries);
        }

        private void Register(DefinitionNode node)
        {
            _count += node.Constraints.Count;
            if (_count > DefinitionConstraintReader.MaximumPerDefinition) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintLimit);
        }

        private void Validate(DefinitionNode node, DefinitionNode root, DefinitionNode? item)
        {
            foreach (DefinitionConstraint constraint in node.Constraints)
            {
                DefinitionConstraintReader.Charge(constraint, budget);
                ValidateCondition(constraint.Assertion, root, capabilities, item);
                if (constraint.When is { } guard) ValidateCondition(guard, root, capabilities, item);
                foreach (DefinitionPath target in constraint.Targets)
                    _ = ResolveReferencePath(root, target);
                capabilities.Add("relationship.constraints");
            }
        }
    }
}
