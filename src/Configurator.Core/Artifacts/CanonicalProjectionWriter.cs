namespace Configurator.Core.Artifacts;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

internal enum ProjectionStep { Checkpoint, Included, Omitted }

internal static class ProjectionSteps
{
    internal static bool IsIncluded(this ProjectionStep step) => step switch
    {
        ProjectionStep.Included => true,
        ProjectionStep.Omitted => false,
        _ => throw new InvalidOperationException("artifact-projection-result-missing")
    };
}

/// <summary>A pending property is committed only after the projection decides to include its value.</summary>
internal readonly record struct ProjectionTarget(string Path, int Depth, string? PropertyName)
{
    internal ProjectionTarget Property(string name) => Append(suffix: Escape(name), propertyName: name);

    internal ProjectionTarget Index(int index) =>
        Append(suffix: "/" + index.ToString(CultureInfo.InvariantCulture), propertyName: null);

    internal ProjectionTarget Append(string suffix, string? propertyName) =>
        new(Path + suffix, Depth + 1, propertyName);

    internal static string Escape(string name) => "/" + name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
        .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);

    public override string ToString() => nameof(ProjectionTarget);
}

/// <summary>Streams literal and effective values through the same quota and scalar checks.</summary>
internal sealed class CanonicalProjectionWriter(CompositionBudget budget, CancellationToken cancellationToken)
{
    internal void WriteName(Utf8JsonWriter writer, string? propertyName)
    {
        if (propertyName is null) return;
        budget.Scalar(propertyName);
        DefinitionJson.ValidateUtf8Scalar(propertyName);
        writer.WritePropertyName(propertyName);
    }

    internal IEnumerable<ProjectionStep> Write(Utf8JsonWriter writer, JsonElement value, int depth)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return ProjectionStep.Checkpoint;
        budget.Node(depth);
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var members = OrderedMembers(value, CompositionLimits.DefaultMappingEntries);
                writer.WriteStartObject();
                foreach (JsonProperty property in members)
                {
                    WriteName(writer, property.Name);
                    foreach (var step in Write(writer, property.Value, depth + 1)) yield return step;
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                if (value.GetArrayLength() > CompositionLimits.DefaultSequenceEntries)
                    throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
                writer.WriteStartArray();
                foreach (JsonElement element in value.EnumerateArray())
                    foreach (var step in Write(writer, element, depth + 1)) yield return step;
                writer.WriteEndArray();
                break;
            default:
                WriteScalar(writer, value);
                break;
        }
    }

    // Projection objects count included children. Canonical values count all members before writing.
    internal static IEnumerable<JsonProperty> OrderedMembers(JsonElement value, int limit = int.MaxValue)
    {
        if (DefinitionJson.IsStrictlyOrdinalSorted(value, out int count))
        {
            if (count > limit) throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
            return value.EnumerateObject();
        }
        JsonProperty[] sorted = value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
        if (sorted.Length > limit) throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        return CheckDuplicates(sorted);
    }

    private static IEnumerable<JsonProperty> CheckDuplicates(JsonProperty[] sorted)
    {
        string? previous = null;
        foreach (JsonProperty property in sorted)
        {
            if (previous is not null && string.Equals(a: previous, b: property.Name, StringComparison.Ordinal))
                throw new DefinitionException(DefinitionDiagnosticCodes.DuplicateMember);
            previous = property.Name;
            yield return property;
        }
    }

    private void WriteScalar(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                string text = value.GetString()!;
                budget.Scalar(text);
                DefinitionJson.ValidateUtf8Scalar(text);
                writer.WriteStringValue(text);
                break;
            case JsonValueKind.Number:
                string raw = value.GetRawText();
                budget.Scalar(raw);
                writer.WriteRawValue(DefinitionJson.CanonicalizeNumber(value, CompositionKeyPolicy.Exact));
                break;
            case JsonValueKind.True:
                budget.Scalar("true");
                writer.WriteBooleanValue(value: true);
                break;
            case JsonValueKind.False:
                budget.Scalar("false");
                writer.WriteBooleanValue(value: false);
                break;
            case JsonValueKind.Null:
                budget.Scalar("null");
                writer.WriteNullValue();
                break;
            default:
                throw new DefinitionException(DefinitionDiagnosticCodes.ValueInvalid);
        }
    }
}
