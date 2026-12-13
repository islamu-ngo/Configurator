namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;

internal static class DefinitionAdmission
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
        ValidateProject(project);
        foreach (string name in new[] { "applicationVersions", "entryPoints" })
            Strings(document.GetProperty(name), maximum: 128, textMaximum: 128, nonempty: true);
    }

    private static void ValidateProject(JsonElement project)
    {
        Only(project, "id", "name", "publisher", "description", "repository", "definitionLicense");
        foreach (string name in new[] { "id", "name", "publisher" }) Text(project.GetProperty(name), 256);
        foreach (string name in new[] { "description", "definitionLicense" })
            if (project.TryGetProperty(name, out var text)) Text(text, name == "description" ? 4096 : 256);
        if (project.TryGetProperty("repository", out var repository)) PublicUrl(repository, fragment: false);
    }

    internal static PreparationDefinition AdmitSemantics(JsonElement document, DefinitionSourceMap sourceMap)
    {
        var capabilities = new SortedSet<string>(StringComparer.Ordinal);
        Strings(document.GetProperty("locales"), maximum: 128, textMaximum: 128, nonempty: true);
        JsonElement configurationSource = document.GetProperty("configuration");
        var budget = new CompositionBudget(CompositionLimits.Default);
        DefinitionNode configuration = DefinitionNodeReader.Read(configurationSource, capabilities, publicAncestors: true,
            configurationSource, new(StringComparer.Ordinal), budget, 1);
        if (configuration.Type != DefinitionNodeType.Mapping || configuration.IsNullable)
            throw new DefinitionException(DefinitionDiagnosticCodes.ConfigurationObjectRequired);
        if (configuration.Properties.Count > 1024) throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        ValidateApplicability(configuration, capabilities);
        new DefinitionGraphAdmission.ConstraintGraph(capabilities, budget).Inspect(configuration);
        new DefinitionSuggestionAdmission(configuration, capabilities).Validate();
        if (document.TryGetProperty("annotations", out var annotations) && annotations.ValueKind != JsonValueKind.Object)
            throw new DefinitionException(DefinitionDiagnosticCodes.AnnotationsInvalid);
        DefinitionPresentationAdmission.ValidateLocalization(document);
        JsonElement artifacts = document.GetProperty("artifacts");
        DefinitionArtifactAdmission.Validate(artifacts, configuration, capabilities);
        DefinitionDeployment? deployment = document.TryGetProperty("deployment", out var metadata)
            ? DefinitionDeploymentAdmission.Admit(metadata, configuration, artifacts, capabilities)
            : null;
        DefinitionPresentation? presentation = document.TryGetProperty("presentation", out var layout)
            ? DefinitionPresentationAdmission.Admit(layout, configuration, artifacts, capabilities)
            : null;
        return new(configuration, artifacts, sourceMap, document.GetProperty("locales"), capabilities,
            presentation, deployment, document.TryGetProperty("localization", out var localization) ? localization : null);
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
        new DefinitionGraphAdmission.ApplicabilityGraph(root, capabilities).ValidateScope(scope: root, item: null, location: [], enclosing: []);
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
        DefinitionPredicateAdmission.Validate(condition, operation, root: root, item: item, capabilities);
    }

    internal static DefinitionNode Reference(JsonElement reference, DefinitionNode root, DefinitionNode? item)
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

    internal static DefinitionNode ResolveReferencePath(DefinitionNode node, DefinitionPath path)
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
            if (!TrySelectorMember(current, name, last, out var child)) return false;
            current = child;
        }
        if (current.Type != DefinitionNodeType.Text) return false;
        field = current;
        return true;
    }

    private static bool TrySelectorMember(DefinitionNode current, string name, bool last,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out DefinitionNode? child)
    {
        child = null;
        return current.Type == DefinitionNodeType.Mapping && current.Properties.TryGetValue(name, out child)
            && PublicEditable(child) && !child.IsNullable
            && !child.Keywords.GetProperty("x-configurator").TryGetProperty("applicableWhen", out _)
            && (last || child.Type == DefinitionNodeType.Mapping && current.Required.Contains(name, StringComparer.Ordinal));
    }

    private static bool PublicEditable(DefinitionNode node) =>
        node.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
        && metadata.TryGetProperty("sensitivity", out JsonElement sensitivity)
        && sensitivity.GetString() == "public"
        && (!node.Keywords.TryGetProperty("writeOnly", out JsonElement writeOnly) || !writeOnly.GetBoolean())
        && (!node.Keywords.TryGetProperty("readOnly", out JsonElement readOnly) || !readOnly.GetBoolean());

    internal static void ValidateGuidance(JsonElement guidance)
    {
        Only(guidance, "instructions", "links", "searchTerms");
        if (guidance.TryGetProperty("instructions", out var instructions))
            ValidateInstructions(instructions);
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

    private static void ValidateInstructions(JsonElement instructions)
    {
        string text = instructions.GetString()!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4096
            || text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'))
            || text.Contains("${", StringComparison.Ordinal) || text.Contains("{{", StringComparison.Ordinal)
            || text.Contains("}}", StringComparison.Ordinal)) throw new DefinitionException(DefinitionDiagnosticCodes.GuidanceInvalid);
    }

    private static void PublicUrl(JsonElement value, bool fragment)
    {
        string url = Text(value, 2048);
        if (url.Any(char.IsWhiteSpace) || url.Contains("${", StringComparison.Ordinal) || url.Contains("{{", StringComparison.Ordinal)
            || url.Contains("}}", StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || !PublicDestination(uri, fragment))
            throw new DefinitionException(DefinitionDiagnosticCodes.PublicUrlInvalid);
    }

    private static bool PublicDestination(Uri uri, bool fragment) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length != 0 && uri.UserInfo.Length == 0
        && uri.Query.Length == 0 && (fragment || uri.Fragment.Length == 0);

    internal static void Strings(JsonElement array, int maximum, int textMaximum, bool nonempty)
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
