namespace Configurator.Core.Profiles;

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

/// <summary>Comparison files contain no recoverable protected values and are never restore inputs.</summary>
public static class CompareBaselineCodec
{
    /// <summary>Projects an authenticated owner without disclosing its retained answers or comparison key.</summary>
    public static CompareBaselineSnapshot Create(UnlockedProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        byte[] payload = profile.CopyPayload();
        byte[]? answerBytes = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(payload, ProfilePayloadCodec.DocumentOptions);
            JsonElement root = document.RootElement;
            using ProfileSecretCommitment? key = ProfileSecretCommitment.ReadPayload(root.GetProperty("comparisonKey"));
            answerBytes = JsonSerializer.SerializeToUtf8Bytes(root.GetProperty("answers"), CoreJsonContext.Default.JsonElement);
            AnswerSnapshot answers = AnswerSnapshotCodec.ParseJson(answerBytes);
            CompareBaselineSnapshot comparison = Create(profile.Definition, answers, profileId: profile.ProfileId, snapshotId: profile.SnapshotId,
                root.GetProperty("environmentContext").GetString()!, key);
            profile.EnsureAlive();
            return comparison;
        }
        finally
        {
            if (answerBytes is not null) CryptographicOperations.ZeroMemory(answerBytes);
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    public static CompareBaselineSnapshot Create(Definition definition, AnswerSnapshot answers, Guid profileId,
        Guid snapshotId, string environmentContext, ProfileSecretCommitment? commitment = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(environmentContext);
        if (profileId == Guid.Empty || snapshotId == Guid.Empty || environmentContext.Length is 0 or > 256)
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        byte[] boundedAnswers = AnswerSnapshotCodec.Serialize(answers);
        try
        {
            if (boundedAnswers.Length > ProfileContainerPolicy.MaximumPayloadBytes)
                throw new ProfileException(ProfileFailureCode.LimitExceeded);
            var projection = new Projection(profileId: profileId, familyId: definition.FamilyId, environmentContext, commitment);
            using JsonDocument document = JsonDocument.Parse(boundedAnswers, ProfilePayloadCodec.DocumentOptions);
            _ = projection.Project(definition.Preparation.Configuration, document.RootElement.GetProperty("values"),
                DefinitionPath.Parse(""), out JsonNode? projected);
            JsonObject values = projected as JsonObject ?? new JsonObject();
            var root = new JsonObject
            {
                ["comparisonContractVersion"] = ConfiguratorVersion.Current,
                ["purpose"] = "configuration-comparison",
                ["profileId"] = profileId,
                ["snapshotId"] = snapshotId,
                ["familyId"] = definition.FamilyId,
                ["definitionRevision"] = definition.Revision,
                ["definitionDigest"] = definition.Digest.Value,
                ["structure"] = Structure(definition.Preparation.Configuration),
                ["values"] = values,
                ["keyId"] = commitment is null ? null : JsonValue.Create(commitment.KeyId),
                ["contextTag"] = commitment?.Compute(profileId: profileId, familyId: definition.FamilyId, environmentContext: environmentContext, @field: null),
                ["commitments"] = projection.Commitments
            };
            return ParseJson(JsonSerializer.SerializeToUtf8Bytes(root, CoreJsonContext.Default.JsonObject));
        }
        finally { CryptographicOperations.ZeroMemory(boundedAnswers); }
    }

    /// <summary>One recursive projection borrows the caller's commitment owner and retains only public output.</summary>
    private sealed class Projection(Guid profileId, Guid familyId, string environmentContext,
        ProfileSecretCommitment? commitment)
    {
        internal JsonObject Commitments { get; } = new();

        internal bool Project(DefinitionNode node, JsonElement supplied, DefinitionPath path,
            out JsonNode? projectedValue, bool stableField = true)
        {
            projectedValue = null;
            if (DefinitionSensitivityPolicy.SensitivityOf(node) != FieldSensitivity.Public)
            {
                Commit(path, supplied, stableField);
                return false;
            }
            if (supplied.ValueKind == JsonValueKind.Null) return node.IsNullable;
            if (node.Variants.Count != 0)
                return DefinitionValidator.SelectVariant(node, supplied) is { } selected &&
                    Project(selected, supplied, path, out projectedValue, stableField);
            if (node.Type == DefinitionNodeType.Mapping)
                return ProjectMapping(node, supplied, path, out projectedValue, stableField);
            if (node.Type == DefinitionNodeType.Sequence)
                return ProjectSequence(node, supplied, path, out projectedValue, stableField);
            if (!DefinitionValidator.ValueValid(node, supplied)) return false;
            projectedValue = JsonNode.Parse(supplied.GetRawText());
            return true;
        }

        private bool ProjectMapping(DefinitionNode node, JsonElement supplied, DefinitionPath path,
            out JsonNode? projectedValue, bool stableField)
        {
            projectedValue = null;
            if (supplied.ValueKind != JsonValueKind.Object) return false;
            var mapping = new JsonObject();
            foreach (var field in node.Properties)
                if (supplied.TryGetProperty(field.Key, out JsonElement child) &&
                    Project(field.Value, child, DefinitionPath.FromSegments(path.Segments.Append(field.Key)),
                        out JsonNode? childProjection, stableField))
                    mapping[field.Key] = childProjection;
            // Dynamic names never become comparison paths. Equality may cover this whole fixed container.
            if (node.AdditionalProperties is not null &&
                supplied.EnumerateObject().Any(property => !node.Properties.ContainsKey(property.Name)))
                Commit(path, supplied, stableField);
            projectedValue = mapping;
            return true;
        }

        private bool ProjectSequence(DefinitionNode node, JsonElement supplied, DefinitionPath path,
            out JsonNode? projectedValue, bool stableField)
        {
            projectedValue = null;
            if (supplied.ValueKind != JsonValueKind.Array) return false;
            if (FieldDefinition.EffectiveSensitivity(node) != FieldSensitivity.Public)
            {
                Commit(path, supplied, stableField);
                return false;
            }
            var sequence = new JsonArray();
            foreach (JsonElement item in supplied.EnumerateArray())
            {
                if (!Project(node.Items!, item, path, out JsonNode? itemProjection, stableField: false)) return false;
                sequence.Add(itemProjection);
            }
            projectedValue = sequence;
            return true;
        }

        private void Commit(DefinitionPath path, JsonElement supplied, bool stableField)
        {
            if (stableField && commitment is not null)
                Commitments[path.ToPointer()] =
                    commitment.Compute(profileId: profileId, familyId: familyId, environmentContext: environmentContext, @field: path.ToPointer(), supplied);
        }
    }

    public static byte[] Serialize(CompareBaselineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.SerializeToUtf8Bytes(snapshot.Document, CoreJsonContext.Default.JsonElement);
    }

    public static CompareBaselineSnapshot ParseJson(ReadOnlyMemory<byte> encoded)
    {
        if (encoded.Length is 0 or > ProfileContainerPolicy.MaximumPayloadBytes)
            throw new ProfileException(ProfileFailureCode.LimitExceeded);
        try
        {
            using JsonDocument document = JsonDocument.Parse(encoded, new JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                MaxDepth = 2 * CompositionLimits.DefaultNestingDepth + 8
            });
            JsonElement root = document.RootElement;
            CompareBaselineAdmission.Validate(root);
            return new CompareBaselineSnapshot(root);
        }
        catch (ProfileException) { throw; }
        catch (CompositionException) { throw new ProfileException(ProfileFailureCode.LimitExceeded); }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException
            or ArgumentException or FormatException or DefinitionException or OverflowException)
        {
            // Containment reason: Reject malformed comparison snapshots without disclosing their member data.
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        }
    }

    private static bool HasMatchingIdentity(CompareBaselineSnapshot before, CompareBaselineSnapshot after, Guid keyId) =>
        before.KeyId == keyId && after.KeyId == keyId &&
        before.ProfileId == after.ProfileId && before.FamilyId == after.FamilyId;

    public static ProfileComparisonResult CompareProtected(CompareBaselineSnapshot before, CompareBaselineSnapshot after,
        string fieldIdentity, string environmentContext, ProfileSecretCommitment? heldKey)
    {
        if (heldKey is null)
            return ProfileComparisonResult.Unavailable;
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (!HasMatchingIdentity(before: before, after: after, heldKey.KeyId))
            return ProfileComparisonResult.Unavailable;
        ArgumentNullException.ThrowIfNull(environmentContext);
        string context = heldKey.Compute(profileId: before.ProfileId, familyId: before.FamilyId, environmentContext: environmentContext, @field: null);
        if (before.ContextTag != context || after.ContextTag != context ||
            !before.Commitments.TryGetValue(fieldIdentity, out string? left) ||
            !after.Commitments.TryGetValue(fieldIdentity, out string? right))
            return ProfileComparisonResult.Unavailable;
        return left == right ? ProfileComparisonResult.Unchanged : ProfileComparisonResult.Changed;
    }

    private static JsonObject Structure(DefinitionNode node)
    {
        bool isPublic = DefinitionSensitivityPolicy.SensitivityOf(node) == FieldSensitivity.Public;
        var result = new JsonObject { ["type"] = node.JsonType, ["nullable"] = node.IsNullable, ["public"] = isPublic };
        if (!isPublic) return result;
        if (node.Properties.Count != 0)
        {
            var properties = new JsonObject();
            foreach (var property in node.Properties) properties[property.Key] = Structure(property.Value);
            result["properties"] = properties;
        }
        if (node.Items is not null) result["items"] = Structure(node.Items);
        if (node.Variants.Count != 0)
            result["variants"] = new JsonArray(node.Variants.Select(variant => (JsonNode?)Structure(variant)).ToArray());
        return result;
    }
}
