namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json.Nodes;
using Configurator.Core.Dotenv;
using static EnvSchemaReader;
using static EnvSchemaValues;

internal static class EnvSchemaTypes
{
    internal static bool HasTextConstraint(JsonObject schema, JsonObject extension) =>
        schema.ContainsKey("enum") || extension.ContainsKey("startsWith") ||
        extension.ContainsKey("endsWith") || extension.ContainsKey("urlOptions");

    internal static bool ApplyProjectedType(Value type, JsonObject schema, JsonObject extension, JsonObject binding,
        out bool narrow)
    {
        if (type.Text is not ("array" or "record")) return ApplyType(type, node: schema, ext: extension, out narrow);
        narrow = false;
        if (type.Quoted || type.Form != '(' || type.Members is not { Count: > 0 } args) return false;
        var compound = new Compound(type.Text == "array");
        return compound.Read(args, schema) && compound.Apply(schema: schema, @extension: extension, binding: binding, out narrow);
    }

    private sealed class Compound(bool array)
    {
        private Value? _child;
        private string? _encoding;
        private string? _separator;

        internal bool Read(List<Argument> args, JsonObject schema)
        {
            schema["type"] = array ? "array" : "object";
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Argument argument in args)
                if (argument.Name is not { } name || !names.Add(name) || !ReadOption(name, argument.Value, schema))
                    return false;
            return true;
        }

        private bool ReadOption(string name, Value value, JsonObject schema)
        {
            if (name == (array ? "items" : "values")) _child = value;
            else if (name == "encoding" && value is { Form: '\0', Quoted: false, Text: "json" or "delimiter" })
                _encoding = value.Text;
            else if (name == "separator" && value is { Form: '\0', Quoted: true })
                _separator = value.Text;
            else if (IsSizeOption(name) && Natural(value, out int limit) && limit <= 4096)
                schema[name] = limit;
            else return false;
            return true;
        }

        private bool IsSizeOption(string name) =>
            array ? name is "minItems" or "maxItems" : name is "minProperties" or "maxProperties";

        private bool ValidEncoding() => _encoding switch
        {
            "json" => _separator is null,
            "delimiter" => array && DotenvCompoundValue.IsSeparator(_separator),
            _ => false
        };

        internal bool Apply(JsonObject schema, JsonObject extension, JsonObject binding, out bool narrow)
        {
            narrow = false;
            if (_child is null || !ValidEncoding()) return false;
            var nested = new JsonObject { ["type"] = "string" };
            var metadata = new JsonObject { ["sensitivity"] = extension["sensitivity"]!.DeepClone() };
            if (!ApplyType(_child, node: nested, ext: metadata, out narrow)) return false;
            if (metadata["sensitivity"]!.GetValue<string>() == "secret" &&
                HasTextConstraint(schema: nested, @extension: metadata)) return false;
            nested["x-configurator"] = metadata;
            schema[array ? "items" : "additionalProperties"] = nested;
            binding["encoding"] = _encoding;
            if (_separator is not null) binding["separator"] = _separator;
            return true;
        }
    }

    private static bool ApplyType(Value type, JsonObject node, JsonObject ext, out bool narrow)
    {
        narrow = false;
        if (type.Quoted || type.Form is not ('\0' or '(')) return false;
        List<Argument> args = type.Members ?? [];
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in args)
            if (a.Name is not null && !labels.Add(a.Name)) return false;
        return ApplyScalar(type.Text, args, labels, node: node, ext: ext, out narrow);
    }

    private static bool ApplyScalar(string type, List<Argument> args, HashSet<string> labels,
        JsonObject node, JsonObject ext, out bool narrow)
    {
        narrow = false;
        switch (type)
        {
            case "string": return ApplyString(args, labels, node: node, ext: ext);
            case "number": return ApplyNumber(args, node);
            case "boolean": node["type"] = "boolean"; return args.Count == 0;
            case "port":
                node["type"] = "integer";
                node["minimum"] = 1;
                node["maximum"] = 65535;
                return args.Count == 0;
            case "enum": return ApplyEnum(args, node);
            case "url": return ApplyUrl(args, node: node, ext: ext);
            default: return ApplyFormat(type, args, node, out narrow);
        }
    }

    private static bool ApplyString(List<Argument> args, HashSet<string> labels, JsonObject node, JsonObject ext)
    {
        foreach (Argument argument in args)
            if (!ApplyStringOption(argument, node: node, ext: ext)) return false;
        return !(labels.Contains("isLength") && (labels.Contains("minLength") || labels.Contains("maxLength")));
    }

    private static bool ApplyStringOption(Argument a, JsonObject node, JsonObject ext)
    {
        if (a.Name is "startsWith" or "endsWith" && a.Value.Form == '\0' && SafeText(a.Value.Text, 1024))
            ext[a.Name] = a.Value.Text;
        else if (a.Name is "minLength" or "maxLength" or "isLength" && Natural(a.Value, out int length))
        {
            if (a.Name != "maxLength") node["minLength"] = length;
            if (a.Name != "minLength") node["maxLength"] = length;
        }
        else return false;
        return true;
    }

    private static bool ApplyNumber(List<Argument> args, JsonObject node)
    {
        node["type"] = "number";
        foreach (Argument a in args)
        {
            if (a.Name == "isInt" && Flag(a.Value, out bool integer)) node["type"] = integer ? "integer" : "number";
            else if (a.Name is "min" or "max" or "isDivisibleBy" && Number(a.Value, out decimal amount)
                && (a.Name != "isDivisibleBy" || amount > 0))
                node[a.Name switch { "min" => "minimum", "max" => "maximum", _ => "multipleOf" }] = amount;
            else return false;
        }
        return true;
    }

    private static bool ApplyEnum(List<Argument> args, JsonObject node)
    {
        if (args.Count == 0 || args.Any(a => a.Name is not null || a.Value.Form != '\0'
            || !SafeText(a.Value.Text, 1024, empty: true) || a.Value.Text.Contains('$', StringComparison.Ordinal))) return false;
        if (args.Select(a => a.Value.Text).Distinct(StringComparer.Ordinal).Count() != args.Count) return false;
        node["enum"] = new JsonArray(args.Select(a => (JsonNode?)JsonValue.Create(a.Value.Text)).ToArray());
        return true;
    }

    private static bool ApplyUrl(List<Argument> args, JsonObject node, JsonObject ext)
    {
        node["format"] = "uri";
        var settings = new JsonObject();
        foreach (Argument a in args)
        {
            if (a.Name == "allowedProtocols" && a.Value is { Form: '[', Members: { Count: > 0 } schemes }
                && schemes.All(s => s.Name is null && s.Value.Form == '\0'))
                settings["allowedSchemes"] = new JsonArray(schemes.Select(s => (JsonNode?)JsonValue.Create(s.Value.Text)).ToArray());
            else if (a.Name is "allowNoHost" or "noTrailingSlash" && Flag(a.Value, out bool flag))
                settings[a.Name] = flag;
            else return false;
        }
        if (settings.Count != 0) ext["urlOptions"] = settings;
        return true;
    }

    private static bool ApplyFormat(string type, List<Argument> args, JsonObject node, out bool narrow)
    {
        narrow = false;
        if (args.Count != 0) return false;
        string? format = FormatName(type);
        if (format is null) return false;
        narrow = type is "domain" or "isoDate" or "isoDateTime";
        node["format"] = format;
        return true;
    }

    private static string? FormatName(string type) => type switch
    {
        "domain" => "hostname",
        "email" => "email-address",
        "ipv4" or "ipv6" or "semver" or "uuid" or "duration" => type,
        "ip" => "ip-address",
        "isoDate" => "iso-date",
        "isoDateTime" => "iso-datetime",
        "timeZone" => "iana-timezone",
        _ => null
    };
}
