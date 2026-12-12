namespace Configurator.Core.Dotenv;

using System.Text;
using Configurator.Core.Environment;
using static DotenvCodec;

internal static class DotenvLiteralParser
{
    internal static bool TryParseValue(
        ReadOnlySpan<char> source,
        string path,
        List<EnvironmentDiagnostic> diagnostics,
        out string value)
    {
        value = string.Empty;
        if (source.IsEmpty) return true;
        if (ContainsForbiddenShell(source))
        {
            Add(diagnostics, code: source.IndexOfAny(value0: '$', value1: '`') >= 0
                ? "dotenv-expansion-forbidden" : "dotenv-trailing-syntax", path: path);
            return false;
        }
        if (source[0] == '\'')
        {
            Add(diagnostics, code: "dotenv-quote-invalid", path: path);
            return false;
        }
        if (source[0] != '"')
        {
            if (source.IndexOfAny(value0: '"', value1: '#') >= 0 || !source.All(IsSafeUnquoted))
            {
                Add(diagnostics, code: source.IndexOf('"') >= 0 ? "dotenv-quote-invalid" : "dotenv-trailing-syntax", path: path);
                return false;
            }
            value = source.ToString();
            return true;
        }
        return TryParseQuoted(source, path, diagnostics, out value);
    }

    private static bool TryParseQuoted(ReadOnlySpan<char> source, string path,
        List<EnvironmentDiagnostic> diagnostics, out string value)
    {
        value = string.Empty;
        var builder = new StringBuilder(source.Length);
        bool escaped = false;
        for (int index = 1; index < source.Length; index++)
        {
            char character = source[index];
            if (escaped)
            {
                if (character is not '\\' and not '"')
                {
                    Add(diagnostics, code: "dotenv-escape-invalid", path: path);
                    return false;
                }
                builder.Append(character);
                escaped = false;
            }
            else if (character == '\\') escaped = true;
            else if (character == '"')
            {
                if (index != source.Length - 1)
                {
                    Add(diagnostics, code: "dotenv-trailing-syntax", path: path);
                    return false;
                }
                value = builder.ToString();
                return true;
            }
            else builder.Append(character);
        }
        Add(diagnostics, code: escaped ? "dotenv-escape-invalid" : "dotenv-quote-invalid", path: path);
        return false;
    }

    internal static bool TryParseComposeValue(ReadOnlySpan<char> source, out string value)
    {
        value = string.Empty;
        source = source.Trim();
        if (source.IsEmpty) return true;
        return source[0] is '\'' or '"'
            ? ReadComposeText(source[1..], source[0], out value)
            : ReadComposeText(source, '\0', out value);
    }

    private static bool ReadComposeText(ReadOnlySpan<char> source, char quote, out string value)
    {
        value = string.Empty;
        bool quoted = quote != '\0';
        var builder = new StringBuilder(source.Length);
        for (int index = 0; index < source.Length; index++)
        {
            char character = source[index];
            if (quoted && character == quote)
            {
                if (!ValidRemainder(source[(index + 1)..])) return false;
                value = builder.ToString();
                return true;
            }
            if (!quoted && StartsComment(source, index))
            {
                value = builder.ToString().TrimEnd();
                return true;
            }
            if (!AppendComposeCharacter(source, ref index, quote, builder)) return false;
        }
        if (quoted) return false;
        value = builder.ToString();
        return true;
    }

    private static bool ValidRemainder(ReadOnlySpan<char> remainder)
    {
        remainder = remainder.TrimStart();
        return remainder.IsEmpty || remainder[0] == '#';
    }

    private static bool StartsComment(ReadOnlySpan<char> source, int index) =>
        source[index] == '#' && index > 0 && char.IsWhiteSpace(source[index - 1]);

    private static bool AppendComposeCharacter(ReadOnlySpan<char> source, ref int index, char quote, StringBuilder builder)
    {
        char character = source[index];
        if (character == '\\' && index + 1 < source.Length)
            return AppendEscape(source, ref index, quote, builder);
        if (quote != '\'' && character == '$')
        {
            if (index + 1 >= source.Length || source[index + 1] != '$') return false;
            builder.Append('$');
            index++;
            return true;
        }
        if (quote == '\0' && character is '\'' or '"') return false;
        builder.Append(character);
        return true;
    }

    private static bool AppendEscape(ReadOnlySpan<char> source, ref int index, char quote, StringBuilder builder)
    {
        char next = source[index + 1];
        if (quote == '"' && next is not '\\' and not '"') return false;
        if (quote == '"' || quote == '\'' && next == '\'')
        {
            builder.Append(next);
            index++;
        }
        else builder.Append('\\');
        return true;
    }
}
