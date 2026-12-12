namespace Configurator.Core.Artifacts;

using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using Configurator.Core.Environment;

internal static class DefinitionArtifactSerializer
{
    internal static byte[] WriteDotenv(JsonElement value, ArtifactDefinition artifact, DefinitionNode configuration,
        bool draft, IReadOnlyList<DefinitionDraftCompletion> completions, CancellationToken cancellationToken)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
        var entries = new List<DotenvEntry>();
        JsonElement members = artifact.Projection.GetProperty("members");
        var budget = new CompositionBudget(CompositionLimits.Default);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            JsonElement binding = members.GetProperty(property.Name);
            string text = DotenvCompoundValue.IsEncoded(binding)
                ? EncodeCompound(binding, property, configuration, draft, completions, budget, cancellationToken)
                : RenderScalar(property.Value);
            bool placeholder = draft && text.Length == 0;
            entries.Add(new(key: property.Name, value: placeholder ? null : text,
                placeholder ? DotenvEntryKind.EmptyPlaceholder : DotenvEntryKind.LocalHumanValue, isSecret: true, DotenvProvenance.UserInput));
        }
        DotenvRenderResult rendered = DotenvCodec.Render(new DotenvDocument(entries), finalNewline: true, artifact.EnvironmentDialect!.Value,
            draft ? DotenvPurpose.TemplatePlaceholders : DotenvPurpose.EditableValues);
        if (!rendered.Succeeded) throw new DefinitionException(DefinitionDiagnosticCodes.DotenvValue);
        return rendered.Bytes.ToArray();
    }

    private static string EncodeCompound(JsonElement binding, JsonProperty property, DefinitionNode configuration,
        bool draft, IReadOnlyList<DefinitionDraftCompletion> completions, CompositionBudget budget,
        CancellationToken cancellationToken)
    {
        string outputPath = "/" + property.Name;
        if (draft && completions.Any(item => item.OutputPath == outputPath ||
            item.OutputPath.StartsWith(outputPath + "/", StringComparison.Ordinal)))
            throw new DefinitionException(DefinitionDiagnosticCodes.DraftDependencyUnresolved);
        var path = DefinitionPath.Parse(binding.GetProperty("reference").GetProperty("path").GetString()!);
        DefinitionNode schema = DefinitionImportProjection.SourceNode(configuration, path, out _, out _)
            ?? throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
        return DotenvCompoundValue.Encode(binding, schema, property.Value, budget, cancellationToken);
    }

    private static string RenderScalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null =>
            throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape),
        JsonValueKind.String => value.GetString()!,
        _ => value.GetRawText()
    };

    private static bool IsYamlContainer(JsonElement child) =>
        child.ValueKind == JsonValueKind.Object && child.EnumerateObject().Any()
        || child.ValueKind == JsonValueKind.Array && child.GetArrayLength() > 0;

    internal static byte[] WriteYaml(JsonElement value)
    {
        var result = new StringBuilder();
        Write(value, 0);
        return Encoding.UTF8.GetBytes(result.ToString());
        void Write(JsonElement node, int indent)
        {
            if (node.ValueKind == JsonValueKind.Object && node.EnumerateObject().Any())
            {
                foreach (JsonProperty property in node.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal))
                {
                    result.Append(' ', indent).Append(JsonSerializer.Serialize(property.Name, CoreJsonContext.Default.String)).Append(':');
                    Child(property.Value, indent);
                }
            }
            else if (node.ValueKind == JsonValueKind.Array && node.GetArrayLength() > 0)
            {
                foreach (JsonElement child in node.EnumerateArray())
                {
                    result.Append(' ', indent).Append('-');
                    Child(child, indent);
                }
            }
            else result.Append(' ', indent).Append(node.GetRawText()).Append('\n');
        }
        void Child(JsonElement child, int indent)
        {
            if (IsYamlContainer(child))
            {
                result.Append('\n');
                Write(child, indent + 2);
            }
            else result.Append(' ').Append(child.GetRawText()).Append('\n');
        }
    }

    internal static byte[] WriteMarkdown(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array
            || value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
            throw new DefinitionException(DefinitionDiagnosticCodes.MarkdownShape);
        var output = new StringBuilder();
        foreach (JsonElement item in value.EnumerateArray())
        {
            foreach (char character in item.GetString()!)
            {
                if ("\\`*_{}[]()#+-.!|><&".Contains(character, StringComparison.Ordinal)) output.Append('\\');
                if (character != '\r') output.Append(character);
            }
        }
        return Encoding.UTF8.GetBytes(output.ToString());
    }
}
