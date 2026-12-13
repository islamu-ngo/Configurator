namespace Configurator.Core.Definitions.Authoring;

using System.Globalization;
using System.Text.Json;
using static DefinitionFixtureDocument;
using static DefinitionFixtureJson;

internal static class DefinitionFixtureExpectationReader
{
    private static readonly HashSet<string> ExpectMembers = new(StringComparer.Ordinal)
    {
        "ready", "refusal", "diagnosticCodes", "artifacts", "importCompatibility", "importReady"
    };

    private static readonly HashSet<string> ArtifactExpectMembers = new(StringComparer.Ordinal)
    {
        "id", "fileName", "contentUtf8", "contentBase64", "sha256", "deferred"
    };

    internal static DefinitionFixtureExpectation Read(
        JsonElement element,
        DefinitionFixtureCaseKind kind,
        string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path);

        EnsureAllowedMembers(element, ExpectMembers, path);

        bool? ready = ReadOptionalBool(element, name: "ready", path: path + "/ready");
        if (ready.HasValue && kind != DefinitionFixtureCaseKind.Prepare)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/ready");
        string? refusal = ReadOptionalString(element, "refusal", MaximumCaseIdLength, path + "/refusal");

        List<string> diagnosticCodes = ReadDiagnosticCodes(element, path);
        List<DefinitionFixtureArtifactExpectation> artifacts = ReadArtifacts(element, kind, path);
        DefinitionImportCompatibility? importCompatibility = ReadImportCompatibility(element, kind, path);
        bool? importReady = ReadOptionalBool(element, name: "importReady", path: path + "/importReady");
        if (importReady.HasValue && kind != DefinitionFixtureCaseKind.Import)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/importReady");

        var expectation = new DefinitionFixtureExpectation(
            ready, refusal, diagnosticCodes.AsReadOnly(), artifacts.AsReadOnly(), importCompatibility, importReady);
        if (!HasAssertion(expectation))
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureExpectationEmpty).AtSchemaPath(path);
        return expectation;
    }

    private static bool HasAssertion(DefinitionFixtureExpectation expectation) =>
        expectation.Ready.HasValue
        || expectation.Refusal is not null
        || expectation.DiagnosticCodes.Count > 0
        || expectation.Artifacts.Count > 0
        || expectation.ImportCompatibility.HasValue
        || expectation.ImportReady.HasValue;

    private static List<string> ReadDiagnosticCodes(JsonElement element, string path)
    {
        var diagnosticCodes = new List<string>();
        if (element.TryGetProperty("diagnosticCodes", out JsonElement codesElement))
        {
            if (codesElement.ValueKind != JsonValueKind.Array)
                throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/diagnosticCodes");
            if (codesElement.GetArrayLength() > MaximumDiagnosticCodesPerCase)
                throw new DefinitionException(DefinitionDiagnosticCodes.FixtureLimit).AtSchemaPath(path + "/diagnosticCodes");
            foreach (JsonElement item in codesElement.EnumerateArray())
            {
                string code = RequireString(item, path + "/diagnosticCodes");
                if (string.IsNullOrWhiteSpace(code) || code.Length > MaximumCaseIdLength)
                    throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/diagnosticCodes");
                diagnosticCodes.Add(code);
            }
        }
        return diagnosticCodes;
    }

    private static List<DefinitionFixtureArtifactExpectation> ReadArtifacts(
        JsonElement element, DefinitionFixtureCaseKind kind, string path)
    {
        var artifacts = new List<DefinitionFixtureArtifactExpectation>();
        if (element.TryGetProperty("artifacts", out JsonElement artifactsElement))
        {
            if (kind != DefinitionFixtureCaseKind.Prepare || artifactsElement.ValueKind != JsonValueKind.Array)
                throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/artifacts");
            if (artifactsElement.GetArrayLength() > MaximumArtifactExpectationsPerCase)
                throw new DefinitionException(DefinitionDiagnosticCodes.FixtureLimit).AtSchemaPath(path + "/artifacts");
            int artIndex = 0;
            foreach (JsonElement item in artifactsElement.EnumerateArray())
            {
                artifacts.Add(ParseArtifactExpectation(item, path + "/artifacts/" + artIndex.ToString(CultureInfo.InvariantCulture)));
                artIndex++;
            }
        }
        return artifacts;
    }

    private static DefinitionImportCompatibility? ReadImportCompatibility(
        JsonElement element, DefinitionFixtureCaseKind kind, string path)
    {
        DefinitionImportCompatibility? importCompatibility = null;
        if (element.TryGetProperty("importCompatibility", out JsonElement compatElement))
        {
            if (kind != DefinitionFixtureCaseKind.Import || compatElement.ValueKind != JsonValueKind.String)
                throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/importCompatibility");
            importCompatibility = compatElement.GetString() switch
            {
                "compatible" => DefinitionImportCompatibility.Compatible,
                "changes-required" => DefinitionImportCompatibility.ChangesRequired,
                "incomplete" => DefinitionImportCompatibility.Incomplete,
                "unsupported" => DefinitionImportCompatibility.Unsupported,
                "invalid-input" => DefinitionImportCompatibility.InvalidInput,
                _ => throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/importCompatibility")
            };
        }
        return importCompatibility;
    }

    private static DefinitionFixtureArtifactExpectation ParseArtifactExpectation(JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path);

        EnsureAllowedMembers(element, ArtifactExpectMembers, path);

        string id = ReadRequiredString(element, name: "id", parentPath: path);
        if (string.IsNullOrWhiteSpace(id) || id.Length > MaximumCaseIdLength)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/id");

        string? fileName = ReadOptionalString(element, "fileName", MaximumCaseIdLength, path + "/fileName");
        bool hasUtf8 = element.TryGetProperty("contentUtf8", out JsonElement utf8Element);
        bool hasBase64 = element.TryGetProperty("contentBase64", out JsonElement base64Element);
        if (hasUtf8 && hasBase64)
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path);

        byte[]? expectedBytes = hasUtf8 || hasBase64 ? ReadContent(utf8: utf8Element, base64: base64Element, path) : null;

        string? sha256 = ReadOptionalString(element, "sha256", 64, path + "/sha256");
        if (sha256 is not null && !IsLowerHexSha256(sha256))
            throw new DefinitionException(DefinitionDiagnosticCodes.FixtureInvalid).AtSchemaPath(path + "/sha256");

        bool? deferred = ReadOptionalBool(element, name: "deferred", path: path + "/deferred");

        return new DefinitionFixtureArtifactExpectation(id: id, fileName: fileName, expectedBytes, sha256, deferred);
    }

    private static bool IsLowerHexSha256(string text)
    {
        if (text.Length != 64) return false;
        foreach (char character in text)
        {
            if (character is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
                return false;
        }
        return true;
    }
}
