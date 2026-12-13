namespace Configurator.Core.Definitions.Authoring;

using static EnvSchemaReader;
using static EnvSchemaValues;

internal sealed class EnvSchemaDirectives(Work work)
{
    internal bool? Presence { get; private set; }
    internal bool? Protection { get; private set; }
    internal bool Internal { get; private set; }
    internal Directive? Type { get; private set; }
    internal Directive? Guard { get; private set; }

    internal void Read(Item item)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Directive directive in item.Directives)
        {
            if (IsMetadata(directive.Name) && HasExecutableShape(directive.Argument, outermost: true))
                work.Refusal("env-schema-expression", directive.At);
            else if (IsDuplicate(directive.Name, seen))
                work.Refusal("env-schema-conflict", directive.At);
            else
                Apply(directive);
        }
    }

    private static bool IsMetadata(string name) =>
        name is "docs" or "tag" or "deprecated" or "example" or "placeholder" or "icon";

    private static bool IsDuplicate(string name, HashSet<string> seen)
    {
        if (name is "docs" or "tag" or "example") return false;
        return !seen.Add(name switch
        {
            "required" or "optional" => "presence",
            "public" or "sensitive" => "protection",
            _ => name
        });
    }

    private void Apply(Directive directive)
    {
        if (IsMetadata(directive.Name))
        {
            if (directive.Name == "icon") work.Row(classification: "discarded", code: "asset-not-acquired", directive.At);
            return;
        }
        if (directive.Argument is null && ApplyFlag(directive)) return;
        if (directive.Name == "type" && directive.Argument is not null) Type = directive;
        else if (directive.Name == "when" && directive.Argument is not null) Guard = directive;
        else work.Refusal(UnsupportedCode(directive.Name), directive.At);
    }

    private bool ApplyFlag(Directive directive)
    {
        switch (directive.Name)
        {
            case "required": Presence = true; break;
            case "optional": Presence = false; break;
            case "public": Protection = false; break;
            case "sensitive": Protection = true; break;
            case "internal": Internal = true; break;
            case "proxy" or "cache" or "redact" or "encrypt" or "codegen":
                work.Row(classification: "advisory", code: "runtime-hint", directive.At);
                break;
            default: return false;
        }
        return true;
    }

    private static string UnsupportedCode(string name) => name switch
    {
        "import" => "env-schema-import",
        "plugin" or "shell" or "exec" => "env-schema-execution",
        "regex" => "env-schema-constraint",
        "disable" or "inject" or "cascade" => "env-schema-runtime-effect",
        "defaultRequired" or "defaultSensitive" or "currentEnv" => "env-schema-attachment",
        "required" or "optional" or "public" or "sensitive" or "internal" or "type" => "env-schema-option",
        _ => "env-schema-directive"
    };
}
