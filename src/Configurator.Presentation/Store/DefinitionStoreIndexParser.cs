namespace Configurator.Presentation.Store;

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;

/// <summary>
/// Parses bounded store index manifests and verifies canonical snapshot metadata parity.
/// </summary>
public static class DefinitionStoreIndexParser
{
    public const int MaximumIndexBytes = 4 * 1024 * 1024;
    private const int MaximumProjects = 1024;
    private const int MaximumTotalRevisions = 4096;
    private const int MaximumProjectRevisions = 64;
    private static readonly string[] ForgedAuthorityPhrases =
    [
        "cryptographically signed",
        "signed release",
        "grants apply",
        "grants target apply",
        "publisher authenticated",
        "authenticates the publisher"
    ];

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
            && definition.ApplicationVersions[0] == revision.SoftwareVersion
            && definition.ApplicationVersions.SequenceEqual(revision.ApplicationVersions, StringComparer.Ordinal)
            && definition.EntryPoints.SequenceEqual(revision.EntryPoints, StringComparer.Ordinal)
            && definition.Preparation.Locales.SequenceEqual(revision.Locales, StringComparer.Ordinal)
            && definition.Preparation.Artifacts.Select(artifact => artifact.FileName)
                .SequenceEqual(revision.OutputNames, StringComparer.Ordinal);
    }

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
            var revisions = new Dictionary<(Guid, long), string>();
            var targets = new Dictionary<(string Application, string Version), string>();
            var familyTargets = new Dictionary<(Guid Family, string Version), string>();
            int totalRevisions = 0;

            foreach (JsonElement project in projects.EnumerateArray())
            {
                DefinitionStoreProject entry = ParseProject(project, projectIds, revisions, ref totalRevisions);
                foreach (DefinitionStoreRevision revision in entry.Revisions)
                    foreach (string version in revision.CompatibleVersions)
                    {
                        if ((targets.TryGetValue((entry.ApplicationId, version), out string? digest) && digest != revision.Digest)
                            || (familyTargets.TryGetValue((entry.FamilyId, version), out digest) && digest != revision.Digest))
                            throw InvalidIndex();
                        targets[(entry.ApplicationId, version)] = revision.Digest;
                        familyTargets[(entry.FamilyId, version)] = revision.Digest;
                    }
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

    private static DefinitionStoreProject ParseProject(
        JsonElement project,
        HashSet<string> projectIds,
        Dictionary<(Guid, long), string> revisions,
        ref int totalRevisions)
    {
        RequireMembers(project,
            requiredNames: ["projectId", "name", "description", "sourceRepository", "license",
                "tags", "applicationId", "familyId", "revisions"],
            optionalNames: ["iconDataUri", "iconLicense", "iconAttribution", "conformance"]);

        string projectId = ReadStringProperty(project, "projectId", 64);
        if (!IsSlug(projectId) || projectId is "curation" or "releases" || IsReservedPathStem(projectId)
            || projectIds.Any(other => other.StartsWith(projectId + "-", StringComparison.Ordinal)
                || projectId.StartsWith(other + "-", StringComparison.Ordinal))
            || !projectIds.Add(projectId))
            throw InvalidIndex();

        Guid family = ParseCanonicalGuid(ReadStringProperty(project, "familyId", 36));
        string repository = ValidateRepositoryUri(ReadStringProperty(project, "sourceRepository", 2048));
        var projectRevisions = ParseRevisions(project, projectId, family, revisions, ref totalRevisions);
        DefinitionStoreRevision[] orderedRevisions = projectRevisions.OrderByDescending(item => item.Revision).ToArray();

        ReadOnlyCollection<string> tags = ReadStringArray(project, "tags", maximumCount: 16, maximumLength: 32, allowEmpty: true, trimmed: true);
        if (tags.Any(tag => !IsSlug(tag)))
            throw InvalidIndex();

        bool hasIconUri = project.TryGetProperty("iconDataUri", out JsonElement iconUriElement);
        bool hasIconLicense = project.TryGetProperty("iconLicense", out JsonElement iconLicenseElement);
        bool hasIconAttribution = project.TryGetProperty("iconAttribution", out JsonElement iconAttributionElement);
        if (hasIconUri != hasIconLicense || hasIconLicense != hasIconAttribution)
            throw InvalidIndex();

        string? iconDataUri = null;
        string? iconLicense = null;
        string? iconAttribution = null;
        if (hasIconUri)
        {
            iconDataUri = ReadString(iconUriElement, StoreIconValidator.MaximumDataUriLength, trimmed: true);
            iconLicense = ReadString(iconLicenseElement, 128, trimmed: true);
            iconAttribution = ReadString(iconAttributionElement, 512, trimmed: true);
            if (!StoreIconValidator.TryDecodePngDataUri(iconDataUri, out _))
                throw InvalidIndex();
        }

        DefinitionStoreConformance? conformance = null;
        if (project.TryGetProperty("conformance", out JsonElement conformanceElement))
            conformance = ParseConformance(conformanceElement, orderedRevisions[0].Digest);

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
            IconDataUri = iconDataUri,
            IconLicense = iconLicense,
            IconAttribution = iconAttribution,
            Conformance = conformance
        };
    }

    private static DefinitionStoreConformance ParseConformance(JsonElement element, string latestRevisionDigest)
    {
        RequireMembers(element,
            requiredNames: ["evidenceKind", "definitionDigest", "engineVersion", "recordedAt", "claimBoundary"],
            optionalNames: ["fixtureDigest"]);

        string evidenceKind = ReadStringProperty(element, "evidenceKind", 32, trimmed: true);
        if (evidenceKind is not ("format-only" or "fixture-verified" or "target-runtime-verified"))
            throw InvalidIndex();

        string definitionDigest = ReadStringProperty(element, "definitionDigest", 64, trimmed: true);
        if (!ArtifactDigest.TryParse(definitionDigest, out ArtifactDigest parsedDefDigest)
            || parsedDefDigest.Value != definitionDigest
            || !string.Equals(a: definitionDigest, b: latestRevisionDigest, StringComparison.Ordinal))
            throw InvalidIndex();

        string? fixtureDigest = null;
        if (element.TryGetProperty("fixtureDigest", out JsonElement fixtureElement))
        {
            fixtureDigest = ReadString(fixtureElement, 64, trimmed: true);
            if (!ArtifactDigest.TryParse(fixtureDigest, out ArtifactDigest parsedFixtureDigest)
                || parsedFixtureDigest.Value != fixtureDigest)
                throw InvalidIndex();
        }
        else if (evidenceKind == "fixture-verified")
        {
            throw InvalidIndex();
        }

        string engineVersion = ReadStringProperty(element, "engineVersion", 64, trimmed: true);
        string recordedAt = ReadStringProperty(element, "recordedAt", 32, trimmed: true);
        if (!DateOnly.TryParseExact(s: recordedAt, format: "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            && !DateTimeOffset.TryParseExact(input: recordedAt, format: "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _))
            throw InvalidIndex();

        string claimBoundary = ReadStringProperty(element, "claimBoundary", 512, trimmed: true);
        if (claimBoundary.Length < 16)
            throw InvalidIndex();
        foreach (string phrase in ForgedAuthorityPhrases)
            if (claimBoundary.Contains(phrase, StringComparison.OrdinalIgnoreCase))
                throw InvalidIndex();

        return new DefinitionStoreConformance
        {
            EvidenceKind = evidenceKind,
            DefinitionDigest = definitionDigest,
            FixtureDigest = fixtureDigest,
            EngineVersion = engineVersion,
            RecordedAt = recordedAt,
            ClaimBoundary = claimBoundary
        };
    }

    private static List<DefinitionStoreRevision> ParseRevisions(
        JsonElement project,
        string projectId,
        Guid family,
        Dictionary<(Guid, long), string> revisions,
        ref int totalRevisions)
    {
        var projectRevisions = new List<DefinitionStoreRevision>();
        var revisionIds = new HashSet<long>();
        var targetVersions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool seenDevelopment = false;
        JsonElement revisionArray = ReadBoundedArray(project, "revisions", MaximumProjectRevisions);
        if (revisionArray.GetArrayLength() == 0)
            throw InvalidIndex();

        foreach (JsonElement item in revisionArray.EnumerateArray())
        {
            if (++totalRevisions > MaximumTotalRevisions)
                throw InvalidIndex();

            RequireExactMembers(item,
                "revision", "digest", "publisher", "title",
                "applicationVersions", "softwareVersion", "development", "compatibleVersions",
                "entryPoints", "locales", "outputNames", "snapshotPath");

            JsonElement revisionElement = item.GetProperty("revision");
            if (revisionElement.ValueKind != JsonValueKind.Number
                || !revisionElement.TryGetInt64(out long revision)
                || revision < 1
                || !revisionIds.Add(revision))
                throw InvalidIndex();

            string digest = ReadStringProperty(item, "digest", 64);
            if (!ArtifactDigest.TryParse(digest, out ArtifactDigest parsedDigest) || parsedDigest.Value != digest)
                throw InvalidIndex();
            if (revisions.TryGetValue((family, revision), out string? knownDigest) && knownDigest != digest)
                throw InvalidIndex();
            revisions[(family, revision)] = digest;

            string softwareVersion = ReadStringProperty(item, "softwareVersion", 64);
            JsonElement development = item.GetProperty("development");
            ReadOnlyCollection<string> canonicalVersions = ReadStringArray(item, "applicationVersions", maximumCount: 128, maximumLength: 64, allowEmpty: false);
            ReadOnlyCollection<string> compatibleVersions = ReadStringArray(item, "compatibleVersions", maximumCount: 128, maximumLength: 64, allowEmpty: false);
            if (canonicalVersions[0] != softwareVersion
                || development.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || !canonicalVersions.All(version => compatibleVersions.Contains(version, StringComparer.Ordinal))
                || compatibleVersions.Any(version => !IsVersionToken(version) || !targetVersions.Add(version)))
                throw InvalidIndex();

            bool isDevelopment = development.GetBoolean();
            if (isDevelopment && (seenDevelopment || compatibleVersions.Count != 1))
                throw InvalidIndex();
            seenDevelopment |= isDevelopment;

            string path = ReadStringProperty(item, "snapshotPath", 256);
            if (path != $"definitions/{projectId}/{projectId}-{softwareVersion}.json")
                throw InvalidIndex();

            projectRevisions.Add(new DefinitionStoreRevision
            {
                Revision = revision,
                Digest = digest,
                Publisher = ReadStringProperty(item, "publisher", 256, trimmed: false),
                Title = ReadStringProperty(item, "title", 256, trimmed: false),
                SoftwareVersion = softwareVersion,
                Development = isDevelopment,
                CompatibleVersions = compatibleVersions,
                ApplicationVersions = canonicalVersions,
                EntryPoints = ReadStringArray(item, "entryPoints", maximumCount: 128, maximumLength: 128, allowEmpty: false),
                Locales = ReadStringArray(item, "locales", maximumCount: 128, maximumLength: 128, allowEmpty: false),
                OutputNames = ReadStringArray(item, "outputNames", maximumCount: 64, maximumLength: 128, allowEmpty: false),
                SnapshotPath = path
            });
        }

        return projectRevisions;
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

    private static void RequireExactMembers(JsonElement element, params string[] names) =>
        RequireMembers(element, requiredNames: names, optionalNames: []);

    private static void RequireMembers(JsonElement element, string[] requiredNames, string[] optionalNames)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw InvalidIndex();

        var remainingRequired = new HashSet<string>(requiredNames, StringComparer.Ordinal);
        var allowedOptional = new HashSet<string>(optionalNames, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
                throw InvalidIndex();
            if (!remainingRequired.Remove(property.Name) && !allowedOptional.Contains(property.Name))
                throw InvalidIndex();
        }
        if (remainingRequired.Count != 0)
            throw InvalidIndex();
    }

    private static JsonElement ReadBoundedArray(JsonElement element, string name, int maximum)
    {
        JsonElement array = element.GetProperty(name);
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > maximum)
            throw InvalidIndex();
        return array;
    }

    private static string ReadStringProperty(JsonElement element, string name, int maximum, bool trimmed = true) =>
        ReadString(element.GetProperty(name), maximum, trimmed);

    private static string ReadString(JsonElement element, int maximum, bool trimmed)
    {
        if (element.ValueKind != JsonValueKind.String)
            throw InvalidIndex();
        string value = element.GetString()!;
        if (string.IsNullOrWhiteSpace(value)
            || value.Length > maximum
            || (trimmed && value != value.Trim())
            || value.Any(char.IsControl))
            throw InvalidIndex();
        return value;
    }

    private static bool IsSlug(string value) =>
        value[0] is >= 'a' and <= 'z' or >= '0' and <= '9'
        && value[^1] != '-'
        && value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static bool IsVersionToken(string value) =>
        char.IsAsciiLetterOrDigit(value[0]) && char.IsAsciiLetterOrDigit(value[^1])
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-')
        && !value.Contains("..", StringComparison.Ordinal)
        && !IsReservedPathStem(value.Split('.', 2)[0]);

    private static bool IsReservedPathStem(string value)
    {
        string stem = value.ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && stem[..3] is ("COM" or "LPT") && stem[3] is >= '1' and <= '9');
    }

    private static ReadOnlyCollection<string> ReadStringArray(
        JsonElement element,
        string name,
        int maximumCount,
        int maximumLength,
        bool allowEmpty,
        bool trimmed = false)
    {
        string[] values = ReadBoundedArray(element, name, maximumCount)
            .EnumerateArray()
            .Select(item => ReadString(item, maximumLength, trimmed))
            .ToArray();
        if ((!allowEmpty && values.Length == 0)
            || values.Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw InvalidIndex();
        return Array.AsReadOnly(values);
    }

    private static DefinitionStoreException InvalidIndex() => new("store-index-invalid");
}
