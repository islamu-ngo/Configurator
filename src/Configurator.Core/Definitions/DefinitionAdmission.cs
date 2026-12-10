namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;

internal static partial class DefinitionAdmission
{
    internal static void ValidateEnvelope(JsonElement document)
    {
        Only(document, "schemaVersion", "profile", "familyId", "revision", "project", "applicationVersions",
            "entryPoints", "locales", "configuration", "artifacts", "requiredCapabilities", "presentation", "localization", "annotations", "deployment");
        if (document.GetProperty("schemaVersion").ValueKind != JsonValueKind.String
            || document.GetProperty("schemaVersion").GetString() != DefinitionProfile.RuntimeSchemaVersion
            || document.GetProperty("profile").GetString() != DefinitionProfile.Id)
            throw new DefinitionException(DefinitionDiagnosticCodes.DefinitionVersion);
        if (!Guid.TryParseExact(input: document.GetProperty("familyId").GetString(), format: "D", out Guid family)
            || family == Guid.Empty || document.GetProperty("revision").GetInt64() < 1)
            throw new DefinitionException(DefinitionDiagnosticCodes.IdentityInvalid);
        JsonElement project = document.GetProperty("project");
        Only(project, "id", "name", "publisher", "description", "repository", "definitionLicense");
        foreach (string name in new[] { "id", "name", "publisher" }) Text(project.GetProperty(name), 256);
        foreach (string name in new[] { "description", "definitionLicense" })
            if (project.TryGetProperty(name, out var text)) Text(text, name == "description" ? 4096 : 256);
        if (project.TryGetProperty("repository", out var repository)) PublicUrl(repository, fragment: false);
        foreach (string name in new[] { "applicationVersions", "entryPoints" })
            Strings(document.GetProperty(name), maximum: 128, textMaximum: 128, nonempty: true);
    }

    internal static PreparationDefinition AdmitSemantics(JsonElement document, DefinitionSourceMap sourceMap)
    {
        var capabilities = new SortedSet<string>(StringComparer.Ordinal);
        Strings(document.GetProperty("locales"), maximum: 128, textMaximum: 128, nonempty: true);
        JsonElement configurationSource = document.GetProperty("configuration");
        var budget = new CompositionBudget(CompositionLimits.Default);
        DefinitionNode configuration = DefinitionNodeReader.Read(configurationSource, capabilities, publicAncestors: true, secretAncestors: false,
            configurationSource, new(StringComparer.Ordinal), budget, 1);
        if (configuration.Type != DefinitionNodeType.Mapping || configuration.IsNullable)
            throw new DefinitionException(DefinitionDiagnosticCodes.ConfigurationObjectRequired);
        if (configuration.Properties.Count > 1024) throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        ValidateApplicability(configuration, capabilities);
        ValidateConstraints(configuration, capabilities, budget);
        ValidateSuggestions(configuration, capabilities);
        if (document.TryGetProperty("annotations", out var annotations) && annotations.ValueKind != JsonValueKind.Object)
            throw new DefinitionException(DefinitionDiagnosticCodes.AnnotationsInvalid);
        ValidateLocalization(document);
        JsonElement artifacts = document.GetProperty("artifacts");
        if (artifacts.GetArrayLength() is < 1 or > 64) throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactLimit);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement artifact in artifacts.EnumerateArray())
        {
            Only(artifact, "id", "fileName", "format", "targetUpdateMode", "restartRequirement", "projection",
                "title", "description", "consumerIds", "surface", "environmentDialect");
            string id = Text(artifact.GetProperty("id"), 128);
            if (!char.IsAsciiLetter(id[0]) || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
                || !ids.Add(id)) throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactIdentifier);
            Choice(artifact, "format", DefinitionVocabulary.Formats);
            Choice(artifact, "targetUpdateMode", DefinitionVocabulary.TargetUpdateModes);
            Choice(artifact, "restartRequirement", DefinitionVocabulary.RestartRequirements);
            ValidateArtifactUsage(artifact, capabilities);
            string file = Text(artifact.GetProperty("fileName"), 128);
            string stem = file.Split('.')[0];
            if (file is "." or ".." || file[^1] is '.' or ' '
                || !file.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
                || stem.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL"
                || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                    || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && char.IsAsciiDigit(stem[3])
                || !files.Add(file)) throw new DefinitionException(DefinitionDiagnosticCodes.FilenameInvalid);
            bool dotenv = artifact.GetProperty("format").GetString() == "dotenv";
            ValidateProjection(artifact.GetProperty("projection"), root: configuration, item: null, capabilities, 0,
                dotenv);
            if (dotenv)
                ValidateDotenv(artifact.GetProperty("projection"), configuration);
            if (artifact.GetProperty("format").GetString() == "markdown")
                ValidateMarkdown(artifact.GetProperty("projection"), configuration);
        }
        if (document.TryGetProperty("deployment", out var deployment))
            ValidateDeployment(deployment, configuration, artifacts, capabilities);
        if (document.TryGetProperty("presentation", out var presentation))
            ValidatePresentation(presentation, configuration, artifacts, capabilities);
        return new(configuration, artifacts, sourceMap, document.GetProperty("locales"), capabilities,
            presentation: Optional("presentation"), deployment: Optional("deployment"), localization: Optional("localization"));

        JsonElement? Optional(string name) => document.TryGetProperty(name, out var item) ? item : null;
    }

    /// <summary>Proves static scalar links without reading answers or recursively evaluating suggestions.</summary>
    private static void ValidateSuggestions(DefinitionNode root, SortedSet<string> capabilities)
    {
        var endpoints = new Dictionary<string, (DefinitionNode Node, FieldSensitivity Sensitivity)>(StringComparer.Ordinal);
        var links = new List<(DefinitionNode Node, string? Location, string SchemaPath)>();
        var pending = new Stack<(DefinitionNode Node, string? Location, string SchemaPath, FieldSensitivity Inherited)>();
        pending.Push((root, "", "/configuration", FieldSensitivity.Public));
        while (pending.TryPop(out var current))
        {
            FieldSensitivity sensitivity = (FieldSensitivity)Math.Max(val1: (int)current.Inherited,
                val2: (int)FieldDefinition.SensitivityOf(current.Node));
            if (current.Location is not null)
                endpoints.Add(current.Location, (current.Node, sensitivity));
            if (current.Node.PresentationMetadata.SuggestedSource is not null)
                links.Add((current.Node, current.Location, current.SchemaPath + "/x-configurator/suggestedFrom"));
            foreach ((string name, DefinitionNode child) in current.Node.Properties)
            {
                string escaped = name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);
                pending.Push((child, current.Location is null ? null : current.Location + "/" + escaped,
                    current.SchemaPath + "/properties/" + escaped, sensitivity));
            }
            if (current.Node.Items is { } items) pending.Push((items, null, current.SchemaPath + "/items", sensitivity));
            if (current.Node.AdditionalProperties is { } map)
                pending.Push((map, null, current.SchemaPath + "/additionalProperties", sensitivity));
            for (int index = 0; index < current.Node.Variants.Count; index++)
                pending.Push((current.Node.Variants[index], null,
                    current.SchemaPath + "/oneOf/" + index.ToString(CultureInfo.InvariantCulture), sensitivity));
        }
        var edges = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var link in links)
        {
            try
            {
                DefinitionSuggestedSource suggestion = link.Node.PresentationMetadata.SuggestedSource!;
                if (link.Location is not { Length: > 0 } destination
                    || link.Node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                    throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
                var inputs = new HashSet<string>(StringComparer.Ordinal);
                foreach (DefinitionPath path in suggestion.Expression?.References ?? [suggestion.Location])
                {
                    string read = path.ToPointer();
                    if (read.Length == 0 || !endpoints.TryGetValue(read, out var source)
                        || source.Node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
                        || read == destination || read.StartsWith(destination + "/", StringComparison.Ordinal)
                        || destination.StartsWith(read + "/", StringComparison.Ordinal))
                        throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
                    if (source.Node.Secret?.Generation is not null || source.Node.Secret?.Acquisition == DefinitionSecretAcquisition.Local)
                        throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionGenerated);
                    if (link.Node.Secret?.Generation is not null || link.Node.Secret?.Acquisition == DefinitionSecretAcquisition.Local)
                        throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionGenerated);
                    if (suggestion.RetainedLocation is not null && !SuggestionCompatible(source: source.Node, destination: link.Node))
                        throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionIncompatible);
                    inputs.Add(read);
                }
                if (link.Node.Secret?.Generation is not null || link.Node.Secret?.Acquisition == DefinitionSecretAcquisition.Local)
                    throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionGenerated);
                if (suggestion.Expression is { } expression)
                {
                    if (link.Node.Type != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionIncompatible);
                    expression.Bind(root);
                }
                if (suggestion.When is { } condition) ValidateCondition(condition, root, capabilities);
                if (suggestion.When is { } guard)
                    foreach (DefinitionPath path in DefinitionValidator.ConditionReferencePaths(guard, "root"))
                        inputs.Add(path.ToPointer());
                edges.Add(destination, inputs);
                paths.Add(key: destination, value: link.SchemaPath);
            }
            catch (DefinitionException exception) { throw exception.AtSchemaPath(link.SchemaPath); }
        }
        if (edges.Count == 0) return;
        var budget = new CompositionBudget(CompositionLimits.Default);
        var uses = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var ready = new Queue<string>();
        foreach (var (target, inputs) in edges)
        {
            try
            {
                var pendingReads = new Queue<string>(inputs.Append(target));
                var explored = new HashSet<string>(StringComparer.Ordinal);
                while (pendingReads.TryDequeue(out string? path))
                {
                    if (!explored.Add(path)) continue;
                    budget.ParserEvent();
                    // A suggestion may not depend on dynamically addressed data whose complete
                    // custody cannot be proved from the fixed schema coordinates.
                    if (!endpoints.TryGetValue(path, out var read))
                        throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
                    if (read.Node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                        throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionEndpoint);
                    for (string ancestor = path; ancestor.Length != 0; ancestor = ancestor[..ancestor.LastIndexOf('/')])
                    {
                        budget.ParserEvent();
                        foreach (JsonElement condition in DefinitionValidator.NodeConditions(endpoints[ancestor].Node))
                            foreach (DefinitionPath control in DefinitionValidator.ConditionReferencePaths(condition, "root"))
                            {
                                budget.ParserEvent();
                                inputs.Add(control.ToPointer());
                                pendingReads.Enqueue(control.ToPointer());
                            }
                    }
                    if (read.Node.Secret?.Generation is not null || read.Node.Secret?.Acquisition == DefinitionSecretAcquisition.Local)
                        throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionGenerated);
                }
                int count = 0;
                foreach (string read in inputs.Where(edges.ContainsKey))
                {
                    if (!uses.TryGetValue(read, out var consumers)) uses.Add(read, consumers = []);
                    consumers.Add(target);
                    count++;
                }
                counts.Add(target, count);
                if (count == 0) ready.Enqueue(target);
            }
            catch (DefinitionException exception) { throw exception.AtSchemaPath(paths[target]); }
        }
        while (ready.TryDequeue(out string? target))
        {
            var destination = endpoints[target];
            var floor = FieldSensitivity.Public;
            foreach (string path in edges[target])
            {
                var input = endpoints[path];
                floor = (FieldSensitivity)Math.Max(val1: (int)floor,
                    val2: Math.Max(val1: (int)input.Sensitivity, val2: (int)DefinitionSensitivityPolicy.SensitivityOf(input.Node)));
            }
            if (floor > destination.Sensitivity &&
                destination.Node.Keywords.GetProperty("x-configurator").TryGetProperty("sensitivity", out _))
                throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionSensitivity).AtSchemaPath(paths[target]);
            destination.Node.PresentationMetadata.SuggestedSource!.DependencyFloor = floor;
            counts.Remove(target);
            if (uses.TryGetValue(target, out var consumers))
                foreach (string consumer in consumers)
                    if (--counts[consumer] == 0) ready.Enqueue(consumer);
        }
        if (counts.Count != 0) throw new DefinitionException(DefinitionDiagnosticCodes.SuggestionCycle).AtSchemaPath(paths[counts.Keys.First()]);
    }

    private static bool SuggestionCompatible(DefinitionNode source, DefinitionNode destination)
    {
        if (source.Type != destination.Type
            && !(source.Type == DefinitionNodeType.WholeNumber && destination.Type == DefinitionNodeType.Number))
            return false;
        if (source.IsNullable && !destination.IsNullable) return false;
        JsonElement from = source.Keywords;
        JsonElement to = destination.Keywords;
        if (from.TryGetProperty("const", out JsonElement constant))
            return DefinitionValidator.ValueValid(destination, constant);
        if (from.TryGetProperty("enum", out JsonElement enumeration))
            return enumeration.EnumerateArray().All(value => DefinitionValidator.ValueValid(destination, value));
        if (to.TryGetProperty("enum", out _) || to.TryGetProperty("const", out _)) return false;
        // Typed secret policies carry constraints beyond ordinary scalar keywords. Equality is a bounded proof.
        if (destination.Secret is not null && source.Secret != destination.Secret) return false;
        if (source.Type == DefinitionNodeType.Text)
        {
            if (to.TryGetProperty("format", out JsonElement format)
                && DefinitionFormatValidator.IsKnown(format.GetString()!)
                && (!from.TryGetProperty("format", out JsonElement sourceFormat)
                    || sourceFormat.GetString() != format.GetString())) return false;
            if (NotBlank(to) && !NotBlank(from)) return false;
            if (destination.StartsWith is { } prefix && source.StartsWith?.StartsWith(prefix, StringComparison.Ordinal) != true
                || destination.EndsWith is { } suffix && source.EndsWith?.EndsWith(suffix, StringComparison.Ordinal) != true
                || destination.UrlOptions is { } options && source.UrlOptions?.IsSubsetOf(options) != true)
                return false;
            return Length(from, "minLength", 0) >= Length(to, "minLength", 0)
                && Length(from, "maxLength", int.MaxValue) <= Length(to, "maxLength", int.MaxValue);
        }
        if (source.Type is DefinitionNodeType.WholeNumber or DefinitionNodeType.Number)
        {
            var sourceMinimum = Bound(source, lower: true);
            var targetMinimum = Bound(destination, lower: true);
            var sourceMaximum = Bound(source, lower: false);
            var targetMaximum = Bound(destination, lower: false);
            if (sourceMinimum.Value < targetMinimum.Value
                || sourceMinimum.Value == targetMinimum.Value && targetMinimum.Exclusive && !sourceMinimum.Exclusive
                || sourceMaximum.Value > targetMaximum.Value
                || sourceMaximum.Value == targetMaximum.Value && targetMaximum.Exclusive && !sourceMaximum.Exclusive)
                return false;
            if (to.TryGetProperty("multipleOf", out JsonElement targetMultiple))
            {
                decimal? sourceMultiple = from.TryGetProperty("multipleOf", out JsonElement declared)
                    ? declared.GetDecimal() : source.Type == DefinitionNodeType.WholeNumber ? 1m : null;
                if (sourceMultiple is null || sourceMultiple.Value % targetMultiple.GetDecimal() != 0) return false;
            }
        }
        return true;

        static int Length(JsonElement keywords, string name, int fallback) =>
            keywords.TryGetProperty(name, out JsonElement value) ? value.GetInt32() : fallback;
        static bool NotBlank(JsonElement keywords) =>
            keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("notBlank", out JsonElement flag) && flag.GetBoolean();
        static (decimal Value, bool Exclusive) Bound(DefinitionNode node, bool lower)
        {
            decimal value = node.Type == DefinitionNodeType.WholeNumber
                ? lower ? long.MinValue : long.MaxValue : lower ? decimal.MinValue : decimal.MaxValue;
            bool exclusive = false;
            if (node.Keywords.TryGetProperty(lower ? "minimum" : "maximum", out JsonElement inclusive))
            {
                decimal declared = inclusive.GetDecimal();
                if (lower ? declared >= value : declared <= value) value = declared;
            }
            if (node.Keywords.TryGetProperty(lower ? "exclusiveMinimum" : "exclusiveMaximum", out JsonElement strict))
            {
                decimal declared = strict.GetDecimal();
                if (lower ? declared >= value : declared <= value) { value = declared; exclusive = true; }
            }
            return (value, exclusive);
        }
    }

    /// <summary>
    /// Admits field applicability as an acyclic graph. Root-scoped references are tracked by full path, so a nested
    /// member may depend on a sibling inside the same root object, while a condition may never depend on its own
    /// node, an ancestor or a descendant. Members of one mapping are ordered by the siblings their subtrees read.
    /// </summary>
    internal static void ValidateApplicability(DefinitionNode root, SortedSet<string> capabilities)
    {
        if (root.Keywords.TryGetProperty("x-configurator", out var rootMetadata)
            && (rootMetadata.TryGetProperty("applicableWhen", out _) || rootMetadata.TryGetProperty("requiredWhen", out _)))
            throw new DefinitionException(DefinitionDiagnosticCodes.ConditionContext);
        if (root.Variants.Count > 0)
        {
            foreach (DefinitionNode branch in root.Variants) ValidateApplicability(branch, capabilities);
            return;
        }
        ValidateScope(scope: root, item: null, location: [], enclosing: []);

        // location is the addressable root path of scope, or null inside list items and map entries;
        // enclosing is the deepest addressable ancestor, used to reject references into the own collection.
        void ValidateScope(DefinitionNode scope, DefinitionNode? item, IReadOnlyList<string>? location,
            IReadOnlyList<string> enclosing)
        {
            // Requiredness belongs to a named mapping member; list items, map entries and branches have none.
            if (scope.Variants.Concat(scope.Items is null ? [] : [scope.Items])
                    .Concat(scope.AdditionalProperties is null ? [] : [scope.AdditionalProperties])
                    .Any(child => child.Keywords.TryGetProperty("x-configurator", out JsonElement extension)
                        && extension.TryGetProperty("requiredWhen", out _)))
                throw new DefinitionException(DefinitionDiagnosticCodes.ConditionContext);
            foreach (DefinitionNode branch in scope.Variants)
                ValidateScope(scope: branch, item: ReferenceEquals(objA: scope, objB: item) ? branch : item, location: location, enclosing: enclosing);
            var dependencies = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach ((string name, DefinitionNode node) in scope.Properties)
            {
                IReadOnlyList<string>? childLocation = location is null ? null : [.. location, name];
                IReadOnlyList<string> childEnclosing = childLocation ?? enclosing;
                foreach (JsonElement condition in DefinitionValidator.NodeConditions(node))
                {
                    ValidateCondition(condition, root, capabilities, item);
                    foreach (DefinitionPath reference in DefinitionValidator.ConditionReferencePaths(condition, "root"))
                        if (Related(reference: reference.Segments, location: childEnclosing)) throw new DefinitionException(DefinitionDiagnosticCodes.ActivationCycle);
                }
                string[] references = [];
                if (ReferenceEquals(objA: scope, objB: item))
                    references = DefinitionValidator.SchemaReferences(node, "item").Where(scope.Properties.ContainsKey).ToArray();
                else if (location is not null)
                    references = DefinitionValidator.SiblingDependencies(
                        DefinitionImportWork.CompleteSynchronously(DefinitionValidator.SchemaReferencePathsAsync(node)),
                        location, name, scope).ToArray();
                dependencies.Add(name, references);
                ValidateScope(scope: node, item: item, location: childLocation, enclosing: childEnclosing);
            }
            if (scope.Items is { } row) ValidateScope(scope: row, item: row, location: null, enclosing: location ?? enclosing);
            if (scope.AdditionalProperties is { } map) ValidateScope(scope: map, item: item, location: null, enclosing: location ?? enclosing);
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
        static bool Related(IReadOnlyList<string> reference, IReadOnlyList<string> location)
        {
            int shared = Math.Min(val1: reference.Count, val2: location.Count);
            return shared > 0 && reference.Take(shared).SequenceEqual(location.Take(shared), StringComparer.Ordinal);
        }
    }

    private static void ValidateConstraints(DefinitionNode configuration, SortedSet<string> capabilities, CompositionBudget budget)
    {
        int count = 0;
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

        void Visit(DefinitionNode node, DefinitionNode root, DefinitionNode? item)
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

        void Register(DefinitionNode node)
        {
            count += node.Constraints.Count;
            if (count > DefinitionConstraintReader.MaximumPerDefinition) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintLimit);
        }

        void Validate(DefinitionNode node, DefinitionNode root, DefinitionNode? item)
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

    internal static void ValidateCondition(JsonElement condition, DefinitionNode root, SortedSet<string> capabilities,
        DefinitionNode? item = null)
    {
        string operation = condition.GetProperty("op").GetString()!;
        if (operation is "all" or "any" or "not")
        {
            Only(condition, "op", "operands");
            JsonElement operands = condition.GetProperty("operands");
            if (operands.GetArrayLength() < 1 || operation == "not" && operands.GetArrayLength() != 1)
                throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperands);
            foreach (JsonElement child in operands.EnumerateArray()) ValidateCondition(child, root, capabilities, item);
            return;
        }
        bool membership = operation is "contains" or "containsAny" or "containsAll";
        bool comparison = operation is "gt" or "gte" or "lt" or "lte";
        bool binary = operation is "equalsRef" or "notEqualsRef" or "ltRef" or "lteRef";
        bool multipleValues = operation is "in" or "containsAny" or "containsAll";
        if (!(membership || comparison || binary || operation is "exists" or "equals" or "notEquals" or "in"))
            throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperation);
        Only(condition, operation == "exists" ? ["op", "reference"]
            : binary ? ["op", "reference", "otherReference"]
            : multipleValues ? ["op", "reference", "values"] : ["op", "reference", "value"]);
        DefinitionNode controller = Controller(condition.GetProperty("reference"));
        if (binary)
        {
            DefinitionNode other = Controller(condition.GetProperty("otherReference"));
            if (controller.Type != other.Type
                || (operation is "ltRef" or "lteRef" ? !Numeric(controller) : !Scalar(controller)))
                throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
            capabilities.Add("predicate.reference");
            return;
        }
        if (operation == "exists") return;
        if (comparison)
        {
            if (!Numeric(controller)) throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
            capabilities.Add("predicate.compare");
        }
        DefinitionNode operand = controller;
        if (membership)
        {
            if (controller.Items is not { } items || !Scalar(items)) throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
            operand = items;
            capabilities.Add("predicate.contains");
        }
        if (multipleValues)
        {
            JsonElement literals = condition.GetProperty("values");
            int count = literals.GetArrayLength();
            if (count < 1 || membership && count > 256) throw new DefinitionException(DefinitionDiagnosticCodes.ConditionOperands);
            foreach (JsonElement literal in literals.EnumerateArray()) RequireCompatible(literal);
        }
        else RequireCompatible(condition.GetProperty("value"));

        DefinitionNode Controller(JsonElement reference)
        {
            if (DefinitionPath.Parse(reference.GetProperty("path").GetString()!).Segments.Count == 0)
                throw new DefinitionException(DefinitionDiagnosticCodes.ConditionContext);
            DefinitionNode target = Reference(reference, root: root, item: item);
            capabilities.Add(reference.GetProperty("scope").GetString() == "item" ? "predicate.item" : "predicate.root");
            return target;
        }

        void RequireCompatible(JsonElement expected)
        {
            bool compatible = expected.ValueKind == JsonValueKind.Null ? !comparison && operand.IsNullable : operand.Type switch
            {
                DefinitionNodeType.Text => expected.ValueKind == JsonValueKind.String,
                DefinitionNodeType.Boolean => expected.ValueKind is JsonValueKind.True or JsonValueKind.False,
                DefinitionNodeType.WholeNumber => expected.ValueKind == JsonValueKind.Number
                    && (comparison ? expected.TryGetDecimal(out _) : expected.TryGetInt64(out _)),
                DefinitionNodeType.Number => expected.ValueKind == JsonValueKind.Number && expected.TryGetDecimal(out _),
                DefinitionNodeType.Mapping => expected.ValueKind == JsonValueKind.Object,
                DefinitionNodeType.Sequence => expected.ValueKind == JsonValueKind.Array,
                _ => false
            };
            if (!compatible) throw new DefinitionException(DefinitionDiagnosticCodes.ConditionType);
        }

        static bool Numeric(DefinitionNode node) => node.Type is DefinitionNodeType.WholeNumber or DefinitionNodeType.Number;
        static bool Scalar(DefinitionNode node) => node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
    }

    private static void ValidateProjection(JsonElement projection, DefinitionNode root, DefinitionNode? item,
        SortedSet<string> capabilities, int depth, bool dotenvRoot = false, bool dotenvMember = false)
    {
        if (depth > CompositionLimits.DefaultNestingDepth) throw new DefinitionException(DefinitionDiagnosticCodes.ProjectionLimit);
        string op = projection.GetProperty("op").GetString()!;
        string[] members = op switch
        {
            "literal" => ["op", "value"],
            "derive" => ["op", "expression"],
            "copy" when dotenvMember => ["op", "reference", "encoding", "separator"],
            "copy" => ["op", "reference"],
            "omit" or "index" => ["op"],
            "object" => ["op", "members"],
            "list" => ["op", "items"],
            "repeat" => ["op", "reference", "item"],
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.ProjectionOperation)
        };
        Only(projection, [.. members, "when"]);
        if (projection.TryGetProperty("when", out var condition)) ValidateCondition(condition, root, capabilities, item);
        capabilities.Add("projection." + op);
        if (projection.TryGetProperty("encoding", out _)) capabilities.Add("projection.dotenv-compound");
        switch (op)
        {
            case "derive":
                DefinitionStringExpression.Read(projection.GetProperty("expression")).Bind(root);
                capabilities.Add("values.expression");
                break;
            case "literal": _ = projection.GetProperty("value"); break;
            case "copy": _ = Reference(projection.GetProperty("reference"), root: root, item: item); break;
            case "index": if (item is null) throw new DefinitionException(DefinitionDiagnosticCodes.IndexContext); break;
            case "object":
                foreach (JsonProperty member in projection.GetProperty("members").EnumerateObject())
                    ValidateProjection(member.Value, root: root, item: item, capabilities, depth + 1, dotenvMember: dotenvRoot);
                break;
            case "list":
                foreach (JsonElement child in projection.GetProperty("items").EnumerateArray())
                    ValidateProjection(child, root: root, item: item, capabilities, depth + 1);
                break;
            case "repeat":
                DefinitionNode source = Reference(projection.GetProperty("reference"), root: root, item: item);
                if (source.Type != DefinitionNodeType.Sequence || source.IsNullable)
                    throw new DefinitionException(DefinitionDiagnosticCodes.RepeatSource);
                ValidateProjection(projection.GetProperty("item"), root: root, item: source.Items, capabilities, depth + 1);
                break;
        }
    }

    private static DefinitionNode Reference(JsonElement reference, DefinitionNode root, DefinitionNode? item)
    {
        Only(reference, "scope", "path");
        DefinitionNode node = reference.GetProperty("scope").GetString() switch
        {
            "root" => root,
            "item" => item ?? throw new DefinitionException(DefinitionDiagnosticCodes.ReferenceContext),
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.ReferenceScope)
        };
        return ResolveReferencePath(node, DefinitionPath.Parse(reference.GetProperty("path").GetString()!));
    }

    private static DefinitionNode ResolveReferencePath(DefinitionNode node, DefinitionPath path)
    {
        foreach (string segment in path.Segments)
        {
            if (node.Type == DefinitionNodeType.Mapping && node.Properties.TryGetValue(segment, out var property)) node = property;
            else if (node.Type == DefinitionNodeType.Sequence && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                && index >= 0 && segment == index.ToString(CultureInfo.InvariantCulture)) node = node.Items!;
            else throw new DefinitionException(DefinitionDiagnosticCodes.ReferenceInvalid);
        }
        return node;
    }

    private static void ValidateDotenv(JsonElement projection, DefinitionNode root)
    {
        if (projection.GetProperty("op").GetString() == "omit") return;
        if (projection.GetProperty("op").GetString() != "object") throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
        foreach (JsonProperty member in projection.GetProperty("members").EnumerateObject())
        {
            string key = member.Name;
            if (!DotenvCodec.IsEnvironmentKey(key)) throw new DefinitionException(DefinitionDiagnosticCodes.DotenvKey);
            JsonElement value = member.Value;
            switch (value.GetProperty("op").GetString())
            {
                case "derive": break;
                case "omit": break;
                case "copy":
                    JsonElement reference = value.GetProperty("reference");
                    DefinitionNode source = Reference(reference, root: root, item: null);
                    if (value.TryGetProperty("encoding", out JsonElement encoding))
                    {
                        var path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
                        if (source.IsNullable || path.Segments.Count == 0 ||
                            DefinitionImportProjection.SourceNode(root, path, out _, out _) is null)
                            throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
                        string mode = Text(encoding, 9);
                        bool hasSeparator = value.TryGetProperty("separator", out JsonElement separator);
                        if (mode == "json" && !hasSeparator &&
                            source.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) break;
                        if (mode == "delimiter" && source.Type == DefinitionNodeType.Sequence &&
                            source.Items is
                            {
                                IsNullable: false, Variants.Count: 0,
                                Type: DefinitionNodeType.Text or DefinitionNodeType.Boolean
                                    or DefinitionNodeType.WholeNumber or DefinitionNodeType.Number
                            } &&
                            hasSeparator && separator.ValueKind == JsonValueKind.String &&
                            DotenvCompoundValue.IsSeparator(separator.GetString())) break;
                        throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
                    }
                    if (value.TryGetProperty("separator", out _) || source.IsNullable ||
                        source.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                        throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
                    break;
                case "literal":
                    if (value.GetProperty("value").ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
                        throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
                    break;
                default: throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
            }
        }
    }

    private static void ValidateMarkdown(JsonElement projection, DefinitionNode root)
    {
        bool valid = projection.GetProperty("op").GetString() switch
        {
            "omit" => true,
            "literal" => projection.GetProperty("value").ValueKind == JsonValueKind.Array &&
                projection.GetProperty("value").EnumerateArray().All(value => value.ValueKind == JsonValueKind.String),
            "list" => projection.GetProperty("items").EnumerateArray().All(value => TextResult(value, null)),
            "copy" => TextSequence(Reference(projection.GetProperty("reference"), root: root, item: null)),
            "repeat" => TextResult(projection.GetProperty("item"),
                Reference(projection.GetProperty("reference"), root: root, item: null).Items),
            _ => false
        };
        if (!valid) throw new DefinitionException(DefinitionDiagnosticCodes.MarkdownShape);

        static bool TextSequence(DefinitionNode node) => !node.IsNullable && node.Type == DefinitionNodeType.Sequence
            && node.Items is { Type: DefinitionNodeType.Text, IsNullable: false };

        bool TextResult(JsonElement value, DefinitionNode? item) => value.GetProperty("op").GetString() switch
        {
            "derive" => true,
            "omit" => true,
            "literal" => value.GetProperty("value").ValueKind == JsonValueKind.String,
            "copy" => Reference(value.GetProperty("reference"), root: root, item: item)
                is { Type: DefinitionNodeType.Text, IsNullable: false },
            _ => false
        };
    }

    private static void ValidatePresentation(JsonElement presentation, DefinitionNode root, JsonElement artifacts,
        SortedSet<string> capabilities)
    {
        Only(presentation, "sections", "journeys", "defaultJourney", "navigation", "outputSelector");
        if (presentation.TryGetProperty("navigation", out _)) Choice(presentation, "navigation", "wizard", "sections");
        var sections = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement section in presentation.GetProperty("sections").EnumerateArray())
        {
            Only(section, "id", "title", "description", "pointers", "detail", "applicableWhen", "groups");
            if (!sections.Add(Text(section.GetProperty("id"), 64))) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDuplicate);
            PresentationText(section, root, capabilities);
            List<DefinitionPath> pointers = PresentationPointers(section.GetProperty("pointers"), root, nonempty: false);
            if (!section.TryGetProperty("groups", out JsonElement groups)) continue;
            if (groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() > 32)
                throw new DefinitionException(DefinitionDiagnosticCodes.PresentationLimit);
            var groupIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement group in groups.EnumerateArray())
            {
                Only(group, "id", "title", "description", "pointers", "detail", "applicableWhen", "collapsed");
                if (!groupIds.Add(Text(group.GetProperty("id"), 64))) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDuplicate);
                PresentationText(group, root, capabilities);
                if (group.TryGetProperty("collapsed", out JsonElement collapsed)) _ = collapsed.GetBoolean();
                foreach (DefinitionPath pointer in PresentationPointers(group.GetProperty("pointers"), root, nonempty: true))
                    if (!pointers.Any(owner => DefinitionImportProjection.IsPrefix(prefix: owner, path: pointer)))
                        throw new DefinitionException(DefinitionDiagnosticCodes.PresentationReference);
            }
        }
        if (sections.Count is < 1 or > 64) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationLimit);
        var journeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement journey in presentation.GetProperty("journeys").EnumerateArray())
        {
            Only(journey, "id", "title", "description", "sections", "detail", "applicableWhen");
            if (!journeys.Add(Text(journey.GetProperty("id"), 64))) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDuplicate);
            PresentationText(journey, root, capabilities);
            Strings(journey.GetProperty("sections"), maximum: 64, textMaximum: 64, nonempty: true);
            foreach (JsonElement section in journey.GetProperty("sections").EnumerateArray())
                if (!sections.Contains(section.GetString()!)) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationReference);
        }
        if (journeys.Count is < 1 or > 16 || !journeys.Contains(presentation.GetProperty("defaultJourney").GetString()!))
            throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDefault);
        if (presentation.TryGetProperty("outputSelector", out var selector))
            ValidateOutputSelector(selector, root, artifacts, capabilities);
    }

    /// <summary>Validates shared title, description, disclosure and applicability of sections, groups and journeys.</summary>
    private static void PresentationText(JsonElement item, DefinitionNode root, SortedSet<string> capabilities)
    {
        Text(item.GetProperty("title"), 128);
        if (item.TryGetProperty("description", out var description)) Text(description, 2048);
        if (item.TryGetProperty("detail", out _)) Choice(item, "detail", "basic", "standard", "advanced");
        if (item.TryGetProperty("applicableWhen", out var condition)) ValidateCondition(condition, root, capabilities);
    }

    /// <summary>Admits unique root pointers that resolve through the schema, including nested object members.</summary>
    private static List<DefinitionPath> PresentationPointers(JsonElement values, DefinitionNode root, bool nonempty)
    {
        if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() > 1024 || nonempty && values.GetArrayLength() == 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.PresentationLimit);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var paths = new List<DefinitionPath>();
        foreach (JsonElement pointer in values.EnumerateArray())
        {
            if (!seen.Add(pointer.GetString()!)) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDuplicate);
            _ = Reference(JsonSerializer.SerializeToElement(
                new JsonObject { ["scope"] = "root", ["path"] = pointer.GetString() },
                CoreJsonContext.Default.JsonObject), root: root, item: null);
            paths.Add(DefinitionPath.Parse(pointer.GetString()!));
        }
        return paths;
    }

    private static void ValidateOutputSelector(JsonElement selector, DefinitionNode root, JsonElement artifacts,
        SortedSet<string> capabilities)
    {
        Only(selector, "pointer", "options");
        DefinitionPath pointer = DefinitionPath.Parse(selector.GetProperty("pointer").GetString()!);
        if (!TryStableSelector(root, pointer, out DefinitionNode? field)
            || !field.Keywords.TryGetProperty("enum", out JsonElement enumeration))
            throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorField);
        var remaining = enumeration.EnumerateArray().Select(value => value.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        JsonElement options = selector.GetProperty("options");
        if (remaining.Count is < 1 or > 64 || options.GetArrayLength() is < 1 or > 64)
            throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorLimit);
        var optionValues = options.EnumerateArray().Select(option => option.GetProperty("value").GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        int optionIndex = 0;
        foreach (JsonElement option in options.EnumerateArray())
        {
            Only(option, "value", "title", "description", "artifactIds", "nextActions");
            string value = option.GetProperty("value").GetString()!;
            if (!remaining.Remove(value)) throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorValue);
            Text(option.GetProperty("title"), 128);
            if (option.TryGetProperty("description", out var description)) Text(description, 2048);
            if (option.TryGetProperty("nextActions", out var actions))
            {
                if (actions.GetArrayLength() > 63) throw new DefinitionException(DefinitionDiagnosticCodes.NextActionLimit);
                if (actions.GetArrayLength() > 0) capabilities.Add("presentation.next-actions");
                var targets = new HashSet<string>(StringComparer.Ordinal);
                int actionIndex = 0;
                foreach (JsonElement action in actions.EnumerateArray())
                {
                    try
                    {
                        Only(action, "targetOption", "title", "description", "proposedWhen", "priority");
                        string target = action.GetProperty("targetOption").GetString()!;
                        if (!optionValues.Contains(target) || target == value)
                            throw new DefinitionException(DefinitionDiagnosticCodes.NextActionTarget);
                        if (!targets.Add(target)) throw new DefinitionException(DefinitionDiagnosticCodes.NextActionDuplicate);
                        Text(action.GetProperty("title"), 128);
                        if (action.TryGetProperty("description", out var actionDescription)) Text(actionDescription, 2048);
                        if (action.TryGetProperty("priority", out _)) Choice(action, "priority", "recommended", "available", "optional");
                        if (action.TryGetProperty("proposedWhen", out var condition)) ValidateCondition(condition, root, capabilities);
                    }
                    catch (DefinitionException exception)
                    {
                        throw exception.AtSchemaPath("/presentation/outputSelector/options/"
                            + optionIndex.ToString(CultureInfo.InvariantCulture) + "/nextActions/"
                            + actionIndex.ToString(CultureInfo.InvariantCulture));
                    }
                    actionIndex++;
                }
            }
            JsonElement artifactIds = option.GetProperty("artifactIds");
            Strings(artifactIds, maximum: 64, textMaximum: 128, nonempty: true);
            foreach (JsonElement id in artifactIds.EnumerateArray())
            {
                JsonElement artifact = artifacts.EnumerateArray().FirstOrDefault(
                    artifact => artifact.GetProperty("id").GetString() == id.GetString());
                if (artifact.ValueKind == JsonValueKind.Undefined
                    || !artifact.GetProperty("projection").TryGetProperty("when", out JsonElement guard)
                    || guard.GetProperty("op").GetString() != "equals"
                    || guard.GetProperty("reference").GetProperty("scope").GetString() != "root"
                    || guard.GetProperty("reference").GetProperty("path").GetString() != pointer.ToPointer()
                    || guard.GetProperty("value").ValueKind != JsonValueKind.String
                    || guard.GetProperty("value").GetString() != value)
                    throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorArtifact);
            }
            optionIndex++;
        }
        if (remaining.Count != 0) throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorValue);
    }

    /// <summary>
    /// Resolves a selector through public, editable, unconditional and non-nullable objects. Every ancestor must be
    /// a required member so the selector value exists whenever the definition is answered.
    /// </summary>
    internal static bool TryStableSelector(DefinitionNode root, DefinitionPath pointer,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out DefinitionNode? field)
    {
        field = null;
        if (pointer.Segments.Count == 0 || !PublicEditable(root)) return false;
        DefinitionNode current = root;
        for (int index = 0; index < pointer.Segments.Count; index++)
        {
            string name = pointer.Segments[index];
            bool last = index == pointer.Segments.Count - 1;
            if (current.Type != DefinitionNodeType.Mapping || !current.Properties.TryGetValue(name, out DefinitionNode? child)
                || !PublicEditable(child) || child.IsNullable
                || child.Keywords.GetProperty("x-configurator").TryGetProperty("applicableWhen", out _)
                || !last && (child.Type != DefinitionNodeType.Mapping || !current.Required.Contains(name, StringComparer.Ordinal)))
                return false;
            current = child;
        }
        if (current.Type != DefinitionNodeType.Text) return false;
        field = current;
        return true;
    }

    private static bool PublicEditable(DefinitionNode node) =>
        node.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
        && metadata.TryGetProperty("sensitivity", out JsonElement sensitivity)
        && sensitivity.GetString() == "public"
        && (!node.Keywords.TryGetProperty("writeOnly", out JsonElement writeOnly) || !writeOnly.GetBoolean())
        && (!node.Keywords.TryGetProperty("readOnly", out JsonElement readOnly) || !readOnly.GetBoolean());

    private static void ValidateLocalization(JsonElement document)
    {
        var locales = new SortedSet<string>(StringComparer.Ordinal) { "en" };
        if (document.TryGetProperty("localization", out var localization))
        {
            Only(localization, "defaultLocale", "translations");
            locales.Clear();
            locales.Add(Text(localization.GetProperty("defaultLocale"), 128));
            foreach (JsonProperty translation in localization.GetProperty("translations").EnumerateObject())
            {
                Text(JsonSerializer.SerializeToElement(translation.Name, CoreJsonContext.Default.String), 128);
                locales.Add(translation.Name);
                Only(translation.Value, "direction", "overrides");
                if (translation.Value.TryGetProperty("direction", out _)) Choice(translation.Value, "direction", "ltr", "rtl");
                if (translation.Value.TryGetProperty("overrides", out var overrides))
                    foreach (JsonProperty entry in overrides.EnumerateObject())
                    {
                        IReadOnlyList<string> segments = DefinitionPath.Parse(entry.Name).Segments;
                        if (segments.Count == 0 || segments[^1] is not ("title" or "description" or "instructions"
                            or "label" or "explanation" or "units" or "placeholder" or "defaultText" or "deprecationMessage"
                            or "message")
                            && !(segments[^1] is "true" or "false" && segments.Count > 1 && segments[^2] == "booleanLabels"))
                            throw new DefinitionException(DefinitionDiagnosticCodes.LocalizationTarget);
                        JsonElement target = document;
                        foreach (string segment in segments)
                        {
                            if (target.ValueKind == JsonValueKind.Object && target.TryGetProperty(segment, out var child)) target = child;
                            else if (target.ValueKind == JsonValueKind.Array
                                && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                                && index >= 0 && index < target.GetArrayLength()
                                && segment == index.ToString(CultureInfo.InvariantCulture)) target = target[index];
                            else throw new DefinitionException(DefinitionDiagnosticCodes.LocalizationTarget);
                        }
                        if (target.ValueKind != JsonValueKind.String) throw new DefinitionException(DefinitionDiagnosticCodes.LocalizationTarget);
                        Text(entry.Value, 4096);
                    }
            }
        }
        if (!document.GetProperty("locales").EnumerateArray().Select(value => value.GetString()).SequenceEqual(locales, StringComparer.Ordinal))
            throw new DefinitionException(DefinitionDiagnosticCodes.LocalesInvalid);
    }

    internal static void ValidateGuidance(JsonElement guidance)
    {
        Only(guidance, "instructions", "links", "searchTerms");
        if (guidance.TryGetProperty("instructions", out var instructions))
        {
            string text = instructions.GetString()!;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 4096
                || text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'))
                || text.Contains("${", StringComparison.Ordinal) || text.Contains("{{", StringComparison.Ordinal)
                || text.Contains("}}", StringComparison.Ordinal)) throw new DefinitionException(DefinitionDiagnosticCodes.GuidanceInvalid);
        }
        if (guidance.TryGetProperty("links", out var links))
        {
            if (links.GetArrayLength() > 4) throw new DefinitionException(DefinitionDiagnosticCodes.GuidanceLimit);
            foreach (JsonElement link in links.EnumerateArray())
            {
                Only(link, "title", "url");
                Text(link.GetProperty("title"), 128);
                PublicUrl(link.GetProperty("url"), fragment: true);
            }
        }
        if (guidance.TryGetProperty("searchTerms", out var terms)) Strings(terms, maximum: 16, textMaximum: 64, nonempty: false);
    }

    private static void PublicUrl(JsonElement value, bool fragment)
    {
        string url = Text(value, 2048);
        if (url.Any(char.IsWhiteSpace) || url.Contains("${", StringComparison.Ordinal) || url.Contains("{{", StringComparison.Ordinal)
            || url.Contains("}}", StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || uri.UserInfo.Length != 0
            || uri.Query.Length != 0 || !fragment && uri.Fragment.Length != 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.PublicUrlInvalid);
    }

    private static void Strings(JsonElement array, int maximum, int textMaximum, bool nonempty)
    {
        if (array.GetArrayLength() > maximum || nonempty && array.GetArrayLength() == 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.MetadataLimit);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement value in array.EnumerateArray())
            if (!seen.Add(Text(value, textMaximum))) throw new DefinitionException(DefinitionDiagnosticCodes.MetadataDuplicate);
    }

    internal static string Text(JsonElement value, int maximum)
    {
        string text = value.GetString() ?? throw new DefinitionException(DefinitionDiagnosticCodes.TextInvalid);
        if (string.IsNullOrWhiteSpace(text) || text.Length > maximum || text.Any(char.IsControl)
            || text.Contains('<', StringComparison.Ordinal) || text.Contains('>', StringComparison.Ordinal))
            throw new DefinitionException(DefinitionDiagnosticCodes.TextInvalid);
        return text;
    }

    internal static void Choice(JsonElement value, string name, params string[] allowed)
    {
        if (!allowed.Contains(value.GetProperty(name).GetString(), StringComparer.Ordinal))
            throw new DefinitionException(DefinitionDiagnosticCodes.VocabularyInvalid);
    }

    internal static void Only(JsonElement value, params string[] allowed)
    {
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Any(property => !allowed.Contains(property.Name, StringComparer.Ordinal)))
            throw new DefinitionException(DefinitionDiagnosticCodes.MemberUnsupported);
    }
}
