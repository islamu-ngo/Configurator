namespace Configurator.Core.Dotenv;

using System.Text;
using Configurator.Core.Environment;

public static class DotenvCodec
{
    public const int MaximumFileUtf8Bytes = 1_048_576;
    public const int MaximumLineUtf8Bytes = 16_384;
    public const int MaximumKeyCharacters = 128;
    public const int MaximumValueUtf8Bytes = 8_192;
    public const int MaximumEntryCount = 2_048;
    public const int MaximumEditableDiagnostics = 100;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static DotenvParseResult Parse(ReadOnlyMemory<byte> input) =>
        Parse(input, DotenvPurpose.TemplatePlaceholders);

    public static DotenvParseResult Parse(ReadOnlyMemory<byte> input,
        DotenvPurpose purpose, CancellationToken cancellationToken = default) =>
        ParseCore(input, purpose, null, cancellationToken);

    public static DotenvParseResult Parse(ReadOnlyMemory<byte> input,
        EnvironmentDestinationDialect dialect, DotenvPurpose purpose = DotenvPurpose.EditableValues,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(dialect)) throw new ArgumentOutOfRangeException(nameof(dialect));
        return ParseCore(input, purpose, dialect, cancellationToken);
    }

    private static DotenvParseResult ParseCore(ReadOnlyMemory<byte> input,
        DotenvPurpose purpose, EnvironmentDestinationDialect? dialect, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(purpose)) throw new ArgumentOutOfRangeException(nameof(purpose));
        cancellationToken.ThrowIfCancellationRequested();
        if (input.Length > MaximumFileUtf8Bytes)
            return FailedParse(code: "dotenv-file-too-large", path: "$.document");
        if (input.Length >= 3 && input.Span[0] == 0xEF
            && input.Span[1] == 0xBB && input.Span[2] == 0xBF)
        {
            if (purpose != DotenvPurpose.EditableValues)
                return FailedParse(code: "dotenv-bom-forbidden", path: "$.document");
            input = input[3..];
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(input.Span);
        }
        catch (DecoderFallbackException)
        {
            return FailedParse(code: "dotenv-utf8-invalid", path: "$.document");
        }

        return new DotenvParser(purpose, dialect).Parse(text, cancellationToken);
    }

    public static DotenvRenderResult Render(DotenvDocument document, bool finalNewline) =>
        Render(document, finalNewline, DotenvPurpose.TemplatePlaceholders);

    public static DotenvRenderResult Render(DotenvDocument document, bool finalNewline, DotenvPurpose purpose) =>
        RenderCore(document, finalNewline, purpose, null);

    public static DotenvRenderResult Render(DotenvDocument document, bool finalNewline,
        EnvironmentDestinationDialect dialect, DotenvPurpose purpose = DotenvPurpose.EditableValues)
    {
        if (!Enum.IsDefined(dialect)) throw new ArgumentOutOfRangeException(nameof(dialect));
        return RenderCore(document, finalNewline, purpose, dialect);
    }

    private static DotenvRenderResult RenderCore(DotenvDocument document, bool finalNewline,
        DotenvPurpose purpose, EnvironmentDestinationDialect? dialect)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!Enum.IsDefined(purpose)) throw new ArgumentOutOfRangeException(nameof(purpose));
        DotenvEntry?[] entries = document.Entries.Cast<DotenvEntry?>().ToArray();
        var diagnostics = new List<EnvironmentDiagnostic>();
        var exactKeys = new HashSet<string>(StringComparer.Ordinal);
        var foldedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < entries.Length; index++)
            ValidateEntry(entries[index], $"$.entries[{index}]", exactKeys: exactKeys, foldedKeys: foldedKeys, diagnostics, purpose, dialect);
        if (entries.Length > MaximumEntryCount)
            Add(diagnostics, code: "dotenv-count-exceeded", path: "$.document");
        if (diagnostics.Count != 0)
            return new DotenvRenderResult([], Ordered(diagnostics));

        DotenvEntry[] ordered = entries.OfType<DotenvEntry>()
            .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        return RenderEntries(ordered, finalNewline, dialect);
    }

    private static DotenvRenderResult RenderEntries(DotenvEntry[] ordered, bool finalNewline,
        EnvironmentDestinationDialect? dialect)
    {
        var builder = new StringBuilder();
        int totalBytes = 0;
        for (int index = 0; index < ordered.Length; index++)
        {
            DotenvEntry entry = ordered[index];
            string? renderedValue = dialect switch
            {
                EnvironmentDestinationDialect.DockerRun => entry.Value,
                EnvironmentDestinationDialect.Compose => RenderComposeValue(entry.Value),
                _ => RenderValue(entry.Value),
            };
            int lineBytes = StrictUtf8.GetByteCount(entry.Key) + 1
                + (renderedValue is null ? 0 : StrictUtf8.GetByteCount(renderedValue));
            if (lineBytes > MaximumLineUtf8Bytes)
                return new DotenvRenderResult([], [Diagnostic(code: "dotenv-line-too-large", path: "$.document")]);
            bool appendNewline = index < ordered.Length - 1 || finalNewline;
            totalBytes += lineBytes + (appendNewline ? 1 : 0);
            if (totalBytes > MaximumFileUtf8Bytes)
                return new DotenvRenderResult([], [Diagnostic(code: "dotenv-file-too-large", path: "$.document")]);
            builder.Append(entry.Key).Append('=').Append(renderedValue);
            if (appendNewline) builder.Append('\n');
        }
        return Encode(builder);
    }

    private static DotenvRenderResult Encode(StringBuilder builder)
    {
        try
        {
            byte[] bytes = StrictUtf8.GetBytes(builder.ToString());
            if (bytes.Length > MaximumFileUtf8Bytes)
                return new DotenvRenderResult([], [Diagnostic(code: "dotenv-file-too-large", path: "$.document")]);
            return new DotenvRenderResult(bytes, []);
        }
        catch (EncoderFallbackException)
        {
            return new DotenvRenderResult([], [Diagnostic(code: "dotenv-utf16-invalid", path: "$.document")]);
        }
    }

    private static void ValidateEntry(
        DotenvEntry? entry,
        string path,
        HashSet<string> exactKeys,
        HashSet<string> foldedKeys,
        List<EnvironmentDiagnostic> diagnostics,
        DotenvPurpose purpose,
        EnvironmentDestinationDialect? dialect)
    {
        if (entry is null)
        {
            Add(diagnostics, code: "dotenv-entry-null", path: path);
            return;
        }
        RegisterKey(key: entry.Key, path: path, exactKeys: exactKeys, foldedKeys: foldedKeys, diagnostics, dialect);
        if (!Enum.IsDefined(entry.Kind)) Add(diagnostics, code: "dotenv-entry-kind-invalid", path: path, key: entry.Key);
        if (!Enum.IsDefined(entry.Provenance)) Add(diagnostics, code: "dotenv-provenance-invalid", path: path, key: entry.Key);
        if (!ValidShape(entry, purpose))
            Add(diagnostics, code: "dotenv-entry-shape-invalid", path: path, key: entry.Key);
        if (entry.Value is { } value)
            ValidateValue(value: value, key: entry.Key, path: path, diagnostics, dialect);
    }

    private static bool ValidShape(DotenvEntry entry, DotenvPurpose purpose) =>
        entry.Kind == DotenvEntryKind.EmptyPlaceholder
            ? entry.Value is null && purpose != DotenvPurpose.EditableValues
            : entry.Value is not null && (entry.Value.Length != 0 || purpose != DotenvPurpose.TemplatePlaceholders);

    internal static bool RegisterKey(string key, string path, HashSet<string> exactKeys, HashSet<string> foldedKeys,
        List<EnvironmentDiagnostic> diagnostics, EnvironmentDestinationDialect? dialect)
    {
        bool validKey = dialect.HasValue ? IsEnvironmentKey(key) : IsKey(key);
        if (!validKey) Add(diagnostics, code: "dotenv-key-invalid", path: path);
        if (!exactKeys.Add(key)) Add(diagnostics, code: "dotenv-duplicate-key", path: path, key: key);
        else if (!foldedKeys.Add(key)) Add(diagnostics, code: "dotenv-key-case-collision", path: path);
        return validKey;
    }

    private static void ValidateValue(string value, string key, string path, List<EnvironmentDiagnostic> diagnostics,
        EnvironmentDestinationDialect? dialect)
    {
        try
        {
            if (StrictUtf8.GetByteCount(value) > MaximumValueUtf8Bytes)
                Add(diagnostics, code: "dotenv-value-too-large", path: path, key: key);
        }
        catch (EncoderFallbackException)
        {
            Add(diagnostics, code: "dotenv-utf16-invalid", path: path, key: key);
            return;
        }
        if (HasControl(value.AsSpan()) || value.Contains('\r', StringComparison.Ordinal) || value.Contains('\n', StringComparison.Ordinal)
            || !dialect.HasValue && ContainsForbiddenShell(value))
            Add(diagnostics, code: "dotenv-value-forbidden", path: path, key: key);
    }

    private static string RenderValue(string? value)
    {
        if (value is null) return string.Empty;
        if (value.All(IsSafeUnquoted)) return value;
        return "\"" + value.Replace(oldValue: "\\", newValue: "\\\\", StringComparison.Ordinal)
            .Replace(oldValue: "\"", newValue: "\\\"", StringComparison.Ordinal) + "\"";
    }

    private static string RenderComposeValue(string? value) => value is null ? string.Empty
        : "\"" + value.Replace(oldValue: "\\", newValue: "\\\\", StringComparison.Ordinal)
            .Replace(oldValue: "\"", newValue: "\\\"", StringComparison.Ordinal)
            .Replace(oldValue: "$", newValue: "$$", StringComparison.Ordinal) + "\"";

    internal static int ByteCount(ReadOnlySpan<char> text) => StrictUtf8.GetByteCount(text);

    internal static bool IsEnvironmentKey(string key) => key.Length is > 0 and <= MaximumKeyCharacters
        && (char.IsAsciiLetter(key[0]) || key[0] == '_')
        && key.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    internal static bool IsKey(string key) => key.Length is > 0 and <= MaximumKeyCharacters
        && key[0] is >= 'A' and <= 'Z'
        && key.All(character => character is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');

    internal static bool IsSafeUnquoted(char character) => character is >= 'A' and <= 'Z'
        or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or '.' or '/' or ':' or ',' or '@' or '+';

    internal static bool ContainsForbiddenShell(ReadOnlySpan<char> value) =>
        value.IndexOfAny("$`;|&<>".AsSpan()) >= 0;

    internal static bool HasControl(ReadOnlySpan<char> value)
    {
        foreach (char character in value)
            if (char.IsControl(character)) return true;
        return false;
    }

    private static DotenvParseResult FailedParse(string code, string path) =>
        new(null, [Diagnostic(code: code, path: path)]);

    internal static void Add(List<EnvironmentDiagnostic> values, string code, string path, string? key = null) =>
        values.Add(Diagnostic(code: code, path: path, key: key));

    private static EnvironmentDiagnostic Diagnostic(string code, string path, string? key = null) =>
        new(Code: code, Path: path, Key: key is not null && IsKey(key) ? key : null, Category: "dotenv");

    internal static IEnumerable<EnvironmentDiagnostic> Ordered(IEnumerable<EnvironmentDiagnostic> values) =>
        values.OrderBy(item => item.Path, StringComparer.Ordinal).ThenBy(item => item.Code, StringComparer.Ordinal);
}
