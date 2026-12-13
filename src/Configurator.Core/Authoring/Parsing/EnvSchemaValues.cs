namespace Configurator.Core.Definitions.Authoring;

using System.Globalization;
using System.Text.Json.Nodes;
using Configurator.Core.Dotenv;
using static EnvSchemaReader;

internal static class EnvSchemaValues
{
    internal static Value? Unwrap(Value? v) => v?.Members is [{ Name: null } a] ? a.Value : v;
    internal static string? RefKey(Value v) => v is { Form: '\0', Quoted: false } &&
        v.Text.StartsWith('$') && DotenvCodec.IsEnvironmentKey(v.Text[1..]) ? v.Text[1..] : null;
    private static JsonObject Reference(string key) => new() { ["scope"] = "root", ["path"] = "/" + key };
    internal static JsonObject? StaticExpression(Value v, int depth = 1)
    {
        if (depth > 8) return null;
        if (RefKey(v) is { } key) return new() { ["op"] = "ref", ["reference"] = Reference(key) };
        if (Scalar(v) is { } scalar) return new() { ["op"] = "literal", ["value"] = scalar };
        return Operation(v, depth);
    }

    private static JsonObject? Operation(Value v, int depth)
    {
        string? operation = v.Text switch
        {
            "concat" or "lower" or "upper" or "slug" => v.Text,
            "urlHost" => "url-host",
            "urlOrigin" => "url-origin",
            _ => null
        };
        if (operation is null || v.Form != '(' || v.Members is not { Count: >= 1 and <= 16 } args ||
            operation != "concat" && args.Count != 1) return null;
        JsonArray operands = [];
        foreach (Argument arg in args)
        {
            if (arg.Name is not null || StaticExpression(arg.Value, depth + 1) is not { } operand) return null;
            operands.Add(operand);
        }
        return new() { ["op"] = operation, ["operands"] = operands };
    }

    internal static JsonObject? StaticPredicate(Value v, string? selector, int depth = 1)
    {
        if (depth > 8 || v.Form != '(' || v.Members is not { Count: >= 1 and <= 16 } args ||
            args.Any(a => a.Name is not null)) return null;
        return v.Text switch
        {
            "and" or "or" or "not" => LogicalPredicate(v.Text, args, selector, depth),
            "forEnv" when selector is not null && args.Count == 1 => ForEnvironment(selector, args[0].Value),
            "eq" when args.Count == 2 && RefKey(args[0].Value) is { } target => Compare(target, args[1].Value),
            "isEmpty" when args.Count == 1 && RefKey(args[0].Value) is { } target => IsEmpty(target),
            _ => null
        };
    }

    private static JsonObject? LogicalPredicate(string operation, List<Argument> args, string? selector, int depth)
    {
        if (operation == "not" && args.Count != 1) return null;
        JsonArray operands = [];
        foreach (Argument argument in args)
        {
            if (StaticPredicate(argument.Value, selector, depth + 1) is not { } operand) return null;
            operands.Add(operand);
        }
        return new() { ["op"] = operation switch { "and" => "all", "or" => "any", _ => "not" }, ["operands"] = operands };
    }

    private static JsonObject? ForEnvironment(string selector, Value operand) =>
        Scalar(operand) is { } env && env.TryGetValue<string>(out _) ? Equal(selector, env) : null;

    private static JsonObject? Compare(string target, Value operand)
    {
        if (RefKey(operand) is { } other)
            return new() { ["op"] = "equalsRef", ["reference"] = Reference(target), ["otherReference"] = Reference(other) };
        return Scalar(operand) is { } value ? Equal(target, value) : null;
    }

    private static JsonObject Equal(string name, JsonValue value)
        => new() { ["op"] = "equals", ["reference"] = Reference(name), ["value"] = value };

    private static JsonObject IsEmpty(string target) => new()
    {
        ["op"] = "any",
        ["operands"] = new JsonArray(
            new JsonObject
            {
                ["op"] = "not",
                ["operands"] = new JsonArray(
                    new JsonObject { ["op"] = "exists", ["reference"] = Reference(target) })
            },
            Equal(target, JsonValue.Create("")!))
    };

    private static JsonValue? Scalar(Value v) => v.Form != '\0' ? null :
        v.Quoted && SafeText(v.Text, 1024, empty: true) ? JsonValue.Create(v.Text) :
        Flag(v, out bool b) ? JsonValue.Create(b) :
        Number(v, out decimal amount) ? JsonValue.Create(amount) : null;

    internal static bool ContainsTextLiteral(JsonNode node) => node switch
    {
        JsonObject obj => obj.Any(p => p.Key == "value" && p.Value is JsonValue value &&
            value.TryGetValue<string>(out string? text) && text.Length != 0 ||
            p.Value is JsonArray or JsonObject && ContainsTextLiteral(p.Value)),
        JsonArray list => list.Any(child => child is not null && ContainsTextLiteral(child)),
        _ => false
    };

    internal static bool OneText(Value? value, out string text)
    {
        value = value?.Members is [{ Name: null } item] ? item.Value : value;
        text = value?.Text ?? "";
        return value is { Form: '\0' };
    }
    internal static bool HasExecutableShape(Value? value, bool outermost = false) => value is not null &&
        ((!outermost && value.Form == '(' && value.Text.Length != 0) ||
            (!value.Quoted && (value.Text.Contains('`', StringComparison.Ordinal) || value.Text.Contains('$', StringComparison.Ordinal))) ||
            value.Members?.Any(member => HasExecutableShape(member.Value)) == true);
    internal static bool SafeText(string text, int limit, bool empty = false) => text.Length <= limit
        && (empty || !string.IsNullOrWhiteSpace(text)) && !text.Any(char.IsControl)
        && !text.Contains("${", StringComparison.Ordinal) && !text.Contains("{{", StringComparison.Ordinal)
        && !text.Contains("}}", StringComparison.Ordinal) && !text.Contains('<', StringComparison.Ordinal)
        && !text.Contains('>', StringComparison.Ordinal);
    internal static bool SafeLink(string text) => SafeText(text, 2048) && !text.Any(char.IsWhiteSpace)
        && Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && uri.Scheme == "https"
        && uri.Host.Length > 0 && uri.UserInfo.Length == 0 && uri.Query.Length == 0;
    internal static bool Flag(Value? value, out bool result)
    {
        result = value?.Text == "true";
        return value is { Form: '\0', Quoted: false, Text: "true" or "false" };
    }
    internal static bool Natural(Value value, out int result)
    {
        result = 0;
        return value is { Form: '\0', Quoted: false } &&
            int.TryParse(value.Text, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }
    internal static bool Number(Value value, out decimal result)
    {
        result = 0;
        return value is { Form: '\0', Quoted: false } && decimal.TryParse(value.Text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result);
    }
    internal static JsonValue? Example(string type, string text) => type switch
    {
        "string" => JsonValue.Create(text),
        "boolean" when text is "true" or "false" => JsonValue.Create(text == "true"),
        "integer" when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long i) => JsonValue.Create(i),
        "number" when Number(new(text), out decimal d) => JsonValue.Create(d),
        _ => null
    };
    internal static bool Calls(string expression, out string function, out string args)
    {
        int paren = expression.IndexOf('(', StringComparison.Ordinal);
        function = paren > 0 ? expression[..paren] : "";
        args = paren > 0 && expression.EndsWith(')') ? expression[(paren + 1)..^1].Trim() : "";
        return paren > 0 && expression.EndsWith(')') && function.All(char.IsAsciiLetterOrDigit);
    }
    internal static bool SingleArgument(string args)
    {
        if (args.Length < 3 || args[0] is not ('\'' or '"') || args[^1] != args[0]) return false;
        return args.AsSpan(start: 1, length: args.Length - 2).IndexOfAny(value0: args[0], value1: '\\', value2: '`') < 0
            && !args.Contains("${", StringComparison.Ordinal) && !args.Contains("$(", StringComparison.Ordinal);
    }
    internal static JsonObject? Generator(string function, string args)
    {
        if (!int.TryParse(args, NumberStyles.None, CultureInfo.InvariantCulture, out int length)) return null;
        if (function == "randomHex" && length is >= 32 and <= 8192 && length % 2 == 0)
            return new()
            {
                ["kind"] = "opaque-token",
                ["acquisition"] = "local",
                ["encoding"] = "hex",
                ["generation"] = new JsonObject { ["bytes"] = length / 2 }
            };
        if (function == "randomString" && length is >= 22 and <= 1024)
            return new()
            {
                ["kind"] = "password",
                ["acquisition"] = "local",
                ["constraints"] = new JsonObject { ["allowedSymbols"] = "" },
                ["generation"] = new JsonObject { ["length"] = length }
            };
        return null;
    }
}
