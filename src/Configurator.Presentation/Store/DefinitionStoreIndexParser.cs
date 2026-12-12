namespace Configurator.Presentation.Store;

using System.Collections.ObjectModel;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;
using static StoreIndexJson;

/// <summary>
/// Parses bounded store index manifests and verifies canonical snapshot metadata parity.
/// </summary>
public static class DefinitionStoreIndexParser
{
    public const int MaximumIndexBytes = 4 * 1024 * 1024;
    private const int MaximumProjects = 1024;

    /// <summary>
    /// Verifies that an admitted <see cref="Definition"/> matches the index metadata
    /// selected by <paramref name="project"/> and <paramref name="revision"/>.
    /// </summary>
    public static bool MatchesDefinition(
        DefinitionStoreProject project,
        DefinitionStoreRevision revision,
        Definition definition)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(definition);

        return definition.FamilyId == project.FamilyId
            && definition.ApplicationId == project.ApplicationId
            && definition.Revision == revision.Revision
            && definition.Digest.Value == revision.Digest
            && definition.Publisher == revision.Publisher
            && definition.Title == revision.Title
            && MatchesApplicationMetadata(definition, revision);
    }

    private static bool MatchesApplicationMetadata(Definition definition, DefinitionStoreRevision revision) =>
        definition.ApplicationVersions[0] == revision.SoftwareVersion
        && definition.ApplicationVersions.SequenceEqual(revision.ApplicationVersions, StringComparer.Ordinal)
        && definition.EntryPoints.SequenceEqual(revision.EntryPoints, StringComparer.Ordinal)
        && definition.Preparation.Locales.SequenceEqual(revision.Locales, StringComparer.Ordinal)
        && definition.Preparation.Artifacts.Select(artifact => artifact.FileName)
            .SequenceEqual(revision.OutputNames, StringComparer.Ordinal);

    /// <summary>
    /// Parses and validates a store <c>index.json</c> payload within closed schema and size bounds.
    /// </summary>
    public static IReadOnlyList<DefinitionStoreProject> ParseIndex(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length is 0 or > MaximumIndexBytes)
            throw InvalidIndex();

        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            JsonElement root = document.RootElement;
            RequireExactMembers(root, "schemaVersion", "projects");
            if (root.GetProperty("schemaVersion").ValueKind != JsonValueKind.String
                || root.GetProperty("schemaVersion").GetString() != ConfiguratorVersion.Current)
                throw InvalidIndex();

            JsonElement projects = ReadBoundedArray(root, "projects", MaximumProjects);
            var result = new List<DefinitionStoreProject>();
            var projectIds = new HashSet<string>(StringComparer.Ordinal);
            var revisions = new StoreRevisionReader();
            var targets = new Dictionary<(string Application, string Version), string>();
            var familyTargets = new Dictionary<(Guid Family, string Version), string>();

            foreach (JsonElement project in projects.EnumerateArray())
            {
                DefinitionStoreProject entry = ParseProject(project, projectIds, revisions);
                RegisterTargets(entry, targets, familyTargets);
                result.Add(entry);
            }

            return Array.AsReadOnly(result
                .OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(project => project.ProjectId, StringComparer.Ordinal)
                .ToArray());
        }
        catch (JsonException)
        {
            throw InvalidIndex();
        }
    }

    private static void RegisterTargets(DefinitionStoreProject entry,
        Dictionary<(string Application, string Version), string> targets,
        Dictionary<(Guid Family, string Version), string> familyTargets)
    {
        foreach (DefinitionStoreRevision revision in entry.Revisions)
            foreach (string version in revision.CompatibleVersions)
            {
                if ((targets.TryGetValue((entry.ApplicationId, version), out string? digest) && digest != revision.Digest)
                    || (familyTargets.TryGetValue((entry.FamilyId, version), out digest) && digest != revision.Digest))
                    throw InvalidIndex();
                targets[(entry.ApplicationId, version)] = revision.Digest;
                familyTargets[(entry.FamilyId, version)] = revision.Digest;
            }
    }

    private static DefinitionStoreProject ParseProject(
        JsonElement project,
        HashSet<string> projectIds,
        StoreRevisionReader revisions)
    {
        RequireMembers(project,
            requiredNames: ["projectId", "name", "description", "sourceRepository", "license",
                "tags", "applicationId", "familyId", "revisions"],
            optionalNames: ["iconDataUri", "iconLicense", "iconAttribution", "conformance"]);

        string projectId = RegisterProjectId(project, projectIds);
        Guid family = ParseCanonicalGuid(ReadStringProperty(project, "familyId", 36));
        string repository = ValidateRepositoryUri(ReadStringProperty(project, "sourceRepository", 2048));
        DefinitionStoreRevision[] orderedRevisions = revisions.ReadProject(project, projectId, family);

        ReadOnlyCollection<string> tags = ReadStringArray(project, "tags", maximumCount: 16, maximumLength: 32, StringArrayPolicy.Tags);
        if (tags.Any(tag => !IsSlug(tag)))
            throw InvalidIndex();

        (string? iconDataUri, string? iconLicense, string? iconAttribution) = ReadIcon(project);
        DefinitionStoreConformance? conformance = null;
        if (project.TryGetProperty("conformance", out JsonElement conformanceElement))
            conformance = StoreConformanceReader.Parse(conformanceElement, orderedRevisions[0].Digest);

        return new DefinitionStoreProject
        {
            ProjectId = projectId,
            Name = ReadStringProperty(project, "name", 128),
            Description = ReadStringProperty(project, "description", 2048),
            SourceRepository = repository,
            License = ReadStringProperty(project, "license", 128),
            Tags = tags,
            ApplicationId = ReadStringProperty(project, "applicationId", 256, trimmed: false),
            FamilyId = family,
            Revisions = Array.AsReadOnly(orderedRevisions),
            IconData = iconDataUri,
            IconLicense = iconLicense,
            IconAttribution = iconAttribution,
            Conformance = conformance
        };
    }

    private static string RegisterProjectId(JsonElement project, HashSet<string> projectIds)
    {
        string projectId = ReadStringProperty(project, "projectId", 64);
        if (!IsSlug(projectId) || projectId is "curation" or "releases" || IsReservedPathStem(projectId)
            || projectIds.Any(other => other.StartsWith(projectId + "-", StringComparison.Ordinal)
                || projectId.StartsWith(other + "-", StringComparison.Ordinal))
            || !projectIds.Add(projectId))
            throw InvalidIndex();
        return projectId;
    }

    private static (string? DataUri, string? License, string? Attribution) ReadIcon(JsonElement project)
    {
        bool hasIconUri = project.TryGetProperty("iconDataUri", out JsonElement iconUriElement);
        bool hasIconLicense = project.TryGetProperty("iconLicense", out JsonElement iconLicenseElement);
        bool hasIconAttribution = project.TryGetProperty("iconAttribution", out JsonElement iconAttributionElement);
        if (hasIconUri != hasIconLicense || hasIconLicense != hasIconAttribution)
            throw InvalidIndex();

        if (!hasIconUri) return (null, null, null);
        string iconDataUri = ReadString(iconUriElement, StoreIconValidator.MaximumDataUriLength, trimmed: true);
        string iconLicense = ReadString(iconLicenseElement, 128, trimmed: true);
        string iconAttribution = ReadString(iconAttributionElement, 512, trimmed: true);
        if (!StoreIconValidator.TryDecodePngDataUri(iconDataUri, out _))
            throw InvalidIndex();
        return (iconDataUri, iconLicense, iconAttribution);
    }

    private static Guid ParseCanonicalGuid(string familyId)
    {
        if (!Guid.TryParseExact(input: familyId, format: "D", out Guid family)
            || family == Guid.Empty
            || family.ToString("D") != familyId)
            throw InvalidIndex();
        return family;
    }

    private static string ValidateRepositoryUri(string repository)
    {
        if (!Uri.TryCreate(repository, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length != 0
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0
            || uri.HostNameType != UriHostNameType.Dns
            || uri.IsLoopback
            || repository.Contains('\\', StringComparison.Ordinal)
            || repository.Contains('%', StringComparison.Ordinal))
            throw InvalidIndex();
        return repository;
    }
}
