namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

/// <summary>Checks a proposed field replacement without retaining drafts or changing the accepted answers.</summary>
internal static class DefinitionFieldValueAdmission
{
    internal const string BudgetExceeded = "answer-budget-exceeded";

    internal static bool AcceptsShape(DefinitionNode node, JsonElement? value)
    {
        if (value is not { } typed || typed.ValueKind == JsonValueKind.Null && node.IsNullable) return true;
        return node.Type switch
        {
            DefinitionNodeType.Mapping => typed.ValueKind == JsonValueKind.Object,
            DefinitionNodeType.Sequence => typed.ValueKind == JsonValueKind.Array,
            _ => true
        };
    }

    internal static bool TryValue(FieldDefinition field, string text, out JsonElement? value)
    {
        value = null;
        if (text.Length > CompositionLimits.DefaultScalarCharacters) return false;
        switch (field.Type)
        {
            case "array":
            case "object":
                if (text.Length == 0) return true;
                try
                {
                    using JsonDocument document = JsonDocument.Parse(
                        text, new JsonDocumentOptions { MaxDepth = CompositionLimits.DefaultNestingDepth });
                    JsonValueKind required = field.Node.Type == DefinitionNodeType.Sequence
                        ? JsonValueKind.Array : JsonValueKind.Object;
                    if (document.RootElement.ValueKind != required &&
                        !(document.RootElement.ValueKind == JsonValueKind.Null && field.Node.IsNullable)) return false;
                    value = document.RootElement.Clone();
                    return true;
                }
                catch (JsonException)
                {
                    return false;
                }
            default:
                return DefinitionScalarEditing.TryParse(@type: field.Type, text: text, field.Constraints, out value);
        }
    }

    internal static string? CheckBudget(long revision, IReadOnlyDictionary<string, JsonElement> supplied,
        IEnumerable<DefinitionPath> omitted, FieldDefinition field, int textLength, JsonElement? candidate)
    {
        if (textLength > CompositionLimits.DefaultScalarCharacters) return BudgetExceeded;

        var proposed = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach ((string name, JsonElement value) in supplied)
            if (name != field.Name) proposed.Add(name, value);
        if (candidate is { } replacement) proposed[field.Name] = replacement;
        try
        {
            _ = new AnswerSnapshot(revision, proposed,
                omitted.Where(path => !DefinitionSuppliedValue.ContainsField(proposed, path)));
            return null;
        }
        catch (DefinitionException exception)
        {
            return exception.Code is "answer-limit" or "scalar-invalid" or "document-limit"
                ? BudgetExceeded : "answer-invalid";
        }
    }

    internal static bool AllowsDraft(DefinitionSessionPrivacy privacy, PreparationDefinition definition,
        FieldDefinition field, string text, JsonElement? candidate)
    {
        if (privacy != DefinitionSessionPrivacy.BrowserNoSecrets || candidate is null && text.Length == 0) return true;
        DefinitionNode schema = field.Node;
        bool inheritedSecret = DefinitionSecretPolicy.IsSecret(definition.Configuration);
        if (DefinitionSecretPolicy.IsSecret(schema, inheritedSecret)) return false;
        if (schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)) return true;

        // For malformed input the candidate can be the previous accepted value. Inspect the actual draft.
        try
        {
            using JsonDocument parsed = JsonDocument.Parse(text,
                new JsonDocumentOptions { MaxDepth = CompositionLimits.DefaultNestingDepth });
            return !DefinitionSecretPolicy.ContainsSecret(schema, parsed.RootElement, inheritedSecret);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
