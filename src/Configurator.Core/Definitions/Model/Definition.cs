namespace Configurator.Core.Definitions;

using System.Collections.ObjectModel;
using System.Text.Json;

public sealed class Definition
{
    private readonly byte[] _canonicalBytes;

    internal Definition(JsonElement document, byte[] canonicalBytes, PreparationDefinition preparation)
    {
        Document = document.Clone();
        _canonicalBytes = (byte[])canonicalBytes.Clone();
        Digest = ArtifactDigest.Compute(canonicalBytes);
        FamilyId = document.GetProperty("familyId").GetGuid();
        Revision = document.GetProperty("revision").GetInt64();
        Preparation = preparation;
        ApplicationVersions = Strings("applicationVersions");
        EntryPoints = Strings("entryPoints");
    }

    internal JsonElement Document { get; }
    public PreparationDefinition Preparation { get; }
    public Guid FamilyId { get; }
    public long Revision { get; }
    public ArtifactDigest Digest { get; }
    public ReadOnlyMemory<byte> CanonicalBytes => new((byte[])_canonicalBytes.Clone());
    public string ApplicationId => Document.GetProperty("project").GetProperty("id").GetString()!;
    public string Publisher => Document.GetProperty("project").GetProperty("publisher").GetString()!;
    public string Title => Document.GetProperty("project").GetProperty("name").GetString()!;
    public IReadOnlyList<string> ApplicationVersions { get; }
    public IReadOnlyList<string> EntryPoints { get; }
    public override string ToString() => $"{nameof(Definition)}:{FamilyId:D}:{Revision}:{Digest}";

    private ReadOnlyCollection<string> Strings(string name) => Array.AsReadOnly(
        Document.GetProperty(name).EnumerateArray().Select(item => item.GetString()!).ToArray());
}
