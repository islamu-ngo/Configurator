namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal static class DefinitionArtifactAdmission
{
    internal static void Validate(JsonElement artifacts, DefinitionNode configuration, SortedSet<string> capabilities)
    {
        if (artifacts.GetArrayLength() is < 1 or > 64) throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactLimit);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement artifact in artifacts.EnumerateArray())
        {
            ValidateIdentity(artifact, ids);
            DefinitionDeploymentAdmission.ValidateArtifactUsage(artifact, capabilities);
            ValidateFileName(artifact, files);
            string? format = artifact.GetProperty("format").GetString();
            JsonElement projection = artifact.GetProperty("projection");
            ValidateProjection(projection, root: configuration, item: null, capabilities, 0,
                format == "dotenv" ? ProjectionRole.DotenvRoot : ProjectionRole.General);
            if (format == "dotenv")
                ValidateDotenv(projection, configuration);
            if (format == "markdown")
                ValidateMarkdown(projection, configuration);
        }
    }

    private static void ValidateIdentity(JsonElement artifact, HashSet<string> ids)
    {
        Only(artifact, "id", "fileName", "format", "targetUpdateMode", "restartRequirement", "projection",
            "title", "description", "consumerIds", "surface", "environmentDialect");
        string id = Text(artifact.GetProperty("id"), 128);
        if (!char.IsAsciiLetter(id[0]) || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
            || !ids.Add(id)) throw new DefinitionException(DefinitionDiagnosticCodes.ArtifactIdentifier);
        Choice(artifact, "format", DefinitionVocabulary.Formats);
        Choice(artifact, "targetUpdateMode", DefinitionVocabulary.TargetUpdateModes);
        Choice(artifact, "restartRequirement", DefinitionVocabulary.RestartRequirements);
    }

    private static void ValidateFileName(JsonElement artifact, HashSet<string> files)
    {
        string file = Text(artifact.GetProperty("fileName"), 128);
        string stem = file.Split('.')[0];
        if (file is "." or ".." || file[^1] is '.' or ' '
            || !file.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
            || ReservedStem(stem) || !files.Add(file)) throw new DefinitionException(DefinitionDiagnosticCodes.FilenameInvalid);
    }

    private static bool ReservedStem(string stem) =>
        stem.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL"
        || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
            || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && char.IsAsciiDigit(stem[3]);

    private enum ProjectionRole { General, DotenvRoot, DotenvMember }

    private static void ValidateProjection(JsonElement projection, DefinitionNode root, DefinitionNode? item,
        SortedSet<string> capabilities, int depth, ProjectionRole role)
    {
        if (depth > CompositionLimits.DefaultNestingDepth) throw new DefinitionException(DefinitionDiagnosticCodes.ProjectionLimit);
        string op = projection.GetProperty("op").GetString()!;
        Only(projection, [.. ProjectionMembers(op, role), "when"]);
        if (projection.TryGetProperty("when", out var condition)) ValidateCondition(condition, root, capabilities, item);
        capabilities.Add("projection." + op);
        if (projection.TryGetProperty("encoding", out _)) capabilities.Add("projection.dotenv-compound");
        if (op is "object" or "list" or "repeat")
            ValidateChildren(projection, op, root: root, item: item, capabilities, depth, role);
        else ValidateLeaf(projection, op, root: root, item: item, capabilities);
    }

    private static string[] ProjectionMembers(string op, ProjectionRole role) => op switch
    {
        "literal" => ["op", "value"],
        "derive" => ["op", "expression"],
        "copy" when role == ProjectionRole.DotenvMember => ["op", "reference", "encoding", "separator"],
        "copy" => ["op", "reference"],
        "omit" or "index" => ["op"],
        "object" => ["op", "members"],
        "list" => ["op", "items"],
        "repeat" => ["op", "reference", "item"],
        _ => throw new DefinitionException(DefinitionDiagnosticCodes.ProjectionOperation)
    };

    private static void ValidateLeaf(JsonElement projection, string op, DefinitionNode root, DefinitionNode? item,
        SortedSet<string> capabilities)
    {
        switch (op)
        {
            case "derive":
                DefinitionStringExpression.Read(projection.GetProperty("expression")).Bind(root);
                capabilities.Add("values.expression");
                break;
            case "literal": _ = projection.GetProperty("value"); break;
            case "copy": _ = Reference(projection.GetProperty("reference"), root: root, item: item); break;
            case "index": if (item is null) throw new DefinitionException(DefinitionDiagnosticCodes.IndexContext); break;
        }
    }

    private static void ValidateChildren(JsonElement projection, string op, DefinitionNode root, DefinitionNode? item,
        SortedSet<string> capabilities, int depth, ProjectionRole role)
    {
        switch (op)
        {
            case "object":
                ProjectionRole memberRole = role == ProjectionRole.DotenvRoot
                    ? ProjectionRole.DotenvMember : ProjectionRole.General;
                foreach (JsonProperty member in projection.GetProperty("members").EnumerateObject())
                    ValidateProjection(member.Value, root: root, item: item, capabilities, depth + 1, memberRole);
                break;
            case "list":
                foreach (JsonElement child in projection.GetProperty("items").EnumerateArray())
                    ValidateProjection(child, root: root, item: item, capabilities, depth + 1, ProjectionRole.General);
                break;
            case "repeat":
                DefinitionNode source = Reference(projection.GetProperty("reference"), root: root, item: item);
                if (source.Type != DefinitionNodeType.Sequence || source.IsNullable)
                    throw new DefinitionException(DefinitionDiagnosticCodes.RepeatSource);
                ValidateProjection(projection.GetProperty("item"), root: root, item: source.Items, capabilities, depth + 1,
                    ProjectionRole.General);
                break;
        }
    }

    private static void ValidateDotenv(JsonElement projection, DefinitionNode root)
    {
        if (projection.GetProperty("op").GetString() == "omit") return;
        if (projection.GetProperty("op").GetString() != "object") throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
        foreach (JsonProperty member in projection.GetProperty("members").EnumerateObject())
        {
            if (!DotenvCodec.IsEnvironmentKey(member.Name)) throw new DefinitionException(DefinitionDiagnosticCodes.DotenvKey);
            ValidateDotenvMember(member.Value, root);
        }
    }

    private static void ValidateDotenvMember(JsonElement value, DefinitionNode root)
    {
        switch (value.GetProperty("op").GetString())
        {
            case "derive":
            case "omit": break;
            case "copy": ValidateDotenvCopy(value, root); break;
            case "literal":
                if (value.GetProperty("value").ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
                    throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
                break;
            default: throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
        }
    }

    private static void ValidateDotenvCopy(JsonElement value, DefinitionNode root)
    {
        JsonElement reference = value.GetProperty("reference");
        DefinitionNode source = Reference(reference, root: root, item: null);
        if (value.TryGetProperty("encoding", out JsonElement encoding))
        {
            var path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
            if (source.IsNullable || path.Segments.Count == 0 ||
                DefinitionImportProjection.SourceNode(root, path, out _, out _) is null)
                throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
            ValidateEncoding(value: value, encoding: encoding, source);
            return;
        }
        if (value.TryGetProperty("separator", out _) || source.IsNullable ||
            source.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
            throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
    }

    private static void ValidateEncoding(JsonElement value, JsonElement encoding, DefinitionNode source)
    {
        string mode = Text(encoding, 9);
        bool hasSeparator = value.TryGetProperty("separator", out JsonElement separator);
        if (mode == "json" && !hasSeparator &&
            source.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) return;
        if (mode == "delimiter" && AllowsDelimiter(source)
            && hasSeparator && separator.ValueKind == JsonValueKind.String
            && DotenvCompoundValue.IsSeparator(separator.GetString())) return;
        throw new DefinitionException(DefinitionDiagnosticCodes.DotenvShape);
    }

    private static bool AllowsDelimiter(DefinitionNode source) =>
        source.Type == DefinitionNodeType.Sequence && source.Items is
        {
            IsNullable: false, Variants.Count: 0,
            Type: DefinitionNodeType.Text or DefinitionNodeType.Boolean
                or DefinitionNodeType.WholeNumber or DefinitionNodeType.Number
        };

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
}
