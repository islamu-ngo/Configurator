using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Configurator.Cli.Tests;

internal static partial class CliMachineValueRules
{
    internal static bool IsInteger(JsonNode? node, long minimum, long maximum) =>
        node is JsonValue value && value.TryGetValue<long>(out long number) && number >= minimum && number <= maximum;

    [GeneratedRegex("\\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*\\z", RegexOptions.CultureInvariant)]
    internal static partial Regex CodePattern();

    [GeneratedRegex("\\A(?:/(?:[^~/\\x00-\\x1F\\x7F]|~[01])*)*\\z", RegexOptions.CultureInvariant)]
    internal static partial Regex PathPattern();

    [GeneratedRegex("\\A[0-9a-f]{64}\\z", RegexOptions.CultureInvariant)]
    internal static partial Regex DigestPattern();

    [GeneratedRegex("\\A[A-Za-z][A-Za-z0-9._-]*\\z", RegexOptions.CultureInvariant)]
    internal static partial Regex KeyPattern();

    [GeneratedRegex("\\A[a-z0-9][a-z0-9.+-]*/[a-z0-9][a-z0-9.+-]*(?:;v=[a-z0-9.-]+)?\\z", RegexOptions.CultureInvariant)]
    internal static partial Regex MediaTypePattern();
}
