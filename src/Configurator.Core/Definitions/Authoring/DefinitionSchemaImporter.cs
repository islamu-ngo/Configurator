using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Core.Definitions.Authoring;

/// <summary>Translates a closed JSON Schema subset without granting reference, filesystem or network authority.</summary>
public static class DefinitionSchemaImporter
{
    internal const int MaximumBytes = 4 * 1024 * 1024;

    /// <summary>Imports supplied bounded public documents, refusing unsupported assertions and unacknowledged domain differences.</summary>
    public static DefinitionSchemaImportResult Import(ReadOnlyMemory<byte> schema,
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>>? localReferences = null,
        bool acceptBoundedSemantics = false)
    {
        try
        {
            var documents = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            int bytes = schema.Length;
            int nodes = 0;
            documents.Add("", Parse(schema, ref nodes));
            foreach ((string name, ReadOnlyMemory<byte> content) in (localReferences ?? new Dictionary<string, ReadOnlyMemory<byte>>()).OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (!IsLocalName(name) || documents.Count >= 64 || content.Length > MaximumBytes - bytes)
                    throw new DefinitionSchemaImportException("schema-reference-bound");
                bytes += content.Length;
                documents.Add(name, Parse(content, ref nodes));
            }
            return Translate(documents, acceptBoundedSemantics);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException or OverflowException)
        {
            // Containment reason: Convert parse and document-shape failures before import into a single bounded schema diagnostic.
            throw new DefinitionSchemaImportException("schema-document-invalid");
        }
        catch (DefinitionException) { throw new DefinitionSchemaImportException("schema-document-invalid"); }
    }

    private static DefinitionSchemaImportResult Translate(Dictionary<string, JsonElement> documents, bool acceptBoundedSemantics)
    {
        var context = new DefinitionSchemaImportContext(documents);
        var importer = new DefinitionSchemaFieldImporter(context);
        try
        {
            JsonObject configuration = importer.Import(documents[""]);
            VerifyAdmission(configuration, context);
            if (!acceptBoundedSemantics && context.Transformations.Any(item =>
                item.Code is "schema-numeric-bounded-domain" or "schema-nullable-variant-domain"))
                throw new DefinitionSchemaImportException("schema-bounded-semantics-required");
            return new(JsonSerializer.SerializeToElement(configuration), context.Transformations);
        }
        catch (DefinitionSchemaImportException exception)
        {
            if (exception.Code != "schema-bounded-semantics-required"
                && !context.Transformations.Any(item => item.Classification == "unsupported"))
                context.Report(classification: "unsupported", code: exception.Code, document: "", location: "");
            throw new DefinitionSchemaImportException(exception.Code, context.Transformations);
        }
    }

    private static void VerifyAdmission(JsonObject configuration, DefinitionSchemaImportContext context)
    {
        // Compile through the ordinary Core admission path rather than duplicating its semantic evaluator.
        var source = new JsonObject
        {
            ["$schema"] = DefinitionAuthoringCodec.SchemaId,
            ["identity"] = new JsonObject { ["familyId"] = "69cdb122-41d2-4fab-9b82-7929a889c726", ["revision"] = 1 },
            ["project"] = new JsonObject { ["id"] = "schema.import", ["name"] = "Schema import" },
            ["applicationVersions"] = new JsonArray("1.0.0"),
            ["configuration"] = configuration.DeepClone(),
            ["outputs"] = new JsonObject { ["config.json"] = new JsonObject { ["format"] = "json" } }
        };
        try { _ = DefinitionAuthoringCompiler.Compile(DefinitionAuthoringCodec.ParseJson(JsonSerializer.SerializeToUtf8Bytes(source))); }
        catch (DefinitionException)
        {
            context.Report(classification: "unsupported", code: "schema-profile-unsupported", document: "", location: "");
            throw new DefinitionSchemaImportException("schema-profile-unsupported");
        }
    }

    private static JsonElement Parse(ReadOnlyMemory<byte> bytes, ref int nodes)
    {
        if (bytes.Length is < 1 or > MaximumBytes) throw new DefinitionSchemaImportException("schema-source-bound");
        using JsonDocument document = JsonDocument.Parse(DefinitionProfile.CanonicalizeJson(bytes));
        Inspect(document.RootElement, ref nodes);
        return document.RootElement.Clone();
    }

    private static void Inspect(JsonElement element, ref int nodes)
    {
        if (++nodes > 16_384) throw new DefinitionSchemaImportException("schema-node-bound");
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.Name.Length > 128 || !names.Add(property.Name))
                    throw new DefinitionSchemaImportException("schema-member-invalid");
                Inspect(property.Value, ref nodes);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in element.EnumerateArray()) Inspect(item, ref nodes);
    }

    internal static bool IsLocalName(string name) => name.Length is > 0 and <= 256
        && !name.StartsWith('/') && !name.Contains('\\', StringComparison.Ordinal)
        && !name.Contains(':', StringComparison.Ordinal) && !name.Contains('?', StringComparison.Ordinal)
        && !name.Contains('#', StringComparison.Ordinal) && !name.Contains('%', StringComparison.Ordinal)
        && name.Split('/').All(part => part is not ("" or "." or "..")
            && part.All(character => character >= ' ' && character != 0x7f));
}
