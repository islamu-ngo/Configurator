namespace Configurator.Browser.Models;

internal static class BrowserLaunchParameters
{
    internal static Dictionary<string, string> ReadFragment(string fragment) =>
        Read(text: fragment, code: "source-invalid", SourceLimit);

    internal static Dictionary<string, string> ReadQuery(string query) =>
        Read(text: query, code: "query-invalid", QueryLimit);

    private static int SourceLimit(string name) => name == "src" ? 2048 : SelectorLimit(name);
    private static int QueryLimit(string name) => name == "mode" ? 16 : SelectorLimit(name);

    private static int SelectorLimit(string name) => name switch
    {
        "appVersion" or "digest" => 64,
        "entry" => 128,
        "locale" => 35,
        _ => 0
    };

    private static Dictionary<string, string> Read(string text, string code, Func<string, int> limit)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string part in text.Split('&'))
        {
            int separator = part.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0 || !ValidEscapes(part)) throw new BrowserLaunchException(code);
            string name = Uri.UnescapeDataString(part[..separator]);
            string value = Uri.UnescapeDataString(part[(separator + 1)..]);
            if (value.Length == 0 || value.Length > limit(name) || !ValidValue(name: name, value: value)
                || !values.TryAdd(key: name, value: value))
                throw new BrowserLaunchException(code);
        }
        return values;
    }

    private static bool ValidValue(string name, string value) => name switch
    {
        "src" => true,
        "mode" => value is "fresh" or "import" or "profile",
        _ => value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')
    };

    private static bool ValidEscapes(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] != '%') continue;
            if (index + 2 >= text.Length || !Uri.IsHexDigit(text[index + 1]) || !Uri.IsHexDigit(text[index + 2])) return false;
            index += 2;
        }
        return true;
    }
}
