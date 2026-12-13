namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using System.Text.Json.Nodes;
using static EnvSchemaReader;
using static EnvSchemaValues;

internal sealed class EnvSchemaFieldMetadata(Work work, bool reviewed)
{
    private readonly JsonArray _links = [];
    private readonly JsonArray _tags = [];
    private readonly JsonArray _examples = [];

    internal ImmutableArray<string> Tags => [.. _tags.Select(tag => tag!.GetValue<string>())];

    internal string? Apply(Item item, JsonObject schema, JsonObject extension, string valueType)
    {
        string? publicDefault = ReadDefault(item, extension);
        if (item.Description is { Length: > 0 } description)
        {
            if (reviewed && SafeText(description, 1024))
            {
                schema["description"] = description;
                work.Row(classification: "retained", code: "description", item.At);
            }
            else work.Row(classification: "discarded", code: "description-not-public", item.At);
        }
        foreach (Directive directive in item.Directives)
        {
            if (!HasExecutableShape(directive.Argument, outermost: true))
                ApplyDirective(directive, schema: schema, @extension: extension, valueType);
        }
        if (_links.Count != 0) extension["guidance"] = new JsonObject { ["links"] = _links };
        if (reviewed && _tags.Count != 0) extension["tags"] = _tags;
        if (_examples.Count != 0) schema["examples"] = _examples;
        return publicDefault;
    }

    private string? ReadDefault(Item item, JsonObject extension)
    {
        if (item.Expression || item.Literal is not { } sourceDefault) return null;
        if (!reviewed || !SafeText(sourceDefault, 1024, empty: true))
        {
            work.Row(classification: "discarded", code: "default-not-public", item.At);
            return null;
        }
        if (sourceDefault.Length != 0) extension["defaultText"] = sourceDefault;
        work.Row(classification: "retained", code: "descriptive-default", item.At);
        return sourceDefault;
    }

    private void ApplyDirective(Directive directive, JsonObject schema, JsonObject extension, string valueType)
    {
        switch (directive.Name)
        {
            case "deprecated":
                schema["deprecated"] = true;
                if (reviewed && OneText(directive.Argument, out string message) && SafeText(message, 2048))
                    extension["deprecationMessage"] = message;
                else if (directive.Argument is not null) work.Row(classification: "discarded", code: "deprecation-text", directive.At);
                work.Row(classification: "retained", code: "deprecation", directive.At);
                break;
            case "docs": ReadLink(directive); break;
            case "tag": ReadTags(directive); break;
            case "placeholder": ReadPlaceholder(directive, extension, valueType); break;
            case "example": ReadExample(directive, valueType); break;
        }
    }

    private void ReadLink(Directive directive)
    {
        if (reviewed && _links.Count < 4 &&
            directive.Argument?.Members is [{ Name: null, Value: { Form: '\0' } title },
            { Name: null, Value: { Form: '\0' } url }] &&
            SafeText(title.Text, 128) && SafeLink(url.Text))
        {
            _links.Add(new JsonObject { ["title"] = title.Text, ["url"] = url.Text });
            work.Row(classification: "retained", code: "docs-link", directive.At);
        }
        else work.Row(classification: "discarded", code: "docs-link", directive.At);
    }

    private void ReadTags(Directive directive)
    {
        if (directive.Argument?.Members is { Count: > 0 } members)
        {
            foreach (Argument tag in members)
            {
                if (_tags.Count < DefinitionTags.MaximumCount && tag is { Name: null, Value: { Form: '\0' } atom }
                    && DefinitionTags.IsSlug(atom.Text) && !_tags.Any(t => t!.GetValue<string>() == atom.Text))
                    _tags.Add(atom.Text);
                else work.Refusal("env-schema-tag", directive.At);
            }
        }
        else work.Refusal("env-schema-tag", directive.At);
        work.Row(classification: reviewed ? "retained" : "discarded", code: "tag", directive.At);
    }

    private void ReadPlaceholder(Directive directive, JsonObject extension, string valueType)
    {
        if (reviewed && valueType != "boolean" && OneText(directive.Argument, out string hint) && SafeText(hint, 256))
        {
            extension["placeholder"] = hint;
            work.Row(classification: "retained", code: "placeholder", directive.At);
        }
        else work.Row(classification: "discarded", code: "placeholder", directive.At);
    }

    private void ReadExample(Directive directive, string valueType)
    {
        if (reviewed && _examples.Count < 16 && OneText(directive.Argument, out string example)
            && SafeText(example, 1024) && Example(@type: valueType, text: example) is { } typed)
        {
            _examples.Add(typed);
            work.Row(classification: "retained", code: "example", directive.At);
        }
        else work.Row(classification: "discarded", code: "example", directive.At);
    }
}
