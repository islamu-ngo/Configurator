namespace Configurator.Core.Artifacts;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

/// <summary>Copies draft values and records deferred secrets without putting dynamic keys in completion paths.</summary>
internal sealed class DraftProjectionWriter(ArtifactDefinition artifact, DefinitionValidationResult validation,
    CompositionBudget budget, CanonicalProjectionWriter canonical, CancellationToken cancellationToken)
{
    private readonly HashSet<string> _activeRoots = validation.Fields.Where(field => field.IsActive)
        .Select(field => field.Definition.Name).Concat(validation.Values.Keys).ToHashSet(StringComparer.Ordinal);

    internal IEnumerator<ProjectionStep> Copy(DefinitionNode schema, JsonElement? value, string fieldPath,
        ProjectionTarget target, bool secretAncestor, Utf8JsonWriter writer, List<DefinitionDraftCompletion> completions) =>
        CopyField(schema, value, new Location(fieldPath, target, CompletionSource: fieldPath, CompletionOutput: target.Path),
            secretAncestor, writer, completions);

    private readonly record struct Location(string Source, ProjectionTarget Target, string CompletionSource, string CompletionOutput)
    {
        internal Location Property(string name, int? entry)
        {
            string escaped = ProjectionTarget.Escape(name);
            string suffix = entry is null ? escaped : "/@entry/" + entry.Value.ToString(CultureInfo.InvariantCulture);
            return new Location(Source + escaped, Target.Append(suffix: escaped, propertyName: name),
                CompletionSource: CompletionSource + suffix, CompletionOutput: CompletionOutput + suffix);
        }

        internal Location Index(int index)
        {
            string ordinal = "/" + index.ToString(CultureInfo.InvariantCulture);
            return new Location(Source + ordinal, Target.Append(suffix: ordinal, propertyName: null),
                CompletionSource: CompletionSource + ordinal, CompletionOutput: CompletionOutput + ordinal);
        }

        public override string ToString() => nameof(Location);
    }

    private IEnumerator<ProjectionStep> CopyField(DefinitionNode schema, JsonElement? value, Location location,
        bool secretAncestor, Utf8JsonWriter writer, List<DefinitionDraftCompletion> completions)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return ProjectionStep.Checkpoint;
        DefinitionPath source = DefinitionPath.Parse(location.Source);
        if (!IsActive(source))
        {
            yield return ProjectionStep.Omitted;
            yield break;
        }
        bool secret = secretAncestor || FieldDefinition.SensitivityOf(schema) == FieldSensitivity.Secret;
        if (value is { ValueKind: not JsonValueKind.Null } variantValue && schema.Variants.Count > 0)
        {
            DefinitionNode branch = DefinitionValidator.SelectVariant(schema, variantValue)
                ?? throw new DefinitionException(DefinitionDiagnosticCodes.ValueVariant);
            using var child = CopyField(branch, value, location, secret, writer, completions);
            while (child.MoveNext()) yield return child.Current;
            yield break;
        }
        if (!value.HasValue)
        {
            yield return WriteMissing(schema, source, location, secret, writer, completions);
            yield break;
        }

        canonical.WriteName(writer, location.Target.PropertyName);
        foreach (var step in WriteValue(schema, value.Value, location, secret, writer, completions))
            yield return step;
        yield return ProjectionStep.Included;
    }

    private bool IsActive(DefinitionPath source) =>
        (validation.ConfigurationContext is not { } context || context.Includes(source.Segments))
        && (source.Segments.Count == 0 || _activeRoots.Contains(source.Segments[0]));

    private ProjectionStep WriteMissing(DefinitionNode schema, DefinitionPath source, Location location, bool secret,
        Utf8JsonWriter writer, List<DefinitionDraftCompletion> completions)
    {
        if (!secret || !validation.DeferredLocations.Contains(source)) return ProjectionStep.Omitted;
        canonical.WriteName(writer, location.Target.PropertyName);
        budget.Node(location.Target.Depth);
        completions.Add(new(ArtifactId: artifact.Id, FieldPath: location.CompletionSource, OutputPath: location.CompletionOutput));
        if (schema.Type == DefinitionNodeType.Text || artifact.Format is DefinitionArtifactFormat.Dotenv or DefinitionArtifactFormat.Markdown)
            writer.WriteStringValue("");
        else
            writer.WriteNullValue();
        return ProjectionStep.Included;
    }

    private IEnumerable<ProjectionStep> WriteValue(DefinitionNode schema, JsonElement value, Location location,
        bool secret, Utf8JsonWriter writer, List<DefinitionDraftCompletion> completions)
    {
        if (value.ValueKind == JsonValueKind.Null) return canonical.Write(writer, value, location.Target.Depth);
        return schema.Type switch
        {
            DefinitionNodeType.Mapping => WriteMap(schema, value, location, secret, writer, completions),
            DefinitionNodeType.Sequence => WriteSequence(schema, value, location, secret, writer, completions),
            _ => canonical.Write(writer, value, location.Target.Depth)
        };
    }

    private IEnumerable<ProjectionStep> WriteSequence(DefinitionNode schema, JsonElement value, Location location,
        bool secret, Utf8JsonWriter writer, List<DefinitionDraftCompletion> completions)
    {
        budget.Node(location.Target.Depth);
        writer.WriteStartArray();
        int count = 0;
        foreach (JsonElement row in value.EnumerateArray())
        {
            using var child = CopyField(schema.Items!, row, location.Index(count), secret, writer, completions);
            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
            if (!child.Current.IsIncluded()) writer.WriteNullValue();
            if (++count > CompositionLimits.DefaultSequenceEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        }
        writer.WriteEndArray();
    }

    private IEnumerable<ProjectionStep> WriteMap(DefinitionNode schema, JsonElement value, Location location,
        bool secret, Utf8JsonWriter writer, List<DefinitionDraftCompletion> completions)
    {
        budget.Node(location.Target.Depth);
        writer.WriteStartObject();
        int count = 0;
        // The wire order is ordinal. Completion records keep declared fields ahead of dynamic entries.
        List<DefinitionDraftCompletion>? dynamicCompletions = null;
        foreach (var member in Members(schema, value))
        {
            var destination = member.EntryIndex.HasValue && schema.Properties.Count > 0
                ? dynamicCompletions ??= []
                : completions;
            using var child = CopyField(member.Schema, member.Value, location.Property(member.Name, member.EntryIndex),
                secret, writer, destination);
            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
            if (child.Current.IsIncluded())
            {
                if (++count > CompositionLimits.DefaultMappingEntries)
                    throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
            }
            else if (member.EntryIndex.HasValue) budget.Scalar(member.Name);
        }
        if (dynamicCompletions is { Count: > 0 }) completions.AddRange(dynamicCompletions);
        writer.WriteEndObject();
    }

    private readonly record struct Member(string Name, DefinitionNode Schema, JsonElement? Value, int? EntryIndex)
    {
        internal static Member Declared(KeyValuePair<string, DefinitionNode> property, JsonElement source) =>
            new(property.Key, property.Value, source.TryGetProperty(property.Key, out JsonElement value) ? value : null, null);

        public override string ToString() => nameof(Member);
    }

    private static IEnumerable<Member> Members(DefinitionNode schema, JsonElement value)
    {
        if (schema.AdditionalProperties is not { } map)
        {
            foreach (var property in schema.Properties) yield return Member.Declared(property, value);
            yield break;
        }
        if (schema.Properties.Count == 0 && DefinitionJson.IsStrictlyOrdinalSorted(value, out _))
        {
            int index = 0;
            foreach (JsonProperty property in value.EnumerateObject())
                yield return new Member(property.Name, map, property.Value, index++);
            yield break;
        }

        foreach (var member in MergeMembers(schema, value, DynamicEntries(schema, value, map))) yield return member;
    }

    private static IEnumerable<Member> MergeMembers(DefinitionNode schema, JsonElement value, List<Member> entries)
    {
        using var declared = schema.Properties.GetEnumerator();
        bool hasDeclared = declared.MoveNext();
        int mapIndex = 0;
        while (hasDeclared || mapIndex < entries.Count)
        {
            if (hasDeclared && (mapIndex >= entries.Count ||
                StringComparer.Ordinal.Compare(x: declared.Current.Key, y: entries[mapIndex].Name) < 0))
            {
                var property = declared.Current;
                hasDeclared = declared.MoveNext();
                yield return Member.Declared(property, value);
            }
            else yield return entries[mapIndex++];
        }
    }

    private static List<Member> DynamicEntries(DefinitionNode schema, JsonElement value, DefinitionNode map)
    {
        var entries = new List<Member>();
        bool sorted = true;
        string? previous = null;
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (schema.Properties.ContainsKey(property.Name)) continue;
            if (previous is not null && string.CompareOrdinal(strA: previous, strB: property.Name) >= 0)
                sorted = false;
            previous = property.Name;
            entries.Add(new Member(property.Name, map, property.Value, entries.Count));
        }
        if (!sorted) entries.Sort(static (left, right) => StringComparer.Ordinal.Compare(x: left.Name, y: right.Name));
        return entries;
    }
}
