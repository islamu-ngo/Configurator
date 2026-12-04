namespace Configurator.Core.Definitions;

using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Composition;
using Configurator.Core.Secrets;

using static Configurator.Core.Definitions.DefinitionValidator;

/// <summary>
/// Borrows values for one private evaluation. Restricted callers own their lifetime; this bridge never
/// publishes an ordinary answer snapshot or validation result containing retained profile values.
/// </summary>
internal sealed record DefinitionEvaluationInput(long InputRevision,
    IReadOnlyDictionary<string, JsonElement> Values, IReadOnlySet<DefinitionPath> Omitted)
{
    internal DefinitionEvaluationInput(AnswerSnapshot answers) : this(
        answers.InputRevision, answers.Values, answers.Omitted)
    { }
}

internal static class DefinitionValidationSession
{
    private static readonly IReadOnlySet<string> EmptyUnknownSet = new HashSet<string>(0, StringComparer.Ordinal);

    internal static ValueTask<DefinitionValidationResult> RunAsync(PreparationDefinition definition, AnswerSnapshot answers,
        bool draft, CancellationToken cancellationToken, DefinitionImportEvidence? observations = null,
        DefinitionImportWork? work = null, Func<DefinitionDiagnostic, ValueTask>? diagnosticObserved = null,
        DefinitionConfigurationContext? scopeObservation = null, CompositionBudget? sharedBudget = null,
        CooperativeYieldGate? yieldGate = null)
    {
        ArgumentNullException.ThrowIfNull(answers);
        return RunAsync(definition, new DefinitionEvaluationInput(answers), draft, cancellationToken,
            observations, work, diagnosticObserved, scopeObservation, sharedBudget, yieldGate);
    }

    internal static async ValueTask<DefinitionValidationResult> RunAsync(PreparationDefinition definition, DefinitionEvaluationInput answers,
        bool draft, CancellationToken cancellationToken, DefinitionImportEvidence? observations = null,
        DefinitionImportWork? work = null, Func<DefinitionDiagnostic, ValueTask>? diagnosticObserved = null,
        DefinitionConfigurationContext? scopeObservation = null, CompositionBudget? sharedBudget = null,
        CooperativeYieldGate? yieldGate = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        if (scopeObservation is null)
            DefinitionArtifactComposer.ObservePreparation("ValidationStarted");
#endif
        DefinitionNode rootSchema = definition.Configuration;
        if (rootSchema.Discriminator is { } discriminator)
        {
            if (!answers.Values.TryGetValue(discriminator, out JsonElement selection) ||
                DiscriminatedBranch(rootSchema, selection) is not { } branch)
            {
                var diagnostic = new DefinitionDiagnostic(observations?.State(DefinitionPath.FromSegments([discriminator])) ==
                    DefinitionImportObservationState.Unobserved ? "value-unobserved" : "value-variant", "");
                if (diagnosticObserved is not null) await diagnosticObserved(diagnostic);
                return new([], [diagnostic], new(StringComparer.Ordinal));
            }
            rootSchema = branch;
        }
        var rootSensitivity = (FieldSensitivity)Math.Max(
            (int)FieldDefinition.SensitivityOf(definition.Configuration), (int)FieldDefinition.SensitivityOf(rootSchema));
        IReadOnlyList<FieldDefinition> rootFields = ReferenceEquals(rootSchema, definition.Configuration) ? definition.Fields
            : Array.AsReadOnly(rootSchema.Properties.Select(property => new FieldDefinition(property.Key, property.Value,
                rootSchema.RequiredSet.Contains(property.Key), rootSensitivity)).ToArray());
        var effective = new Dictionary<string, JsonElement>(rootFields.Count, StringComparer.Ordinal);
        var diagnostics = new List<DefinitionDiagnostic>(Math.Min(rootFields.Count, 64));
        var states = new Dictionary<string, FieldState>(rootFields.Count, StringComparer.Ordinal);
        var nodes = new List<DefinitionNodeState>(rootFields.Count);
        var constraints = new List<(DefinitionNode Schema, string FieldId, DefinitionPath Path,
            DefinitionCorrectionLocation Correction)>();
        var emptyRootLocation = new DefinitionCorrectionLocation(answers.InputRevision, []);
        var deferred = new HashSet<string>(StringComparer.Ordinal);
        var deferredLocations = new HashSet<DefinitionPath>();
        var unresolved = new HashSet<string>(StringComparer.Ordinal);
        // Top-level members whose entire value is deferred, and nested values whose decision is still open. Nested
        // causes stay at path granularity so they never make an answered sibling undecided.
        var rootDeferred = new HashSet<string>(StringComparer.Ordinal);
        var nestedDeferred = new HashSet<DefinitionPath>();
        var unresolvedLocations = new HashSet<DefinitionPath>();
        var invalidControllers = new HashSet<string>(StringComparer.Ordinal);
        var invalidLocations = new HashSet<DefinitionPath>();
        var uncertainLocations = new HashSet<DefinitionPath>(Math.Min(rootFields.Count, 64));
        var fields = new Dictionary<string, FieldDefinition>(rootFields.Count, StringComparer.Ordinal);
        foreach (FieldDefinition rootField in rootFields)
            fields.Add(rootField.Name, rootField);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        (string Name, JsonObject Value)? currentRoot = null;
        (string Name, MappingState Value)? currentRootState = null;
        CompositionBudget budget = sharedBudget ?? new(CompositionLimits.Default);
        var missing = new List<(string Root, string Id, string[] Path, DefinitionLocationSegment[] Correction)>(Math.Min(rootFields.Count, 64));
        DefinitionConfigurationContext? configurationContext = null;
        try
        {
            configurationContext = scopeObservation ?? DefinitionScopeResolver.Resolve(definition, answers, budget, cancellationToken);
            if (configurationContext is { IsReady: false }) await Emit(new("deployment-context", ""));
            if (configurationContext is { HasUnresolvedDependencies: true }) await Emit(new("scope-dependency-unresolved", ""));
            if (rootSchema.AdditionalProperties is null && answers.Values.Keys.Any(name => !fields.ContainsKey(name)))
                await Emit(new("field-unknown", ""));
            if (configurationContext is not null && scopeObservation is null)
                foreach ((string name, JsonElement value) in answers.Values)
                    if (fields.TryGetValue(name, out FieldDefinition? field)) await CheckStructure(field.Node, value, field.Id, 1);
            foreach (DefinitionPath omission in answers.Omitted)
            {
                DefinitionNode current = rootSchema;
                for (int index = 0; index < omission.Segments.Count; index++)
                {
                    if (current.Type == DefinitionNodeType.Mapping &&
                        current.Properties.TryGetValue(omission.Segments[index], out DefinitionNode? child))
                        current = child;
                    else if (current.Type == DefinitionNodeType.Sequence && omission.TryGetArrayIndex(index, out int row) &&
                        row < CompositionLimits.DefaultSequenceEntries) current = current.Items!;
                    else if (current.Type == DefinitionNodeType.Mapping && current.AdditionalProperties is { } map)
                        current = map;
                    else { await Emit(new("answer-omission", "")); break; }
                }
            }
            foreach (FieldDefinition field in rootFields) await Activate(field);
            if (rootSchema.AdditionalProperties is { } rootMap)
            {
                int entry = 0;
                foreach ((string name, JsonElement supplied) in answers.Values)
                {
                    if (fields.ContainsKey(name)) continue;
                    if (observations is null && work is null)
                    {
                        var resolved = await ResolveElementAsync(rootMap, supplied, true, [name], "",
                            ["@entry", entry.ToString(CultureInfo.InvariantCulture)], true, true, rootSensitivity,
                            correction: [DefinitionLocationSegment.MapEntry(entry)]);
                        if (resolved.Present) effective.Add(name, resolved.Modified ? resolved.Value : resolved.Value.Clone());
                    }
                    else
                    {
                        var resolved = await Resolve(rootMap, JsonNode.Parse(supplied.GetRawText()), true, [name], "",
                            ["@entry", entry.ToString(CultureInfo.InvariantCulture)], true, true, rootSensitivity,
                            correction: [DefinitionLocationSegment.MapEntry(entry)]);
                        if (resolved.Present) effective.Add(name, await ElementAsync(resolved.Value, work));
                    }
                    entry++;
                }
            }
            await SettleRequirements();
            TrackConstraints(definition.Configuration, "", [], []);
            if (!ReferenceEquals(rootSchema, definition.Configuration)) TrackConstraints(rootSchema, "", [], []);
            await CheckConstraints();
            bool rootComplete = observations is null || observations.Complete(DefinitionPath.Parse(""));
            if (!rootComplete && (rootSchema.Keywords.TryGetProperty("minProperties", out _) ||
                rootSchema.Keywords.TryGetProperty("maxProperties", out _)))
                await Emit(new("value-partially-observed", ""));
            if (scopeObservation is null && !PropertyCountValid(rootSchema, effective.Count, rootComplete))
                await Emit(new("value-invalid", ""));
            if (scopeObservation is null)
                DefinitionArtifactComposer.ObservePreparation("ValidationCompleted", draft: draft);
            return new(rootFields.Select(field => states[field.Name]), diagnostics, effective, deferred, unresolved, nodes,
                deferredLocations, configurationContext, uncertainLocations.Concat(invalidLocations).Concat(deferredLocations).ToHashSet(),
                unresolvedLocations);
        }
        catch (CompositionException)
        {
            if (diagnosticObserved is not null) await diagnosticObserved(new("validation-limit", ""));
            return new([], [new("validation-limit", "")], new(StringComparer.Ordinal));
        }
        catch (DefinitionException exception) when (exception.Code == "path-limit")
        {
            if (diagnosticObserved is not null) await diagnosticObserved(new("validation-limit", ""));
            return new([], [new("validation-limit", "")], new(StringComparer.Ordinal));
        }

        async ValueTask Emit(DefinitionDiagnostic diagnostic)
        {
            diagnostics.Add(diagnostic);
            if (diagnosticObserved is not null) await diagnosticObserved(diagnostic);
        }

        void TrackConstraints(DefinitionNode schema, string fieldId, string[] location, DefinitionLocationSegment[] correction)
        {
            if (schema.Constraints.Count != 0)
                constraints.Add((schema, fieldId, DefinitionPath.FromSegments(location),
                    new(answers.InputRevision, correction)));
        }

        async ValueTask CheckConstraints()
        {
            if (constraints.Count == 0) return;
            IReadOnlySet<string> unknown = CreateUnknownSet();
            IReadOnlySet<DefinitionPath> undecided = unresolvedLocations.Concat(nestedDeferred).Concat(uncertainLocations).ToHashSet();
            foreach (var (schema, fieldId, path, correction) in constraints)
            {
                if (path.Segments.Count > 0 && (!TryRead(path, out JsonElement container)
                    || container.ValueKind != JsonValueKind.Object)) continue;
                int itemDepth = -1;
                for (int i = 0; i < correction.Segments.Count; i++)
                    if (correction.Segments[i].Kind is DefinitionLocationSegmentKind.ArrayRow or DefinitionLocationSegmentKind.MapEntry)
                        itemDepth = i + 1;
                DefinitionPath? itemPath = itemDepth < 0 ? null : DefinitionPath.FromSegments(path.Segments.Take(itemDepth));
                JsonElement? item = itemPath is not null && TryRead(itemPath, out var itemValue) ? itemValue : null;
                foreach (DefinitionConstraint constraint in schema.Constraints)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    budget.Node(1);
                    if (work is not null) await work.ValidationAsync();
                    if (yieldGate is not null) await yieldGate.StepAsync();
                    if (constraint.When is { } guard && await EvaluateSettled(guard) != true) continue;
                    if (await EvaluateSettled(constraint.Assertion) != false) continue;
                    var targets = new List<DefinitionCorrectionLocation>(constraint.Targets.Count);
                    foreach (DefinitionPath target in constraint.Targets)
                    {
                        DefinitionNode current = rootSchema;
                        var segments = new List<DefinitionLocationSegment>(target.Segments.Count);
                        foreach (string segment in target.Segments)
                        {
                            if (current.Properties.TryGetValue(segment, out DefinitionNode? child))
                            {
                                current = child;
                                segments.Add(DefinitionLocationSegment.Property(segment));
                            }
                            else if (current.Items is { } row && int.TryParse(segment, NumberStyles.None,
                                CultureInfo.InvariantCulture, out int index) && index < CompositionLimits.DefaultSequenceEntries)
                            {
                                current = row;
                                segments.Add(DefinitionLocationSegment.ArrayRow(index));
                            }
                            else break;
                        }
                        if (segments.Count == target.Segments.Count) targets.Add(new(answers.InputRevision, segments));
                    }
                    await Emit(new DefinitionDiagnostic("constraint-failed", fieldId, correction)
                    {
                        ConstraintId = constraint.Id,
                        Severity = constraint.Severity,
                        Targets = targets.AsReadOnly()
                    });
                    if (constraint.Severity == DefinitionDiagnosticSeverity.Error && path.Segments.Count > 0
                        && states.TryGetValue(path.Segments[0], out FieldState? state))
                        states[path.Segments[0]] = new(state.Definition, state.IsActive, state.IsRequired, state.IsProvided, true);
                }

                ValueTask<bool?> EvaluateSettled(JsonElement predicate) =>
                    EvaluateConditionAsync(predicate, effective, unknown, item, itemLocation: itemPath,
                        observations: observations, work: work, invalidLocations: invalidLocations,
                        unresolvedLocations: undecided, deferredLocations: deferredLocations, budget: budget);
            }

            bool TryRead(DefinitionPath path, out JsonElement value)
            {
                if (!effective.TryGetValue(path.Segments[0], out value)) return false;
                for (int i = 1; i < path.Segments.Count; i++)
                {
                    if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(path.Segments[i], out value)) continue;
                    if (value.ValueKind == JsonValueKind.Array && path.TryGetArrayIndex(i, out int index)
                        && index < value.GetArrayLength()) { value = value[index]; continue; }
                    return false;
                }
                return true;
            }
        }

        async ValueTask Activate(FieldDefinition field)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (work is not null) await work.VisitAsync();
            if (states.ContainsKey(field.Name)) return;
            if (!visiting.Add(field.Name)) throw new DefinitionException("activation-cycle");
            foreach (string dependency in await SchemaReferencesAsync(field.Node, "root", work))
                if (dependency != field.Name && fields.TryGetValue(dependency, out FieldDefinition? controller)) await Activate(controller);
            bool inScope = InScope([field.Name]);
            bool? applies = field.ActiveWhen is { } condition ? await Evaluate(condition, Unknown()) : true;
            if (applies is null && inScope)
            {
                unresolved.Add(field.Name);
                uncertainLocations.Add(DefinitionPath.FromSegments([field.Name]));
            }
            bool active = applies == true && inScope;
            bool supplied = answers.Values.TryGetValue(field.Name, out JsonElement source);
            int before = diagnostics.Count;
            if (observations is null && work is null &&
                field.Node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) &&
                field.Node.Variants.Count == 0)
            {
                if (yieldGate is not null) await yieldGate.StepAsync();
                ResolveRootScalar(field, source, supplied, active, active && field.Required);
            }
            else if (observations is null && work is null)
            {
                var resolved = await ResolveElementAsync(field.Node, supplied ? source : null, supplied, [field.Name],
                    field.Id, [], active, active && field.Required, rootSensitivity);
                currentRootState = null;
                if (active && resolved.Present) effective.Add(field.Name, resolved.Modified ? resolved.Value : resolved.Value.Clone());
                states.Add(field.Name, new(field, active, active && field.Required, active && resolved.Present, diagnostics.Count != before));
            }
            else
            {
                JsonNode? value = supplied ? JsonNode.Parse(source.GetRawText()) : null;
                var resolved = await Resolve(field.Node, value, supplied, [field.Name], field.Id, [], active,
                    active && field.Required, rootSensitivity);
                currentRoot = null;
                if (active && resolved.Present) effective.Add(field.Name, await ElementAsync(resolved.Value, work));
                states.Add(field.Name, new(field, active, active && field.Required, active && resolved.Present, diagnostics.Count != before));
            }
            if (diagnostics.Count != before) invalidControllers.Add(field.Name);
            visiting.Remove(field.Name);
        }

        void ResolveRootScalar(FieldDefinition field, JsonElement scalarElement, bool present, bool active, bool required)
        {
            DefinitionNode schema = field.Node;
            budget.Node(1);
            DefinitionPath? observedPath = null;
            DefinitionPath GetPath() => observedPath ??= DefinitionPath.FromSegments([field.Name]);

            if (!active || (answers.Omitted.Count > 0 && answers.Omitted.Contains(GetPath())))
            {
                present = false;
            }
            else if (!present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
                && metadata.TryGetProperty("initialValue", out JsonElement initial))
            {
                scalarElement = initial;
                present = true;
            }

            var sensitivity = (FieldSensitivity)Math.Max((int)rootSensitivity, (int)FieldDefinition.SensitivityOf(schema));
            bool missingSecret = active && !present && draft && sensitivity == FieldSensitivity.Secret;
            if (missingSecret)
            {
                DefinitionPath path = GetPath();
                deferred.Add(field.Name);
                rootDeferred.Add(field.Name);
                deferredLocations.Add(path);
            }

            if (active && !present && required && !missingSecret)
            {
                uncertainLocations.Add(GetPath());
                missing.Add((field.Name, field.Id, [], []));
            }

            bool valid = true;
            if (active && present)
            {
                effective.Add(field.Name, scalarElement.Clone());
                valid = LocalScalarValueValid(schema, scalarElement);
                if (!valid)
                {
                    invalidLocations.Add(GetPath());
                    IReadOnlyList<string> secretFailures = schema.Secret is { } secret && scalarElement.ValueKind == JsonValueKind.String
                        ? SecretValueValidator.Validate(secret, scalarElement.GetString()!) : [];
                    IReadOnlyList<string> codes = secretFailures.Count != 0 ? secretFailures
                        : FormatInvalid(schema, scalarElement) ? ["format-invalid"] : ["value-invalid"];
                    foreach (string code in codes)
                        diagnostics.Add(new(code, field.Id, emptyRootLocation));
                }
            }

            bool obligation = active && required;
            bool obligationReady = present && valid;
            nodes.Add(new(field.Id, [], active, required, active && present, valid,
                obligation, obligationReady, !present, FieldDefinition.EffectiveSensitivity(schema, rootSensitivity),
                emptyRootLocation));
            states.Add(field.Name, new(field, active, required, active && present, !valid));
        }

        async ValueTask<(bool Present, JsonElement Value, bool Modified, bool Valid)> ResolveElementAsync(
            DefinitionNode schema, JsonElement? value, bool present, string[] location, string fieldId,
            string[] safePath, bool active, bool required, FieldSensitivity inherited,
            MappingState? row = null, HashSet<string>? rowUnknown = null,
            DefinitionLocationSegment[]? correction = null, DefinitionPath? rowLocation = null)
        {
            correction ??= [];
            active &= InScope(location);
            required &= active;
            cancellationToken.ThrowIfCancellationRequested();
            if (work is not null) await work.ValidationAsync();
            if (yieldGate is not null) await yieldGate.StepAsync();
            budget.Node(location.Length);
            DefinitionPath observedPath = DefinitionPath.FromSegments(location);
            int diagnosticsBefore = diagnostics.Count;
            var sensitivity = (FieldSensitivity)Math.Max((int)inherited, (int)FieldDefinition.SensitivityOf(schema));
            bool modified = false;
            if (!active || (answers.Omitted.Count > 0 && answers.Omitted.Contains(observedPath)))
            {
                if (present) modified = true;
                present = false;
            }
            else if (!present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
                && metadata.TryGetProperty("initialValue", out JsonElement initial))
            {
                value = initial;
                present = true;
                modified = true;
            }
            if (active && present && value is { ValueKind: JsonValueKind.Object })
                TrackConstraints(schema, fieldId, location, correction);
            if (active && present && value is { ValueKind: not JsonValueKind.Null } variantCandidate && schema.Variants.Count > 0)
            {
                DefinitionNode? branch = SelectVariant(schema, variantCandidate);
                if (branch is null)
                {
                    invalidLocations.Add(observedPath);
                    await Emit(new("value-variant", fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                    nodes.Add(new(fieldId, safePath, true, required, true, false, required, false, false,
                        FieldDefinition.EffectiveSensitivity(schema, inherited),
                        new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                    return (true, variantCandidate, modified, false);
                }
                var resolvedBranch = await ResolveElementAsync(branch, variantCandidate, true, location, fieldId, safePath,
                    true, required, sensitivity, row, rowUnknown, correction, rowLocation);
                if (resolvedBranch.Valid && !await LocalValueValidAsync(schema, resolvedBranch.Value, true, work))
                {
                    await Emit(new("value-invalid", fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                    return (resolvedBranch.Present, resolvedBranch.Value, modified || resolvedBranch.Modified, false);
                }
                return (resolvedBranch.Present, resolvedBranch.Value, modified || resolvedBranch.Modified, resolvedBranch.Valid);
            }
            int start = nodes.Count;
            nodes.Add(default!);
            bool missingSecret = active && !present && draft && sensitivity == FieldSensitivity.Secret
                && schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
            if (missingSecret)
            {
                deferred.Add(location[0]);
                if (location.Length == 1) rootDeferred.Add(location[0]);
                else nestedDeferred.Add(observedPath);
                deferredLocations.Add(observedPath);
            }
            bool valid = !active || !present;
            if (active && !present && required && !missingSecret)
            {
                uncertainLocations.Add(observedPath);
                missing.Add((location[0], fieldId, safePath, correction));
            }
            JsonElement resolvedElement = default;
            bool containerPresent = active && present && value is { ValueKind: JsonValueKind.Object };
            if (schema.Type == DefinitionNodeType.Mapping)
            {
                MappingState? mapping = containerPresent
                    ? (row is not null && rowLocation is not null && rowLocation.Equals(observedPath) ? row : new MappingState(value!.Value))
                    : null;
                if (row is null && location.Length == 1 && containerPresent) currentRootState = (location[0], mapping!);
                bool childrenValid = true;
                if (containerPresent && schema.AdditionalProperties is null)
                {
                    foreach (JsonProperty member in value!.Value.EnumerateObject())
                    {
                        if (!schema.Properties.ContainsKey(member.Name))
                        {
                            await Emit(new("value-invalid", fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                            childrenValid = false;
                            break;
                        }
                    }
                }
                if (schema.Properties.Count > 0)
                {
                    var resolvedNames = new HashSet<string>(schema.Properties.Count, StringComparer.Ordinal);
                    bool needsLocalUnknown = ReferenceEquals(row, mapping) && rowUnknown is not null
                        || schema.Keywords.TryGetProperty("if", out _)
                        || schema.Keywords.TryGetProperty("dependentRequired", out _);
                    HashSet<string>? localUnknown = ReferenceEquals(row, mapping) && rowUnknown is not null
                        ? rowUnknown : needsLocalUnknown ? new HashSet<string>(StringComparer.Ordinal) : null;
                    foreach (string name in schema.Properties.Keys) await ResolveElementPropertyAsync(name);

                    async ValueTask ResolveElementPropertyAsync(string name)
                    {
                        if (!resolvedNames.Add(name)) return;
                        DefinitionNode childSchema = schema.Properties[name];
                        JsonElement? condition = childSchema.Keywords.TryGetProperty("x-configurator", out var extension)
                            && extension.TryGetProperty("applicableWhen", out var predicate) ? predicate : null;
                        if (row is null)
                        {
                            IReadOnlyList<DefinitionPath> referencePaths = await SchemaReferencePathsAsync(childSchema, work);
                            if (referencePaths.Count > 0)
                            {
                                foreach (string dependency in SiblingDependencies(referencePaths, location, name, schema))
                                    await ResolveElementPropertyAsync(dependency);
                            }
                        }
                        else
                        {
                            foreach (string dependency in await SchemaReferencesAsync(childSchema, "item", work))
                                if (dependency != name && schema.Properties.ContainsKey(dependency))
                                    await ResolveElementPropertyAsync(dependency);
                        }
                        bool? applicable = condition is { } test ? await Evaluate(test, Unknown(),
                            row?.Materialize(), rowUnknown, rowLocation) : true;
                        if (applicable is null && active && InScope(location.Append(name)))
                        {
                            DefinitionPath childPath = DefinitionPath.FromSegments([.. location, name]);
                            uncertainLocations.Add(childPath);
                            localUnknown?.Add(name);
                            unresolvedLocations.Add(childPath);
                        }
                        bool? conditionallyRequired = false;
                        if (containerPresent && applicable == true && extension.ValueKind == JsonValueKind.Object
                            && extension.TryGetProperty("requiredWhen", out JsonElement requirement))
                        {
                            conditionallyRequired = await Evaluate(requirement, Unknown(),
                                row?.Materialize(), rowUnknown, rowLocation);
                            if (conditionallyRequired is null && active && InScope(location.Append(name)))
                            {
                                DefinitionPath childPath = DefinitionPath.FromSegments([.. location, name]);
                                uncertainLocations.Add(childPath);
                                localUnknown?.Add(name);
                                unresolvedLocations.Add(childPath);
                            }
                        }
                        JsonElement childVal = default;
                        bool childPresent = containerPresent && mapping!.TryGet(name, out childVal);
                        bool childRequired = containerPresent && (schema.RequiredSet.Contains(name)
                            || conditionallyRequired == true);
                        var child = await ResolveElementAsync(childSchema, childPresent ? childVal : null, childPresent,
                            [.. location, name], fieldId, [.. safePath, name], containerPresent && applicable == true,
                            childRequired, sensitivity, row, rowUnknown,
                            [.. correction, DefinitionLocationSegment.Property(name)], rowLocation);
                        childrenValid &= child.Valid;
                        if (localUnknown is not null && applicable == true && InScope([.. location, name])
                            && (!child.Valid || childRequired && !child.Present || draft && !child.Present &&
                                FieldDefinition.EffectiveSensitivity(childSchema, sensitivity) == FieldSensitivity.Secret))
                            localUnknown.Add(name);
                        if (containerPresent)
                        {
                            if (!child.Present)
                            {
                                if (childPresent)
                                {
                                    mapping!.Remove(name);
                                    modified = true;
                                }
                            }
                            else if (!childPresent || child.Modified)
                            {
                                mapping!.Set(name, child.Value);
                                modified = true;
                            }
                        }
                    }

                    if (containerPresent && (schema.Keywords.TryGetProperty("if", out _) || schema.Keywords.TryGetProperty("dependentRequired", out _)))
                    {
                        var requiredNames = new HashSet<string>(StringComparer.Ordinal);
                        JsonElement keywords = schema.Keywords;
                        HashSet<string> unknownSet = localUnknown ?? [];
                        if (keywords.TryGetProperty("if", out var guard) && GuardRelevant(keywords, location))
                        {
                            bool? holds = await EvaluateGuardAsync(guard, mapping!.AsDictionary(), unknownSet, null, work, observedPath, invalidLocations);
                            if (holds == true) RequireLocal(keywords.GetProperty("then").GetProperty("required"));
                            else if (holds == false && keywords.TryGetProperty("else", out var alternative))
                                RequireLocal(alternative.GetProperty("required"));
                            else if (holds is null)
                                unresolvedLocations.Add(observedPath);
                        }
                        if (keywords.TryGetProperty("dependentRequired", out var relationships))
                            foreach (JsonProperty dependency in relationships.EnumerateObject())
                                if (unknownSet.Contains(dependency.Name)) unresolvedLocations.Add(observedPath);
                                else if (mapping!.ContainsKey(dependency.Name)) RequireLocal(dependency.Value);
                        foreach (string name in requiredNames)
                        {
                            string[] requiredPath = [.. safePath, name];
                            int nodeIndex = -1;
                            for (int candidate = start + 1; candidate < nodes.Count; candidate++)
                            {
                                if (work is not null) await work.VisitAsync();
                                DefinitionNodeState node = nodes[candidate];
                                if (node.FieldId != fieldId ||
                                    !node.RelativePath.SequenceEqual(requiredPath, StringComparer.Ordinal)) continue;
                                nodeIndex = candidate;
                                break;
                            }
                            if (nodeIndex >= 0)
                            {
                                DefinitionNodeState node = nodes[nodeIndex];
                                if (!node.IsActive) continue;
                                bool hasChildObligation = false;
                                for (int descendantIndex = start + 1; descendantIndex < nodes.Count; descendantIndex++)
                                {
                                    if (work is not null) await work.VisitAsync();
                                    DefinitionNodeState descendant = nodes[descendantIndex];
                                    if (descendant.FieldId == fieldId && descendant.IsObligation &&
                                        descendant.RelativePath.Count > requiredPath.Length &&
                                        descendant.RelativePath.Take(requiredPath.Length).SequenceEqual(requiredPath, StringComparer.Ordinal))
                                    {
                                        hasChildObligation = true;
                                        break;
                                    }
                                }
                                nodes[nodeIndex] = new(node.FieldId, node.RelativePath, node.IsActive, true, node.IsProvided,
                                    node.IsReady, !hasChildObligation, node.IsProvided && node.IsReady, node.IsMissing, node.Sensitivity, node.Location);
                            }
                            if (unknownSet.Contains(name)) continue;
                            if (mapping!.ContainsKey(name)) continue;
                            DefinitionPath childPath = DefinitionPath.FromSegments([.. location, name]);
                            uncertainLocations.Add(childPath);
                            DefinitionNode child = schema.Properties[name];
                            if (draft && FieldDefinition.EffectiveSensitivity(child, sensitivity) == FieldSensitivity.Secret)
                            {
                                deferred.Add(location[0]);
                                nestedDeferred.Add(childPath);
                                deferredLocations.Add(childPath);
                            }
                            else missing.Add((location[0], fieldId, [.. safePath, name],
                                [.. correction, DefinitionLocationSegment.Property(name)]));
                        }
                        void RequireLocal(JsonElement names)
                        {
                            foreach (JsonElement name in names.EnumerateArray())
                                if (InScope([.. location, name.GetString()!])) requiredNames.Add(name.GetString()!);
                        }
                    }
                }
                if (containerPresent && schema.AdditionalProperties is { } mapSchema)
                {
                    int entry = 0;
                    foreach (JsonProperty entryProperty in value!.Value.EnumerateObject())
                    {
                        string name = entryProperty.Name;
                        if (schema.Properties.ContainsKey(name)) continue;
                        budget.Scalar(name);
                        var child = await ResolveElementAsync(mapSchema, entryProperty.Value, true, [.. location, name], fieldId,
                            [.. safePath, "@entry", entry.ToString(CultureInfo.InvariantCulture)], true, true, sensitivity,
                            row, rowUnknown, [.. correction, DefinitionLocationSegment.MapEntry(entry)], rowLocation);
                        childrenValid &= child.Valid;
                        if (!child.Present)
                        {
                            mapping!.Remove(name);
                            modified = true;
                        }
                        else if (child.Modified)
                        {
                            mapping!.Set(name, child.Value);
                            modified = true;
                        }
                        entry++;
                    }
                }
                if (active && present)
                {
                    resolvedElement = containerPresent ? mapping!.Materialize() : value!.Value;
                    valid = childrenValid && await LocalValueValidAsync(schema, resolvedElement, true, work);
                }
            }
            else if (schema.Type == DefinitionNodeType.Sequence && active && present
                && value is { ValueKind: JsonValueKind.Array } arrayValue)
            {
                valid = true;
                int length = arrayValue.GetArrayLength();
                List<(bool Present, JsonElement Value)>? updatedItems = null;
                int index = 0;
                foreach (JsonElement itemElement in arrayValue.EnumerateArray())
                {
                    string ordinal = index.ToString(CultureInfo.InvariantCulture);
                    DefinitionPath itemPath = DefinitionPath.FromSegments([.. location, ordinal]);
                    MappingState? itemRow = itemElement.ValueKind == JsonValueKind.Object ? new MappingState(itemElement) : null;
                    var child = await ResolveElementAsync(schema.Items!, itemElement, true, [.. location, ordinal], fieldId,
                        [.. safePath, ordinal], true, true, sensitivity, itemRow,
                        new(StringComparer.Ordinal), [.. correction, DefinitionLocationSegment.ArrayRow(index)],
                        itemPath);
                    valid &= child.Valid;
                    bool itemChanged = !child.Present || child.Modified;
                    if (itemChanged && updatedItems is null)
                    {
                        updatedItems = new List<(bool Present, JsonElement Value)>(length);
                        int copy = 0;
                        foreach (JsonElement prior in arrayValue.EnumerateArray())
                        {
                            if (copy++ == index) break;
                            updatedItems.Add((true, prior));
                        }
                    }
                    if (updatedItems is not null)
                    {
                        updatedItems.Add((child.Present, child.Present ? child.Value : default));
                    }
                    index++;
                }
                if (updatedItems is not null)
                {
                    modified = true;
                    resolvedElement = MaterializeArray(updatedItems);
                }
                else
                {
                    resolvedElement = arrayValue;
                }
                valid &= await LocalValueValidAsync(schema, resolvedElement, true, work);
                int duplicate = await DuplicateIndexAsync(schema, resolvedElement, work);
                if (duplicate >= 0)
                {
                    JsonElement uniqueBy = schema.Keywords.GetProperty("x-configurator").GetProperty("uniqueBy");
                    await Emit(new("value-duplicate", fieldId, new DefinitionCorrectionLocation(answers.InputRevision,
                        [.. correction, DefinitionLocationSegment.ArrayRow(duplicate),
                         .. DefinitionUniqueKey.Paths(uniqueBy)[0].Segments.Select(DefinitionLocationSegment.Property)])));
                }
            }
            else if (active && present)
            {
                resolvedElement = value!.Value;
                valid = work is null
                    ? LocalScalarValueValid(schema, resolvedElement)
                    : await LocalValueValidAsync(schema, resolvedElement, true, work);
            }
            if (active && present && !valid && !(work is null && schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                ? LocalScalarValueValid(schema, resolvedElement)
                : await LocalValueValidAsync(schema, resolvedElement, true, work)))
                invalidLocations.Add(observedPath);
            if (active && present && !valid && diagnostics.Count == diagnosticsBefore)
            {
                IReadOnlyList<string> secretFailures = schema.Secret is { } secret && resolvedElement.ValueKind == JsonValueKind.String
                    ? SecretValueValidator.Validate(secret, resolvedElement.GetString()!) : [];
                IReadOnlyList<string> codes = secretFailures.Count != 0 ? secretFailures
                    : FormatInvalid(schema, resolvedElement) ? ["format-invalid"] : ["value-invalid"];
                foreach (string code in codes)
                    await Emit(new(code, fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
            }
            bool childObligation = false;
            for (int nodeIndex = start + 1; nodeIndex < nodes.Count; nodeIndex++)
            {
                if (work is not null) await work.VisitAsync();
                if (!nodes[nodeIndex].IsObligation) continue;
                childObligation = true;
                break;
            }
            bool obligation = active && required && (schema.Type != DefinitionNodeType.Mapping || !childObligation);
            bool obligationReady = present && (schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
                ? await LocalValueValidAsync(schema, resolvedElement, true, work) : valid);
            nodes[start] = new(fieldId, safePath, active, required, active && present, valid,
                obligation, obligationReady, !present, FieldDefinition.EffectiveSensitivity(schema, inherited),
                new DefinitionCorrectionLocation(answers.InputRevision, correction));
            return (active && present, resolvedElement, modified, valid);
        }

        async ValueTask<(bool Present, JsonNode? Value, bool Valid)> Resolve(DefinitionNode schema,
            JsonNode? value, bool present, string[] location, string fieldId,
            string[] safePath, bool active, bool required, FieldSensitivity inherited,
            JsonObject? row = null, HashSet<string>? rowUnknown = null,
            DefinitionLocationSegment[]? correction = null, DefinitionPath? rowLocation = null)
        {
            correction ??= [];
            active &= InScope(location);
            required &= active;
            cancellationToken.ThrowIfCancellationRequested();
            if (work is not null) await work.ValidationAsync();
            budget.Node(location.Length);
            DefinitionPath observedPath = DefinitionPath.FromSegments(location);
            bool observed = observations is null || observations.State(observedPath) != DefinitionImportObservationState.Unobserved;
            bool complete = observations is null || observations.Complete(observedPath);
            int start = nodes.Count;
            int diagnosticsBefore = diagnostics.Count;
            var sensitivity = (FieldSensitivity)Math.Max((int)inherited, (int)FieldDefinition.SensitivityOf(schema));
            if (!active || answers.Omitted.Contains(DefinitionPath.FromSegments(location))) present = false;
            else if (observations is null && !present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
                && metadata.TryGetProperty("initialValue", out JsonElement initial))
            {
                value = JsonNode.Parse(initial.GetRawText());
                present = true;
            }
            if (active && present && value is JsonObject) TrackConstraints(schema, fieldId, location, correction);
            if (active && present && value is not null && schema.Variants.Count > 0)
            {
                DefinitionNode? branch = SelectVariant(schema, await ElementAsync(value, work));
                if (branch is null)
                {
                    invalidLocations.Add(observedPath);
                    await Emit(new("value-variant", fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                    nodes.Add(new(fieldId, safePath, true, required, true, false, required, false, false,
                        FieldDefinition.EffectiveSensitivity(schema, inherited),
                        new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                    return (true, value, false);
                }
                var resolvedBranch = await Resolve(branch, value, true, location, fieldId, safePath, true, required, sensitivity,
                    row, rowUnknown, correction, rowLocation);
                if (resolvedBranch.Valid && !await LocalValueValidAsync(schema,
                    await ElementAsync(resolvedBranch.Value, work), complete, work))
                {
                    await Emit(new("value-invalid", fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                    return (resolvedBranch.Present, resolvedBranch.Value, false);
                }
                return resolvedBranch;
            }
            bool missingSecret = active && !present && draft && sensitivity == FieldSensitivity.Secret
                && schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
            if (missingSecret)
            {
                deferred.Add(location[0]);
                if (location.Length == 1) rootDeferred.Add(location[0]);
                else nestedDeferred.Add(DefinitionPath.FromSegments(location));
                deferredLocations.Add(DefinitionPath.FromSegments(location));
            }
            bool valid = !active || !present;
            if (active && required && !observed)
            {
                await Emit(new("value-unobserved", fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
            }
            if (active && !present && required && !missingSecret && observed)
            {
                uncertainLocations.Add(observedPath);
                missing.Add((location[0], fieldId, safePath, correction));
                if (observations is not null && diagnosticObserved is not null)
                    await diagnosticObserved(new("value-required", fieldId,
                        new DefinitionCorrectionLocation(answers.InputRevision, correction)));
            }
            JsonElement resolvedElement = default;
            bool containerPresent = active && present && value is JsonObject;
            if (active && present && !complete && schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                await Emit(new("value-partially-observed", fieldId,
                    new DefinitionCorrectionLocation(answers.InputRevision, correction)));
            if (schema.Type == DefinitionNodeType.Mapping)
            {
                var mapping = value as JsonObject;
                // Root-scoped conditions inside this root object read its partially resolved value, so a nested
                // member can depend on a sibling that admission ordered before it.
                if (row is null && location.Length == 1 && containerPresent) currentRoot = (location[0], mapping!);
                bool childrenValid = true;
                if (containerPresent && schema.AdditionalProperties is null && mapping!.Any(member => !schema.Properties.ContainsKey(member.Key)))
                {
                    await Emit(new("value-invalid", fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                    childrenValid = false;
                }
                var resolvedNames = new HashSet<string>(schema.Properties.Count, StringComparer.Ordinal);
                var localUnknown = ReferenceEquals(row, mapping) && rowUnknown is not null
                    ? rowUnknown : new HashSet<string>(StringComparer.Ordinal);
                if (observations is not null)
                    foreach (string name in schema.Properties.Keys)
                        if (observations.State(DefinitionPath.FromSegments(location.Append(name))) == DefinitionImportObservationState.Unobserved)
                            localUnknown.Add(name);
                foreach (string name in schema.Properties.Keys) await ResolveProperty(name);

                async ValueTask ResolveProperty(string name)
                {
                    if (!resolvedNames.Add(name)) return;
                    DefinitionNode childSchema = schema.Properties[name];
                    JsonElement? condition = childSchema.Keywords.TryGetProperty("x-configurator", out var extension)
                        && extension.TryGetProperty("applicableWhen", out var predicate) ? predicate : null;
                    IEnumerable<string> siblings = row is null
                        ? SiblingDependencies(await SchemaReferencePathsAsync(childSchema, work), location, name, schema)
                        : (await SchemaReferencesAsync(childSchema, "item", work))
                            .Where(dependency => schema.Properties.ContainsKey(dependency) && dependency != name);
                    foreach (string dependency in siblings) await ResolveProperty(dependency);
                    bool? applicable = condition is { } test ? await Evaluate(test, Unknown(),
                        row is null ? null : await ElementAsync(row, work), rowUnknown, rowLocation) : true;
                    if (applicable is null && active && InScope(location.Append(name)))
                    {
                        uncertainLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                        localUnknown.Add(name);
                        if (observations is null) unresolvedLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                        else await Emit(new("condition-unobserved", fieldId, new DefinitionCorrectionLocation(
                            answers.InputRevision, [.. correction, DefinitionLocationSegment.Property(name)])));
                    }
                    // A conditional requirement is decided only for a collected member; its uncertainty is reported
                    // exactly like an undecided applicability condition.
                    bool? conditionallyRequired = false;
                    if (containerPresent && applicable == true && extension.ValueKind == JsonValueKind.Object
                        && extension.TryGetProperty("requiredWhen", out JsonElement requirement))
                    {
                        conditionallyRequired = await Evaluate(requirement, Unknown(),
                            row is null ? null : await ElementAsync(row, work), rowUnknown, rowLocation);
                        if (conditionallyRequired is null && active && InScope(location.Append(name)))
                        {
                            uncertainLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                            localUnknown.Add(name);
                            if (observations is null) unresolvedLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                            else await Emit(new("condition-unobserved", fieldId, new DefinitionCorrectionLocation(
                                answers.InputRevision, [.. correction, DefinitionLocationSegment.Property(name)])));
                        }
                    }
                    bool childPresent = containerPresent && mapping!.ContainsKey(name);
                    JsonNode? childValue = childPresent ? mapping![name] : null;
                    bool childRequired = containerPresent && (schema.RequiredSet.Contains(name)
                        || conditionallyRequired == true);
                    var child = await Resolve(childSchema, childValue, childPresent, [.. location, name], fieldId,
                        [.. safePath, name], containerPresent && applicable == true, childRequired, sensitivity,
                        row, rowUnknown, [.. correction, DefinitionLocationSegment.Property(name)], rowLocation);
                    childrenValid &= child.Valid;
                    if (applicable == true && InScope(location.Append(name)) && (!child.Valid || childRequired && !child.Present || draft && !child.Present &&
                        FieldDefinition.EffectiveSensitivity(childSchema, sensitivity) == FieldSensitivity.Secret))
                        localUnknown.Add(name);
                    if (containerPresent)
                    {
                        if (!child.Present) mapping!.Remove(name);
                        else if (!ReferenceEquals(mapping![name], child.Value)) mapping![name] = child.Value;
                    }
                }
                if (containerPresent)
                {
                    var requiredNames = new HashSet<string>(StringComparer.Ordinal);
                    JsonElement keywords = schema.Keywords;
                    if (keywords.TryGetProperty("if", out var guard) && GuardRelevant(keywords, location))
                    {
                        bool? holds = await EvaluateGuardAsync(guard, mapping!, localUnknown, observations, work, observedPath, invalidLocations);
                        if (holds == true) RequireLocal(keywords.GetProperty("then").GetProperty("required"));
                        else if (holds == false && keywords.TryGetProperty("else", out var alternative))
                            RequireLocal(alternative.GetProperty("required"));
                        else if (holds is null)
                        {
                            if (observations is null) unresolvedLocations.Add(DefinitionPath.FromSegments(location));
                            else await Emit(new("condition-unobserved", fieldId,
                                new DefinitionCorrectionLocation(answers.InputRevision, correction)));
                        }
                    }
                    if (keywords.TryGetProperty("dependentRequired", out var relationships))
                        foreach (JsonProperty dependency in relationships.EnumerateObject())
                            if (localUnknown.Contains(dependency.Name)) unresolvedLocations.Add(DefinitionPath.FromSegments(location));
                            else if (mapping!.ContainsKey(dependency.Name)) RequireLocal(dependency.Value);
                    foreach (string name in requiredNames)
                    {
                        string[] requiredPath = [.. safePath, name];
                        int nodeIndex = -1;
                        for (int candidate = start; candidate < nodes.Count; candidate++)
                        {
                            if (work is not null) await work.VisitAsync();
                            DefinitionNodeState node = nodes[candidate];
                            if (node.FieldId != fieldId ||
                                !node.RelativePath.SequenceEqual(requiredPath, StringComparer.Ordinal)) continue;
                            nodeIndex = candidate;
                            break;
                        }
                        if (nodeIndex >= 0)
                        {
                            DefinitionNodeState node = nodes[nodeIndex];
                            if (!node.IsActive) continue;
                            bool hasChildObligation = false;
                            foreach (DefinitionNodeState descendant in nodes.Skip(start))
                            {
                                if (work is not null) await work.VisitAsync();
                                if (descendant.FieldId == fieldId && descendant.IsObligation &&
                                    descendant.RelativePath.Count > requiredPath.Length &&
                                    descendant.RelativePath.Take(requiredPath.Length).SequenceEqual(requiredPath, StringComparer.Ordinal))
                                {
                                    hasChildObligation = true;
                                    break;
                                }
                            }
                            nodes[nodeIndex] = new(node.FieldId, node.RelativePath, node.IsActive, true, node.IsProvided,
                                node.IsReady, !hasChildObligation, node.IsProvided && node.IsReady, node.IsMissing, node.Sensitivity, node.Location);
                        }
                        if (localUnknown.Contains(name))
                        {
                            if (observations is not null) await Emit(new("value-unobserved", fieldId,
                                new DefinitionCorrectionLocation(answers.InputRevision, [.. correction, DefinitionLocationSegment.Property(name)])));
                            continue;
                        }
                        if (mapping!.ContainsKey(name)) continue;
                        uncertainLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                        DefinitionNode child = schema.Properties[name];
                        if (draft && FieldDefinition.EffectiveSensitivity(child, sensitivity) == FieldSensitivity.Secret)
                        {
                            deferred.Add(location[0]);
                            nestedDeferred.Add(DefinitionPath.FromSegments(location.Append(name)));
                            deferredLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                        }
                        else missing.Add((location[0], fieldId, [.. safePath, name],
                            [.. correction, DefinitionLocationSegment.Property(name)]));
                    }
                    void RequireLocal(JsonElement names)
                    {
                        foreach (JsonElement name in names.EnumerateArray())
                            if (InScope(location.Append(name.GetString()!))) requiredNames.Add(name.GetString()!);
                    }
                }
                if (containerPresent && schema.AdditionalProperties is { } mapSchema)
                {
                    int entry = 0;
                    foreach ((string name, JsonNode? childValue) in mapping!.ToArray())
                    {
                        if (schema.Properties.ContainsKey(name)) continue;
                        budget.Scalar(name);
                        var child = await Resolve(mapSchema, childValue, true, [.. location, name], fieldId,
                            [.. safePath, "@entry", entry.ToString(CultureInfo.InvariantCulture)], true, true, sensitivity,
                            row, rowUnknown, [.. correction, DefinitionLocationSegment.MapEntry(entry)], rowLocation);
                        childrenValid &= child.Valid;
                        if (!ReferenceEquals(mapping![name], child.Value)) mapping[name] = child.Value;
                        entry++;
                    }
                }
                if (active && present)
                {
                    resolvedElement = await ElementAsync(value, work);
                    valid = childrenValid && await LocalValueValidAsync(schema, resolvedElement, complete, work);
                }
            }
            else if (schema.Type == DefinitionNodeType.Sequence && active && present
                && value is JsonArray sequence)
            {
                valid = true;
                for (int index = 0; index < sequence.Count; index++)
                {
                    string ordinal = index.ToString(CultureInfo.InvariantCulture);
                    var child = await Resolve(schema.Items!, sequence[index], true, [.. location, ordinal], fieldId,
                        [.. safePath, ordinal], true, true, sensitivity, sequence[index] as JsonObject,
                        new(StringComparer.Ordinal), [.. correction, DefinitionLocationSegment.ArrayRow(index)],
                        DefinitionPath.FromSegments(location.Append(ordinal)));
                    valid &= child.Valid;
                    if (!child.Present) sequence[index] = null;
                    else if (!ReferenceEquals(sequence[index], child.Value)) sequence[index] = child.Value;
                }
                resolvedElement = await ElementAsync(value, work);
                valid &= await LocalValueValidAsync(schema, resolvedElement, complete, work);
                int duplicate = await DuplicateIndexAsync(schema, resolvedElement, work);
                if (duplicate >= 0)
                {
                    JsonElement uniqueBy = schema.Keywords.GetProperty("x-configurator").GetProperty("uniqueBy");
                    await Emit(new("value-duplicate", fieldId, new DefinitionCorrectionLocation(answers.InputRevision,
                        [.. correction, DefinitionLocationSegment.ArrayRow(duplicate),
                         .. DefinitionUniqueKey.Paths(uniqueBy)[0].Segments.Select(DefinitionLocationSegment.Property)])));
                }
            }
            else if (active && present)
            {
                resolvedElement = await ElementAsync(value, work);
                valid = await LocalValueValidAsync(schema, resolvedElement, complete, work);
            }
            if (active && present && !valid && !await LocalValueValidAsync(schema, resolvedElement, complete, work))
                invalidLocations.Add(observedPath);
            if (active && present && !valid && diagnostics.Count == diagnosticsBefore)
            {
                IReadOnlyList<string> secretFailures = schema.Secret is { } secret && resolvedElement.ValueKind == JsonValueKind.String
                    ? SecretValueValidator.Validate(secret, resolvedElement.GetString()!) : [];
                IReadOnlyList<string> codes = secretFailures.Count != 0 ? secretFailures
                    : FormatInvalid(schema, resolvedElement) ? ["format-invalid"] : ["value-invalid"];
                foreach (string code in codes)
                    await Emit(new(code, fieldId, new DefinitionCorrectionLocation(answers.InputRevision, correction)));
            }
            bool childObligation = false;
            foreach (DefinitionNodeState node in nodes.Skip(start))
            {
                if (work is not null) await work.VisitAsync();
                if (!node.IsObligation) continue;
                childObligation = true;
                break;
            }
            bool obligation = active && required && (schema.Type != DefinitionNodeType.Mapping || !childObligation);
            bool obligationReady = present && (schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
                ? await LocalValueValidAsync(schema, resolvedElement, complete, work) : valid);
            nodes.Insert(start, new(fieldId, safePath, active, required, active && present, valid,
                obligation, obligationReady, !present, FieldDefinition.EffectiveSensitivity(schema, inherited),
                new DefinitionCorrectionLocation(answers.InputRevision, correction)));
            return (active && present, value, valid);
        }

        async ValueTask SettleRequirements()
        {
            var unknown = CreateUnknownSet();
            var relationshipRequired = new HashSet<string>(StringComparer.Ordinal);
            var witnesses = new HashSet<string>(StringComparer.Ordinal);
            await CloseUncertainty();
            foreach (var absent in missing)
            {
                if (work is not null) await work.VisitAsync();
                if (absent.Path.Length > 0 || !unknown.Contains(absent.Root))
                {
                    // A missing nested member leaves only that member undecided, never its answered siblings.
                    if (absent.Path.Length > 0) unresolvedLocations.Add(DefinitionPath.FromSegments([absent.Root, .. absent.Path]));
                    else witnesses.Add(absent.Root);
                    await Emit(new("value-required", absent.Id,
                        new DefinitionCorrectionLocation(answers.InputRevision, absent.Correction)));
                }
            }
            foreach (string name in relationshipRequired)
            {
                if (work is not null) await work.VisitAsync();
                if (observations?.State(DefinitionPath.FromSegments([name])) == DefinitionImportObservationState.Unobserved)
                {
                    await Emit(new("value-unobserved", fields[name].Id));
                    continue;
                }
                if (!effective.ContainsKey(name) && !unknown.Contains(name) && states[name].IsActive)
                {
                    uncertainLocations.Add(DefinitionPath.FromSegments([name]));
                    if (draft && FieldDefinition.EffectiveSensitivity(fields[name].Node) == FieldSensitivity.Secret)
                    {
                        deferred.Add(name);
                        rootDeferred.Add(name);
                    }
                    else
                    {
                        witnesses.Add(name);
                        await Emit(new("value-required", fields[name].Id, emptyRootLocation));
                    }
                }
            }
            unknown.UnionWith(witnesses);
            unknown.UnionWith(rootDeferred);
            await CloseUncertainty();
            var diagnosticFields = new HashSet<string>(diagnostics.Count, StringComparer.Ordinal);
            var diagnosticPaths = new HashSet<(string FieldId, DefinitionPath Path)>(diagnostics.Count);
            foreach (DefinitionDiagnostic diagnostic in diagnostics)
            {
                if (work is not null) await work.VisitAsync();
                diagnosticFields.Add(diagnostic.FieldId);
                diagnosticPaths.Add((diagnostic.FieldId, DefinitionPath.FromSegments(diagnostic.RelativePath)));
            }
            var childObligations = new HashSet<string>(StringComparer.Ordinal);
            foreach (DefinitionNodeState node in nodes)
            {
                if (work is not null) await work.VisitAsync();
                if (node.RelativePath.Count > 0 && node.IsObligation) childObligations.Add(node.FieldId);
            }
            var fieldsById = new Dictionary<string, FieldDefinition>(rootFields.Count, StringComparer.Ordinal);
            foreach (FieldDefinition rootField in rootFields)
                fieldsById.Add(rootField.Id, rootField);
            foreach (FieldDefinition field in rootFields)
            {
                FieldState previous = states[field.Name];
                if (work is not null) await work.VisitAsync();
                bool? applicable = field.ActiveWhen is { } condition ? await Evaluate(condition, unknown) : true;
                bool active = applicable == true && InScope([field.Name]);
                if (applicable is null && InScope([field.Name])) unresolved.Add(field.Name);
                if (!active) effective.Remove(field.Name);
                bool required = active && (field.Required || relationshipRequired.Contains(field.Name));
                states[field.Name] = new(field, active, required, active && previous.IsProvided,
                    diagnosticFields.Contains(field.Id));
            }
            unresolved.UnionWith(unknown.Except(rootDeferred).Except(invalidControllers)
                .Except(observations is null ? [] : witnesses));
            for (int index = 0; index < nodes.Count; index++)
            {
                if (work is not null) await work.VisitAsync();
                DefinitionNodeState node = nodes[index];
                if (node.FieldId.Length == 0) continue;
                FieldState root = states[fieldsById[node.FieldId].Name];
                bool active = root.IsActive && node.IsActive;
                bool required = node.RelativePath.Count == 0 ? root.IsRequired : node.IsRequired;
                bool error = diagnosticPaths.Contains((node.FieldId, DefinitionPath.FromSegments(node.RelativePath)));
                bool rootObligation = required && node.RelativePath.Count == 0 &&
                    (root.Definition.Node.Type != DefinitionNodeType.Mapping ||
                     !childObligations.Contains(node.FieldId));
                nodes[index] = new(node.FieldId, node.RelativePath, active, required, active && node.IsProvided,
                    !error && node.IsReady, active && (node.IsObligation || rootObligation),
                    node.IsObligationReady, node.IsMissing, node.Sensitivity, node.Location);
            }

            async ValueTask CloseUncertainty()
            {
                for (int scan = 0; scan <= fields.Count; scan++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int count = unknown.Count;
                    relationshipRequired.Clear();
                    foreach (FieldDefinition field in rootFields)
                    {
                        if (work is not null) await work.VisitAsync();
                        if (InScope([field.Name]) && field.ActiveWhen is { } condition && await Evaluate(condition, unknown) is null)
                            unknown.Add(field.Name);
                        if (field.RequiredWhen is { } requirement && states[field.Name].IsActive)
                            RequireName(field.Name, await Evaluate(requirement, unknown));
                    }
                    JsonElement keywords = rootSchema.Keywords;
                    if (keywords.TryGetProperty("if", out JsonElement guard))
                    {
                        bool? holds = await EvaluateGuardAsync(guard, effective, unknown, observations, work,
                            DefinitionPath.Parse(""), invalidLocations);
                        Require(keywords.GetProperty("then").GetProperty("required"), holds);
                        if (keywords.TryGetProperty("else", out var alternative))
                            Require(alternative.GetProperty("required"), !holds);
                    }
                    if (keywords.TryGetProperty("dependentRequired", out JsonElement dependencies))
                        foreach (JsonProperty dependency in dependencies.EnumerateObject())
                            Require(dependency.Value, unknown.Contains(dependency.Name) ||
                                invalidControllers.Contains(dependency.Name) ||
                                observations?.State(DefinitionPath.FromSegments([dependency.Name])) == DefinitionImportObservationState.Unobserved
                                    ? null : effective.ContainsKey(dependency.Name));
                    if (unknown.Count == count) return;
                }
                throw new DefinitionException("validation-limit");
            }

            void Require(JsonElement targets, bool? holds)
            {
                if (holds == false) return;
                foreach (JsonElement target in targets.EnumerateArray()) RequireName(target.GetString()!, holds);
            }

            void RequireName(string name, bool? holds)
            {
                if (holds == false || !InScope([name])) return;
                if (holds == true) relationshipRequired.Add(name);
                else if (!effective.ContainsKey(name) && states[name].IsActive) unknown.Add(name);
            }
        }

        bool InScope(IEnumerable<string> location)
        {
            if (configurationContext is not null) return configurationContext.Includes(location);
            if (definition.Deployment is not { } deployment) return true;
            DefinitionPath path = DefinitionPath.FromSegments(location);
            return path.ToPointer() != deployment.RecipePointer && path.ToPointer() != deployment.ScopePointer;
        }

        bool GuardRelevant(JsonElement keywords, string[] location)
        {
            if (configurationContext is null) return true;
            JsonElement guard = keywords.GetProperty("if");
            IEnumerable<string> names = guard.TryGetProperty("required", out var required)
                ? required.EnumerateArray().Select(item => item.GetString()!) : [];
            if (guard.TryGetProperty("properties", out var properties)) names = names.Concat(properties.EnumerateObject().Select(item => item.Name));
            names = names.Concat(keywords.GetProperty("then").GetProperty("required").EnumerateArray().Select(item => item.GetString()!));
            if (keywords.TryGetProperty("else", out var alternative))
                names = names.Concat(alternative.GetProperty("required").EnumerateArray().Select(item => item.GetString()!));
            return names.Any(name => InScope(location.Append(name)));
        }

        async ValueTask CheckStructure(DefinitionNode schema, JsonElement value, string fieldId, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            budget.Node(depth);
            if (schema.Variants.Count > 0)
            {
                DefinitionNode? branch = SelectVariant(schema, value);
                if (branch is not null) await CheckStructure(branch, value, fieldId, depth);
                else await Emit(new("value-variant", fieldId));
                return;
            }
            if (schema.Type == DefinitionNodeType.Mapping && value.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty property in value.EnumerateObject())
                {
                    DefinitionNode? child = schema.Properties.GetValueOrDefault(property.Name) ?? schema.AdditionalProperties;
                    if (child is null) await Emit(new("field-unknown", fieldId));
                    else await CheckStructure(child, property.Value, fieldId, depth + 1);
                }
            if (schema.Type == DefinitionNodeType.Sequence && value.ValueKind == JsonValueKind.Array)
                foreach (JsonElement item in value.EnumerateArray()) await CheckStructure(schema.Items!, item, fieldId, depth + 1);
        }

        IReadOnlySet<string> Unknown()
        {
            if (rootDeferred.Count == 0 && unresolved.Count == 0 && (observations is not null || invalidControllers.Count == 0))
                return EmptyUnknownSet;
            return CreateUnknownSet();
        }

        HashSet<string> CreateUnknownSet() => rootDeferred.Concat(unresolved)
            .Concat(observations is null ? invalidControllers : []).ToHashSet(StringComparer.Ordinal);

        async ValueTask<bool?> Evaluate(JsonElement condition, IReadOnlySet<string> unknown, JsonElement? item = null,
            IReadOnlySet<string>? itemUnknown = null, DefinitionPath? itemLocation = null)
        {
            IReadOnlyDictionary<string, JsonElement> values = effective;
            if (currentRootState is { } ownerState && !effective.ContainsKey(ownerState.Name)
                && ScopedReferences(condition, "root").Contains(ownerState.Name, StringComparer.Ordinal))
            {
                values = new Dictionary<string, JsonElement>(effective, StringComparer.Ordinal)
                {
                    [ownerState.Name] = ownerState.Value.Materialize()
                };
            }
            else if (currentRoot is { } owner && !effective.ContainsKey(owner.Name)
                && ScopedReferences(condition, "root").Contains(owner.Name, StringComparer.Ordinal))
            {
                values = new Dictionary<string, JsonElement>(effective, StringComparer.Ordinal)
                {
                    [owner.Name] = await ElementAsync(owner.Value, work)
                };
            }
            IReadOnlySet<DefinitionPath> undecided = nestedDeferred.Count == 0 ? unresolvedLocations
                : unresolvedLocations.Concat(nestedDeferred).ToHashSet();
            return await EvaluateConditionAsync(condition, values, unknown, item, itemUnknown, itemLocation: itemLocation,
                observations: observations, work: work, invalidLocations: invalidLocations, unresolvedLocations: undecided, budget: budget);
        }
    }

    private static JsonElement MaterializeArray(List<(bool Present, JsonElement Value)> items)
    {
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            for (int index = 0; index < items.Count; index++)
            {
                if (items[index].Present) items[index].Value.WriteTo(writer);
                else writer.WriteNullValue();
            }
            writer.WriteEndArray();
        }
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private sealed class MappingState(JsonElement original)
    {
        private Dictionary<string, (bool Present, JsonElement Value)>? _changes;
        private JsonElement? _materialized;

        internal bool TryGet(string name, out JsonElement value)
        {
            if (_changes is not null && _changes.TryGetValue(name, out (bool Present, JsonElement Value) changed))
            {
                value = changed.Value;
                return changed.Present;
            }
            return original.TryGetProperty(name, out value);
        }

        internal bool ContainsKey(string name) => TryGet(name, out _);

        internal void Remove(string name)
        {
            if (!TryGet(name, out _)) return;
            (_changes ??= new Dictionary<string, (bool Present, JsonElement Value)>(StringComparer.Ordinal))[name] = (false, default);
            _materialized = null;
        }

        internal void Set(string name, JsonElement value)
        {
            (_changes ??= new Dictionary<string, (bool Present, JsonElement Value)>(StringComparer.Ordinal))[name] = (true, value);
            _materialized = null;
        }

        internal JsonElement Materialize()
        {
            if (_changes is null) return original;
            if (_materialized is { } cached) return cached;
            using var buffer = new ZeroingByteBufferWriter();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                var written = new HashSet<string>(StringComparer.Ordinal);
                foreach (JsonProperty property in original.EnumerateObject())
                {
                    if (_changes.TryGetValue(property.Name, out (bool Present, JsonElement Value) changed))
                    {
                        written.Add(property.Name);
                        if (!changed.Present) continue;
                        writer.WritePropertyName(property.Name);
                        changed.Value.WriteTo(writer);
                    }
                    else
                    {
                        writer.WritePropertyName(property.Name);
                        property.Value.WriteTo(writer);
                    }
                }
                foreach ((string name, (bool Present, JsonElement Value) changed) in _changes)
                {
                    if (!changed.Present || !written.Add(name)) continue;
                    writer.WritePropertyName(name);
                    changed.Value.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
            JsonElement cloned = document.RootElement.Clone();
            _materialized = cloned;
            return cloned;
        }

        internal JsonElementMappingView AsDictionary() => new(this);

        internal List<KeyValuePair<string, JsonElement>> EnumerateEntries()
        {
            JsonElement current = Materialize();
            var entries = new List<KeyValuePair<string, JsonElement>>();
            foreach (JsonProperty property in current.EnumerateObject())
                entries.Add(new KeyValuePair<string, JsonElement>(property.Name, property.Value));
            return entries;
        }
    }

    private sealed class JsonElementMappingView(MappingState state) : IReadOnlyDictionary<string, JsonElement>
    {
        public JsonElement this[string key] => state.TryGet(key, out JsonElement value)
            ? value : throw new KeyNotFoundException();
        public IEnumerable<string> Keys => state.EnumerateEntries().Select(entry => entry.Key);
        public IEnumerable<JsonElement> Values => state.EnumerateEntries().Select(entry => entry.Value);
        public int Count => state.EnumerateEntries().Count;
        public bool ContainsKey(string key) => state.ContainsKey(key);
        public bool TryGetValue(string key, out JsonElement value) => state.TryGet(key, out value);
        public IEnumerator<KeyValuePair<string, JsonElement>> GetEnumerator() => state.EnumerateEntries().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
