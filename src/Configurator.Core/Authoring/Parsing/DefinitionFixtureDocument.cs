namespace Configurator.Core.Definitions.Authoring;

using System.Globalization;
using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;
using static DefinitionFixtureJson;

public enum DefinitionFixtureCaseKind
{
    Prepare,
    Import
}

public sealed class DefinitionFixtureArtifactExpectation
{
    internal DefinitionFixtureArtifactExpectation(
        string id,
        string? fileName,
        byte[]? expectedBytes,
        string? expectedSha256,
        bool? deferred)
    {
        Id = id;
        FileName = fileName;
        _expectedBytes = expectedBytes;
        ExpectedSha256 = expectedSha256;
        Deferred = deferred;
    }

    private readonly byte[]? _expectedBytes;

    public string Id { get; }
    public string? FileName { get; }
    public ReadOnlyMemory<byte>? ExpectedBytes => _expectedBytes is null ? null : new ReadOnlyMemory<byte>((byte[])_expectedBytes.Clone());
    public string? ExpectedSha256 { get; }
    public bool? Deferred { get; }

    internal bool MatchesBytes(ReadOnlySpan<byte> actual) =>
        _expectedBytes is null || actual.SequenceEqual(_expectedBytes);
}

public sealed class DefinitionFixtureExpectation
{
    internal DefinitionFixtureExpectation(
        bool? ready,
        string? refusal,
        IReadOnlyList<string> diagnosticCodes,
        IReadOnlyList<DefinitionFixtureArtifactExpectation> artifacts,
        DefinitionImportCompatibility? importCompatibility,
        bool? importReady)
    {
        Ready = ready;
        Refusal = refusal;
        DiagnosticCodes = diagnosticCodes;
        Artifacts = artifacts;
        ImportCompatibility = importCompatibility;
        ImportReady = importReady;
    }

    public bool? Ready { get; }
    public string? Refusal { get; }
    public IReadOnlyList<string> DiagnosticCodes { get; }
    public IReadOnlyList<DefinitionFixtureArtifactExpectation> Artifacts { get; }
    public DefinitionImportCompatibility? ImportCompatibility { get; }
    public bool? ImportReady { get; }
}

public sealed class DefinitionFixtureCase
{
    internal DefinitionFixtureCase(
        string id,
        string? description,
        DefinitionFixtureCaseKind kind,
        bool draft,
        string? artifactId,
        AnswerSnapshot? answers,
        AnswerSnapshot? contextAnswers,
        byte[]? importBytes,
        DefinitionFixtureExpectation expect)
    {
        Id = id;
        Description = description;
        Kind = kind;
        Draft = draft;
        ArtifactId = artifactId;
        Answers = answers;
        ContextAnswers = contextAnswers;
        _importBytes = importBytes;
        Expect = expect;
    }

    private readonly byte[]? _importBytes;

    public string Id { get; }
    public string? Description { get; }
    public DefinitionFixtureCaseKind Kind { get; }
    public bool Draft { get; }
    public string? ArtifactId { get; }
    public AnswerSnapshot? Answers { get; }
    public AnswerSnapshot? ContextAnswers { get; }
    public ReadOnlyMemory<byte>? ImportBytes => _importBytes is null ? null : new ReadOnlyMemory<byte>((byte[])_importBytes.Clone());
    public DefinitionFixtureExpectation Expect { get; }
}

/// <summary>
/// Bounded data-only synthetic conformance fixture suite. Rejects executable, network, process,
/// oversized, duplicate-id, and vacuous zero-case inputs fail-closed before execution.
/// </summary>
public sealed class DefinitionFixtureDocument
{
    public const string SchemaId = "urn:islamu:configurator:fixtures:v" + ConfiguratorVersion.Current;
    public const string ContractVersion = ConfiguratorVersion.Current;
    public const int MaximumCases = 64;
    public const int MaximumArtifactExpectationsPerCase = 64;
    public const int MaximumDiagnosticCodesPerCase = 64;
    public const int MaximumCaseIdLength = 128;
    public const int MaximumDescriptionLength = 512;

    private static readonly HashSet<string> RootMembers = new(StringComparer.Ordinal)
    {
        "$schema", "fixtureContractVersion", "cases"
    };

    private static readonly HashSet<string> CaseMembers = new(StringComparer.Ordinal)
    {
        "id", "description", "kind", "draft", "artifactId", "answers", "contextAnswers", "contentUtf8", "contentBase64", "expect"
    };

    private readonly byte[] _canonicalBytes;

    private DefinitionFixtureDocument(byte[] canonicalBytes, IReadOnlyList<DefinitionFixtureCase> cases)
    {
        _canonicalBytes = canonicalBytes;
        Digest = ArtifactDigest.Compute(canonicalBytes);
        Cases = cases;
    }

    public ArtifactDigest Digest { get; }
    public ReadOnlyMemory<byte> CanonicalBytes => new((byte[])_canonicalBytes.Clone());
    public IReadOnlyList<DefinitionFixtureCase> Cases { get; }

    public static DefinitionFixtureDocument ParseJson(ReadOnlyMemory<byte> bytes) => Parse(bytes, yaml: false);
    public static DefinitionFixtureDocument ParseYaml(ReadOnlyMemory<byte> bytes) => Parse(bytes, yaml: true);

    private static DefinitionFixtureDocument Parse(ReadOnlyMemory<byte> bytes, bool yaml)
    {
        byte[] canonical = yaml
            ? DefinitionProfile.CanonicalizeYaml(bytes, out DefinitionSourceMap _)
            : DefinitionProfile.CanonicalizeJson(bytes, out DefinitionSourceMap _);

        using JsonDocument doc = JsonDocument.Parse(canonical);
        JsonElement root = doc.RootElement;
        ValidateContract(root);

        if (!root.TryGetProperty("cases", out JsonElement casesElement) || casesElement.ValueKind != JsonValueKind.Array)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid);

        int caseCount = casesElement.GetArrayLength();
        if (caseCount == 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureEmpty);
        if (caseCount > MaximumCases)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureLimit);

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var parsedCases = new List<DefinitionFixtureCase>(caseCount);
        int index = 0;
        foreach (JsonElement item in casesElement.EnumerateArray())
        {
            string casePath = "/cases/" + index.ToString(CultureInfo.InvariantCulture);
            DefinitionFixtureCase parsed = ParseCase(item, casePath);
            if (!seenIds.Add(parsed.Id))
                throw new DefinitionException(DefinitionDiagnosticCodes.FixtureDuplicateCase).AtSchemaPath(casePath);
            parsedCases.Add(parsed);
            index++;
        }

        return new DefinitionFixtureDocument(canonical, parsedCases.AsReadOnly());
    }

    private static void ValidateContract(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid);

        EnsureAllowedMembers(root, RootMembers);

        if (root.TryGetProperty("$schema", out JsonElement schemaElement)
            && (schemaElement.ValueKind != JsonValueKind.String
                || !string.Equals(a: schemaElement.GetString(), b: SchemaId, StringComparison.Ordinal)))
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureSchema);

        if (!root.TryGetProperty("fixtureContractVersion", out JsonElement versionElement)
            || versionElement.ValueKind != JsonValueKind.String
            || !string.Equals(a: versionElement.GetString(), b: ContractVersion, StringComparison.Ordinal))
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureVersion);
    }

    private static DefinitionFixtureCase ParseCase(JsonElement element, string casePath)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(casePath);

        EnsureAllowedMembers(element, CaseMembers, casePath);

        string id = ReadRequiredString(element, name: "id", parentPath: casePath);
        if (!IsValidCaseId(id))
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureCaseId).AtSchemaPath(casePath + "/id");

        string? description = ReadOptionalString(element, "description", MaximumDescriptionLength, casePath + "/description");

        string kindText = ReadRequiredString(element, name: "kind", parentPath: casePath);
        DefinitionFixtureCaseKind kind = kindText switch
        {
            "prepare" => DefinitionFixtureCaseKind.Prepare,
            "import" => DefinitionFixtureCaseKind.Import,
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.FixtureKind).AtSchemaPath(casePath + "/kind")
        };

        bool draft = ReadOptionalBool(element, name: "draft", path: casePath + "/draft") ?? false;
        string? artifactId = ReadOptionalString(element, "artifactId", MaximumCaseIdLength, casePath + "/artifactId");

        AnswerSnapshot? answers = null;
        AnswerSnapshot? contextAnswers = null;
        byte[]? importBytes = null;
        if (kind == DefinitionFixtureCaseKind.Prepare)
            answers = ReadPrepareAnswers(element, casePath);
        else
            (contextAnswers, importBytes) = ReadImportInputs(element, draft, artifactId: artifactId, casePath: casePath);

        if (!element.TryGetProperty("expect", out JsonElement expectElement))
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureExpectationEmpty).AtSchemaPath(casePath + "/expect");

        DefinitionFixtureExpectation expect = DefinitionFixtureExpectationReader.Read(expectElement, kind, casePath + "/expect");
        return new DefinitionFixtureCase(id: id, description: description, kind, draft, artifactId, answers: answers, contextAnswers: contextAnswers, importBytes, expect);
    }

    private static AnswerSnapshot ReadPrepareAnswers(JsonElement element, string casePath)
    {
        if (!element.TryGetProperty("answers", out JsonElement answersElement)
            || element.TryGetProperty("contentUtf8", out _)
            || element.TryGetProperty("contentBase64", out _)
            || element.TryGetProperty("contextAnswers", out _))
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(casePath);
        return ParseInlineAnswers(answersElement, casePath + "/answers");
    }

    private static (AnswerSnapshot? ContextAnswers, byte[] ImportBytes) ReadImportInputs(
        JsonElement element, bool draft, string? artifactId, string casePath)
    {
        bool hasContentUtf8 = element.TryGetProperty("contentUtf8", out JsonElement contentUtf8Element);
        bool hasContentBase64 = element.TryGetProperty("contentBase64", out JsonElement contentBase64Element);
        if (draft || element.TryGetProperty("answers", out _) || string.IsNullOrEmpty(artifactId) || hasContentUtf8 == hasContentBase64)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(casePath);
        byte[] importBytes = ReadContent(utf8: contentUtf8Element, base64: contentBase64Element, casePath);
        AnswerSnapshot? contextAnswers = element.TryGetProperty("contextAnswers", out JsonElement contextElement)
            ? ParseInlineAnswers(contextElement, casePath + "/contextAnswers") : null;
        return (contextAnswers, importBytes);
    }

    private static AnswerSnapshot ParseInlineAnswers(JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path);
        try
        {
            return AnswerSnapshotCodec.ParseJson(Encoding.UTF8.GetBytes(element.GetRawText()));
        }
        catch (DefinitionException exception)
        {
            throw new DefinitionException(exception.Code).AtSchemaPath(path);
        }
    }

    private static bool IsValidCaseId(string id)
    {
        if (id.Length is 0 or > MaximumCaseIdLength) return false;
        if (!char.IsAsciiLetterLower(id[0]) && !char.IsAsciiDigit(id[0])) return false;
        for (int index = 1; index < id.Length; index++)
        {
            char character = id[index];
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character is not ('.' or '_' or '-'))
                return false;
        }
        return true;
    }
}
