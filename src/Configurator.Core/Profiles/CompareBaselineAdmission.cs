namespace Configurator.Core.Profiles;

using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

/// <summary>Admits the comparison envelope and its public projection under one shared structural budget.</summary>
internal static class CompareBaselineAdmission
{
    internal static void Validate(JsonElement root)
    {
        ValidateEnvelope(root);
        ValidateIdentity(root);
        JsonElement structure = root.GetProperty("structure");
        var budget = new CompositionBudget(CompositionLimits.Default);
        ValidateStructure(structure, budget, 1);
        JsonElement values = root.GetProperty("values");
        if (structure.GetProperty("type").GetString() != "object" ||
            (structure.GetProperty("public").GetBoolean()
                ? !ValuesValid(structure: structure, value: values, budget, 1)
                : values.EnumerateObject().Any()))
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        ValidateCommitments(root, budget);
    }

    private static void ValidateEnvelope(JsonElement root)
    {
        string[] names = ["comparisonContractVersion", "purpose", "profileId", "snapshotId", "familyId",
            "definitionRevision", "definitionDigest", "structure", "values", "keyId", "contextTag", "commitments"];
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != names.Length ||
            root.EnumerateObject().Any(property => !names.Contains(property.Name, StringComparer.Ordinal)) ||
            root.GetProperty("comparisonContractVersion").GetString() != ConfiguratorVersion.Current ||
            root.GetProperty("purpose").GetString() != "configuration-comparison")
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
    }

    private static void ValidateIdentity(JsonElement root)
    {
        if (root.GetProperty("profileId").GetGuid() == Guid.Empty ||
            root.GetProperty("snapshotId").GetGuid() == Guid.Empty ||
            root.GetProperty("familyId").GetGuid() == Guid.Empty ||
            root.GetProperty("definitionRevision").GetInt64() < 1 ||
            root.GetProperty("structure").ValueKind != JsonValueKind.Object ||
            root.GetProperty("values").ValueKind != JsonValueKind.Object ||
            root.GetProperty("commitments").ValueKind != JsonValueKind.Object)
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
    }

    private static void ValidateCommitments(JsonElement root, CompositionBudget budget)
    {
        JsonElement key = root.GetProperty("keyId");
        string? context = root.GetProperty("contextTag").GetString();
        if (key.ValueKind == JsonValueKind.Null
            ? context is not null || root.GetProperty("commitments").EnumerateObject().Any()
            : key.GetGuid() == Guid.Empty || !ArtifactDigest.TryParse(context, out _))
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        int count = 0;
        foreach (JsonProperty property in root.GetProperty("commitments").EnumerateObject())
        {
            if (++count > CompositionLimits.DefaultMappingEntries)
                throw new ProfileException(ProfileFailureCode.LimitExceeded);
            budget.Scalar(property.Name);
            _ = DefinitionPath.Parse(property.Name);
            if (!ArtifactDigest.TryParse(property.Value.GetString(), out _))
                throw new ProfileException(ProfileFailureCode.InvalidPayload);
        }
    }

    private static void ValidateStructure(JsonElement node, CompositionBudget budget, int depth)
    {
        budget.Node(depth);
        ValidateNode(node);
        string type = ReadType(node);
        bool properties = node.TryGetProperty("properties", out JsonElement members);
        bool items = node.TryGetProperty("items", out JsonElement item);
        bool variants = node.TryGetProperty("variants", out JsonElement branches);
        if (properties && (type != "object" || members.ValueKind != JsonValueKind.Object ||
            members.EnumerateObject().Count() > CompositionLimits.DefaultMappingEntries))
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        ValidateItems(node, type, items);
        if (variants) ValidateVariants(branches, type, properties);
        ValidateChildren(members: members, item: item, branches: branches, budget, depth);
    }

    private static void ValidateNode(JsonElement node)
    {
        string[] allowed = ["type", "nullable", "public", "properties", "items", "variants"];
        if (node.ValueKind != JsonValueKind.Object ||
            node.EnumerateObject().Any(property => !allowed.Contains(property.Name, StringComparer.Ordinal)) ||
            node.GetProperty("nullable").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            node.GetProperty("public").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
    }

    private static string ReadType(JsonElement node)
    {
        string? type = node.GetProperty("type").GetString();
        if (type is not ("object" or "array" or "string" or "integer" or "number" or "boolean") ||
            !node.GetProperty("public").GetBoolean() && node.EnumerateObject().Count() != 3)
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        return type;
    }

    private static void ValidateItems(JsonElement node, string type, bool items)
    {
        if (items && type != "array" || type == "array" && node.GetProperty("public").GetBoolean() && !items)
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
    }

    private static void ValidateVariants(JsonElement branches, string type, bool properties)
    {
        if (type != "object" || properties || branches.ValueKind != JsonValueKind.Array ||
            branches.GetArrayLength() is < 2 or > 16)
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
    }

    private static void ValidateChildren(JsonElement members, JsonElement item, JsonElement branches,
        CompositionBudget budget, int depth)
    {
        if (members.ValueKind != JsonValueKind.Undefined)
            foreach (JsonProperty property in members.EnumerateObject())
            {
                budget.Scalar(property.Name);
                DefinitionProfile.ValidateScalar(property.Name);
                ValidateStructure(property.Value, budget, depth + 1);
            }
        if (item.ValueKind != JsonValueKind.Undefined) ValidateStructure(item, budget, depth + 1);
        if (branches.ValueKind != JsonValueKind.Undefined)
            foreach (JsonElement branch in branches.EnumerateArray())
            {
                ValidateStructure(branch, budget, depth + 1);
                if (branch.GetProperty("type").GetString() != "object")
                    throw new ProfileException(ProfileFailureCode.InvalidPayload);
            }
    }

    private static bool ValuesValid(JsonElement structure, JsonElement value, CompositionBudget budget, int depth)
    {
        budget.Node(depth);
        if (!structure.GetProperty("public").GetBoolean()) return false;
        if (value.ValueKind == JsonValueKind.Null) return structure.GetProperty("nullable").GetBoolean();
        if (structure.TryGetProperty("variants", out JsonElement variants))
            return variants.EnumerateArray().Any(branch => ValuesValid(structure: branch, value: value, budget, depth + 1));
        string? type = structure.GetProperty("type").GetString();
        switch (type)
        {
            case "object":
                return MappingValid(structure: structure, value: value, budget, depth);
            case "array":
                return SequenceValid(structure: structure, value: value, budget, depth);
            default:
                return ScalarValid(type, value, budget);
        }
    }

    private static bool MappingValid(JsonElement structure, JsonElement value, CompositionBudget budget, int depth)
    {
        if (value.ValueKind != JsonValueKind.Object ||
            value.EnumerateObject().Count() > CompositionLimits.DefaultMappingEntries) return false;
        foreach (JsonProperty property in value.EnumerateObject())
        {
            budget.Scalar(property.Name);
            if (!structure.TryGetProperty("properties", out JsonElement properties) ||
                !properties.TryGetProperty(property.Name, out JsonElement child) ||
                !ValuesValid(structure: child, value: property.Value, budget, depth + 1)) return false;
        }
        return true;
    }

    private static bool SequenceValid(JsonElement structure, JsonElement value, CompositionBudget budget, int depth)
    {
        if (value.ValueKind != JsonValueKind.Array ||
            value.GetArrayLength() > CompositionLimits.DefaultSequenceEntries) return false;
        JsonElement item = structure.GetProperty("items");
        if (ContainsProtected(item)) return false;
        return value.EnumerateArray().All(element => ValuesValid(structure: item, value: element, budget, depth + 1));
    }

    private static bool ScalarValid(string? type, JsonElement value, CompositionBudget budget)
    {
        switch (type)
        {
            case "string":
                if (value.ValueKind != JsonValueKind.String) return false;
                budget.Scalar(value.GetString());
                DefinitionProfile.ValidateScalar(value.GetString()!);
                return true;
            case "integer": return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _);
            case "number": return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _);
            case "boolean": return value.ValueKind is JsonValueKind.True or JsonValueKind.False;
            default: return false;
        }
    }

    private static bool ContainsProtected(JsonElement structure) =>
        !structure.GetProperty("public").GetBoolean() ||
        structure.TryGetProperty("properties", out JsonElement properties) &&
            properties.EnumerateObject().Any(property => ContainsProtected(property.Value)) ||
        structure.TryGetProperty("items", out JsonElement items) && ContainsProtected(items) ||
        structure.TryGetProperty("variants", out JsonElement variants) && variants.EnumerateArray().Any(ContainsProtected);
}
