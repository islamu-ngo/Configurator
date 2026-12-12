namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json;
using System.Text.Json.Nodes;
using static EnvSchemaReader;
using static EnvSchemaValues;
using static EnvSchemaTypes;

internal sealed record EnvSchemaColumn(EnvSchemaField Field, JsonObject Schema, JsonObject Binding, HashSet<string> Reads)
{
    internal bool IsInput => !Field.Internal && !Field.Derived;
}

/// <summary>Classifies a single declaration before selection or final binding admission.</summary>
internal sealed class EnvSchemaFieldLowering(Item item, EnvSchemaPolicy policy, Work work)
{
    private readonly EnvSchemaDirectives _directives = new(work);
    private readonly JsonObject _schema = new() { ["type"] = "string" };
    private readonly JsonObject _extension = new();
    private JsonObject? _generation;
    private JsonObject? _derived;
    private bool _manual;

    internal EnvSchemaColumn Classify(EnvSchemaImportOptions options, bool project, bool protectedKey)
    {
        _directives.Read(item);
        ReadExpression(options.Unsupported);
        EnvSchemaLiteralState literal = item.Expression ? EnvSchemaLiteralState.Absent : item.Literal switch
        {
            null => EnvSchemaLiteralState.Absent,
            "" => EnvSchemaLiteralState.Empty,
            _ => EnvSchemaLiteralState.Present
        };
        bool required = IsRequired(literal);
        bool sensitive = protectedKey || _directives.Protection == true;
        _extension["sensitivity"] = sensitive ? "secret" : "public";
        _schema["x-configurator"] = _extension;
        JsonObject binding = CreateBinding(sensitive);
        if (_derived is not null) required = false;
        ApplyConstraint(binding, sensitive);
        string valueType = _schema["type"]!.GetValue<string>();
        ApplyGeneration(valueType, required);
        bool reviewed = !sensitive && options.Metadata == EnvSchemaMetadata.Reviewed;
        var metadata = new EnvSchemaFieldMetadata(work, reviewed);
        string? publicDefault = metadata.Apply(item, schema: _schema, @extension: _extension, valueType);
        ProveField();
        work.Row(classification: "retained", code: "field", item.At);
        var field = new EnvSchemaField(item.Key, item.At, valueType, @required: required, sensitive: sensitive,
            internalField: _directives.Internal, requiresManualInput: _manual, literal, publicDefault,
            project || reviewed ? metadata.Tags : [], _derived is not null);
        return new(field, Schema: _schema, Binding: binding, policy.Reads(item));
    }

    private bool IsRequired(EnvSchemaLiteralState literal) =>
        _directives.Presence ?? (policy.Required == "true" || policy.Required == "infer" &&
            (literal == EnvSchemaLiteralState.Present || _manual || _generation is not null));

    private void ReadExpression(EnvSchemaUnsupportedPolicy unsupported)
    {
        if (!item.Expression || item.Literal is not { } expression) return;
        if (Calls(expression, out string function, out string args))
            ReadCall(function: function, args: args, unsupported);
        else if (item.Formula is { Form: '\0' } reference)
            _derived = StaticExpression(reference);
        else
            work.Refusal("env-schema-expression", item.At);

        if (_derived is null && item.Formula is { Form: '\0' } && expression.StartsWith('$'))
            work.Refusal("env-schema-expression", item.At);
        if (MissingInference()) work.Refusal("env-schema-inference", item.At);
    }

    private bool MissingInference() => policy.Required == "infer" && _directives.Presence is null &&
        !_manual && _generation is null && _derived is null;

    private void ReadCall(string function, string args, EnvSchemaUnsupportedPolicy unsupported)
    {
        bool resolver = function is "op" or "awsSecret" or "varlock" or "keychain";
        if (resolver && SingleArgument(args))
        {
            if (unsupported != EnvSchemaUnsupportedPolicy.ManualSecret)
                work.Refusal("env-schema-resolver", item.At);
            else
            {
                _manual = true;
                work.Row(classification: "converted", code: "manual-application-value", item.At);
            }
            return;
        }
        if (function is "randomHex" or "randomString" or "uuidv4" or "md5")
        {
            _generation = Generator(function: function, args: args);
            if (_generation is null) work.Refusal("env-schema-generator", item.At);
            else work.Row(classification: "converted", code: "local-generation", item.At);
            return;
        }
        if (item.Formula is { } formula) _derived = StaticExpression(formula);
        if (_derived is null || resolver)
            work.Refusal("env-schema-expression", item.At);
    }

    private JsonObject CreateBinding(bool sensitive)
    {
        JsonObject? when = ReadGuard(sensitive);
        JsonObject binding;
        if (_derived is null) binding = new() { ["from"] = "/" + item.Key };
        else
        {
            if (_directives.Type is not null || _directives.Presence is not null || _directives.Internal ||
                sensitive && ContainsTextLiteral(_derived))
                work.Refusal("env-schema-expression", item.At);
            binding = new() { ["derive"] = _derived };
            work.Row(classification: "converted", code: "derived-binding", item.At);
        }
        if (when is not null)
        {
            binding["when"] = when.DeepClone();
            if (_derived is null) _extension["applicableWhen"] = when;
        }
        return binding;
    }

    private JsonObject? ReadGuard(bool sensitive)
    {
        if (_directives.Guard is not { } guard) return null;
        Value? predicate = Unwrap(guard.Argument);
        JsonObject? when = predicate is null ? null : StaticPredicate(predicate, policy.Selector);
        if (when is null || sensitive && ContainsTextLiteral(when))
            work.Refusal("env-schema-condition", guard.At);
        else work.Row(classification: "converted", code: "condition", guard.At);
        return when;
    }

    private void ApplyConstraint(JsonObject binding, bool sensitive)
    {
        if (_directives.Type is not { } type) return;
        if (!ApplyProjectedType(type.Argument!, schema: _schema, @extension: _extension, binding: binding, out bool narrow)
            || sensitive && HasTextConstraint(schema: _schema, @extension: _extension))
        {
            work.Refusal("env-schema-constraint", type.At);
            return;
        }
        work.Row(classification: "converted", code: "type-constraint", type.At);
        if (narrow) work.Row(classification: "advisory", code: "narrow-format", type.At);
    }

    private void ApplyGeneration(string valueType, bool required)
    {
        if (required && valueType == "string") _extension["notBlank"] = true;
        if (_generation is null) return;
        if (valueType != "string") work.Refusal("env-schema-constraint", item.At);
        else _extension["secret"] = _generation;
    }

    private void ProveField()
    {
        if (_directives.Type is null && _generation is null) return;
        try
        {
            using var proof = JsonDocument.Parse(_schema.ToJsonString());
            _ = DefinitionNodeReader.Read(proof.RootElement, new SortedSet<string>(StringComparer.Ordinal),
                publicAncestors: true, proof.RootElement, [], work.Budget, 2);
        }
        catch (DefinitionException) { work.Refusal("env-schema-admission", _directives.Type?.At ?? item.At); }
    }
}
