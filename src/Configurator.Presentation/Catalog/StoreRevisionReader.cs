namespace Configurator.Presentation.Store;

using System.Collections.ObjectModel;
using System.Text.Json;
using Configurator.Core;
using static StoreIndexJson;

/// <summary>One reader per manifest enforces the index-wide quota and family/revision identity across all projects.</summary>
internal sealed class StoreRevisionReader
{
    private const int MaximumTotalRevisions = 4096;
    private const int MaximumProjectRevisions = 64;
    private readonly Dictionary<(Guid Family, long Revision), string> _digests = [];
    private int _totalRevisions;

    internal DefinitionStoreRevision[] ReadProject(JsonElement project, string projectId, Guid family)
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
            if (++_totalRevisions > MaximumTotalRevisions)
                throw InvalidIndex();

            RequireExactMembers(item,
                "revision", "digest", "publisher", "title",
                "applicationVersions", "softwareVersion", "development", "compatibleVersions",
                "entryPoints", "locales", "outputNames", "snapshotPath");

            long revision = ReadRevision(item, revisionIds);
            string digest = RegisterDigest(item, family, revision);
            projectRevisions.Add(ReadSnapshot(item, projectId, revision, digest, targetVersions, ref seenDevelopment));
        }

        return projectRevisions.OrderByDescending(item => item.Revision).ToArray();
    }

    private static long ReadRevision(JsonElement item, HashSet<long> revisionIds)
    {
        JsonElement revisionElement = item.GetProperty("revision");
        if (revisionElement.ValueKind != JsonValueKind.Number
            || !revisionElement.TryGetInt64(out long revision)
            || revision < 1
            || !revisionIds.Add(revision))
            throw InvalidIndex();
        return revision;
    }

    private string RegisterDigest(JsonElement item, Guid family, long revision)
    {
        string digest = ReadStringProperty(item, "digest", 64);
        if (!ArtifactDigest.TryParse(digest, out ArtifactDigest parsedDigest) || parsedDigest.Value != digest)
            throw InvalidIndex();
        if (_digests.TryGetValue((family, revision), out string? knownDigest) && knownDigest != digest)
            throw InvalidIndex();
        _digests[(family, revision)] = digest;
        return digest;
    }

    private static DefinitionStoreRevision ReadSnapshot(JsonElement item, string projectId, long revision, string digest,
        HashSet<string> targetVersions, ref bool seenDevelopment)
    {
        string softwareVersion = ReadStringProperty(item, "softwareVersion", 64);
        JsonElement development = item.GetProperty("development");
        ReadOnlyCollection<string> canonicalVersions = ReadStringArray(item, "applicationVersions", maximumCount: 128, maximumLength: 64);
        ReadOnlyCollection<string> compatibleVersions = ReadStringArray(item, "compatibleVersions", maximumCount: 128, maximumLength: 64);
        bool isDevelopment = ValidateVersions(softwareVersion, development, canonicalVersions: canonicalVersions,
            compatibleVersions: compatibleVersions, targetVersions, ref seenDevelopment);

        string path = ReadStringProperty(item, "snapshotPath", 256);
        if (path != $"definitions/{projectId}/{projectId}-{softwareVersion}.json")
            throw InvalidIndex();

        return new DefinitionStoreRevision
        {
            Revision = revision,
            Digest = digest,
            Publisher = ReadStringProperty(item, "publisher", 256, trimmed: false),
            Title = ReadStringProperty(item, "title", 256, trimmed: false),
            SoftwareVersion = softwareVersion,
            Development = isDevelopment,
            CompatibleVersions = compatibleVersions,
            ApplicationVersions = canonicalVersions,
            EntryPoints = ReadStringArray(item, "entryPoints", maximumCount: 128, maximumLength: 128),
            Locales = ReadStringArray(item, "locales", maximumCount: 128, maximumLength: 128),
            OutputNames = ReadStringArray(item, "outputNames", maximumCount: 64, maximumLength: 128),
            SnapshotPath = path
        };
    }

    private static bool ValidateVersions(string softwareVersion, JsonElement development,
        ReadOnlyCollection<string> canonicalVersions, ReadOnlyCollection<string> compatibleVersions,
        HashSet<string> targetVersions, ref bool seenDevelopment)
    {
        if (canonicalVersions[0] != softwareVersion
            || development.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !canonicalVersions.All(version => compatibleVersions.Contains(version, StringComparer.Ordinal))
            || compatibleVersions.Any(version => !IsVersionToken(version) || !targetVersions.Add(version)))
            throw InvalidIndex();

        bool isDevelopment = development.GetBoolean();
        if (isDevelopment && (seenDevelopment || compatibleVersions.Count != 1))
            throw InvalidIndex();
        seenDevelopment |= isDevelopment;
        return isDevelopment;
    }
}
