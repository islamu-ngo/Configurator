namespace Configurator.Core.Definitions;

using System.Collections.Frozen;
using System.Text.Json;
using Configurator.Core.Dotenv;

/// <summary>
/// Closed registry of asserted string formats. Every registered format is checked automatically during answer
/// validation by a hand-written single-pass scanner: no regular expressions, no backtracking and no allocation
/// proportional to input beyond bounded splits, so validation stays linear in the value length.
/// </summary>
/// <remarks>
/// Checks are lexical only. A well-formed hostname, URL or image reference says nothing about reachability,
/// ownership or target acceptance; the target application keeps that authority.
/// </remarks>
public static class DefinitionFormatValidator
{
    private static readonly FrozenDictionary<string, Func<string, bool>> Validators =
        new Dictionary<string, Func<string, bool>>(StringComparer.Ordinal)
        {
            ["hostname"] = DefinitionNetworkFormats.Hostname,
            ["ipv4"] = DefinitionNetworkFormats.IPv4,
            ["ipv6"] = DefinitionNetworkFormats.IPv6,
            ["ip-address"] = value => DefinitionNetworkFormats.IPv4(value) || DefinitionNetworkFormats.IPv6(value),
            ["cidr"] = DefinitionNetworkFormats.Cidr,
            ["uri"] = Uri,
            ["http-url"] = value => HttpUrl(value, httpsOnly: false),
            ["https-url"] = value => HttpUrl(value, httpsOnly: true),
            ["origin"] = Origin,
            ["email-address"] = DefinitionNetworkFormats.EmailAddress,
            ["slug"] = DefinitionIdentifierFormats.Slug,
            ["env-key"] = DotenvCodec.IsEnvironmentKey,
            ["bcp47-language-tag"] = DefinitionIdentifierFormats.LanguageTag,
            ["iso3166-alpha2"] = value => value.Length == 2 && char.IsAsciiLetterUpper(value[0]) && char.IsAsciiLetterUpper(value[1]),
            ["iso-date"] = value => DefinitionTimeFormats.IsoDate(value.AsSpan()),
            ["iso-datetime"] = DefinitionTimeFormats.IsoDateTime,
            ["iana-timezone"] = IanaZoneNames.Contains,
            ["uuid"] = DefinitionIdentifierFormats.Uuid,
            ["semver"] = DefinitionIdentifierFormats.SemanticVersion,
            ["duration"] = DefinitionTimeFormats.Duration,
            ["byte-size"] = ByteSize,
            ["unix-path"] = DefinitionPathFormats.UnixPath,
            ["relative-path"] = DefinitionPathFormats.RelativePath,
            ["oci-image"] = DefinitionPathFormats.OciImage,
            ["sha256-hex"] = value => value.Length == 64 && value.All(char.IsAsciiHexDigitLower),
            ["cron-5"] = DefinitionTimeFormats.Cron
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Every asserted format token, in ordinal order.</summary>
    public static IReadOnlyList<string> Formats { get; } =
        Array.AsReadOnly(Validators.Keys.Order(StringComparer.Ordinal).ToArray());

    /// <summary>Returns whether <paramref name="format"/> is an asserted format token.</summary>
    public static bool IsKnown(string format) => Validators.ContainsKey(format);

    internal static string? RequiredCapability(string format) => format switch
    {
        "iso-date" => "schema.isoDate",
        "iso-datetime" => "schema.isoDateTime",
        "iana-timezone" => "schema.ianaTimezone",
        _ => null
    };

    /// <summary>Checks a value against an asserted format. Unknown formats are not asserted and return true.</summary>
    public static bool IsValid(string format, string value)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(value);
        return !Validators.TryGetValue(format, out Func<string, bool>? validator) || validator(value);
    }

    internal sealed record UrlOptions(FrozenSet<string>? AllowedSchemes, bool NoTrailingSlash, bool AllowNoHost)
    {
        internal const int MaximumSchemes = 16;
        internal const string SchemePattern = "^[A-Za-z][A-Za-z0-9+.-]*(?![\\s\\S])";

        internal static UrlOptions Read(JsonElement options, string? format)
        {
            if (format is not ("uri" or "http-url" or "https-url"))
                throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            DefinitionAdmission.Only(options, "allowedSchemes", "noTrailingSlash", "allowNoHost");
            FrozenSet<string>? schemes = ReadSchemes(options);
            bool noTrailingSlash = Flag("noTrailingSlash");
            bool allowNoHost = Flag("allowNoHost");
            if (allowNoHost && (format != "uri" || schemes is null))
                throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            return new(schemes, NoTrailingSlash: noTrailingSlash, AllowNoHost: allowNoHost);

            bool Flag(string name) => options.TryGetProperty(name, out JsonElement value) ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid)
            } : false;
        }

        private static FrozenSet<string>? ReadSchemes(JsonElement options)
        {
            if (!options.TryGetProperty("allowedSchemes", out JsonElement list)) return null;
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is < 1 or > MaximumSchemes)
                throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonElement entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String || entry.GetString() is not { } scheme ||
                    !IsScheme(scheme) || !allowed.Add(scheme))
                    throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintInvalid);
            }
            return allowed.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        }

        internal bool IsSubsetOf(UrlOptions target) =>
            (!target.NoTrailingSlash || NoTrailingSlash) && (target.AllowNoHost || !AllowNoHost)
            && (target.AllowedSchemes is null || AllowedSchemes is not null && AllowedSchemes.IsSubsetOf(target.AllowedSchemes));

        // The base format has already passed. Inspect only the original delimiters and raw path.
        internal bool Accepts(string value)
        {
            int colon = SchemeLength(value);
            if (colon < 0) return false;
            ReadOnlySpan<char> scheme = value.AsSpan(start: 0, length: colon);
            if (AllowedSchemes is not null && !AllowedSchemes.GetAlternateLookup<ReadOnlySpan<char>>().Contains(scheme))
                return false;
            ReadOnlySpan<char> path = Before(text: value.AsSpan(colon + 1), delimiters: "?#");
            bool hostOptional = MayOmitHost(scheme);
            if (!TryStripAuthority(ref path, hostOptional)) return false;
            return !NoTrailingSlash || path.IsEmpty || path[^1] != '/';
        }

        private bool MayOmitHost(ReadOnlySpan<char> scheme) => AllowNoHost
            && !scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            && !scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            && !scheme.Equals("ws", StringComparison.OrdinalIgnoreCase)
            && !scheme.Equals("wss", StringComparison.OrdinalIgnoreCase)
            && !scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase);

        private static bool TryStripAuthority(ref ReadOnlySpan<char> path, bool hostOptional)
        {
            if (path.StartsWith("//", StringComparison.Ordinal))
            {
                ReadOnlySpan<char> authority = Before(text: path[2..], delimiters: "/");
                if (authority.IsEmpty ? !hostOptional : !DefinitionNetworkFormats.HostAndPort(authority)) return false;
                path = path[(2 + authority.Length)..];
            }
            else if (!hostOptional) return false;
            return true;
        }

        private static ReadOnlySpan<char> Before(ReadOnlySpan<char> text, ReadOnlySpan<char> delimiters)
        {
            int end = text.IndexOfAny(delimiters);
            return end < 0 ? text : text[..end];
        }
    }

    /// <summary>RFC 3986 absolute URI: scheme, colon, then only unreserved, reserved or percent-encoded characters.</summary>
    private static bool Uri(string value)
    {
        int colon = SchemeLength(value);
        if (colon <= 0 || colon == value.Length - 1) return false;
        return UriCharacters(value.AsSpan(colon + 1));
    }

    private static int SchemeLength(string value)
    {
        if (value.Length == 0 || !char.IsAsciiLetter(value[0])) return -1;
        for (int index = 1; index < value.Length; index++)
        {
            char character = value[index];
            if (character == ':') return index;
            if (!IsSchemeTail(character)) return -1;
        }
        return -1;
    }

    private static bool IsScheme(string value) => value.Length > 0 && char.IsAsciiLetter(value[0])
        && value.Skip(1).All(IsSchemeTail);

    private static bool IsSchemeTail(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '+' or '-' or '.';

    private static bool UriCharacters(ReadOnlySpan<char> text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (character == '%')
            {
                if (index + 2 >= text.Length || !char.IsAsciiHexDigit(text[index + 1]) || !char.IsAsciiHexDigit(text[index + 2]))
                    return false;
                index += 2;
                continue;
            }
            if (!char.IsAsciiLetterOrDigit(character) && "-._~:/?#[]@!$&'()*+,;=".IndexOf(character, StringComparison.Ordinal) < 0) return false;
        }
        return true;
    }

    private static bool HttpUrl(string value, bool httpsOnly)
    {
        if (!TryAuthority(value, httpsOnly, out int end)) return false;
        if (end == value.Length) return true;
        return value[end] is '/' or '?' or '#' && UriCharacters(value.AsSpan(end));
    }

    /// <summary>A web origin: scheme, host and optional port with nothing after the authority.</summary>
    private static bool Origin(string value) => TryAuthority(value, httpsOnly: false, out int end) && end == value.Length;

    private static bool TryAuthority(string value, bool httpsOnly, out int end)
    {
        end = 0;
        int start = value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 8
            : !httpsOnly && value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 7 : -1;
        if (start < 0) return false;
        int stop = value.AsSpan(start).IndexOfAny("/?#");
        stop = stop < 0 ? value.Length : start + stop;
        if (!DefinitionNetworkFormats.HostAndPort(value.AsSpan(start: start, length: stop - start))) return false;
        end = stop;
        return true;
    }

    private static bool ByteSize(string value)
    {
        int index = 0;
        while (index < value.Length && char.IsAsciiDigit(value[index])) index++;
        if (index == 0) return false;
        if (index < value.Length && value[index] == '.')
        {
            int fraction = ++index;
            while (index < value.Length && char.IsAsciiDigit(value[index])) index++;
            if (index == fraction) return false;
        }
        return value[index..] is "" or "B" or "kB" or "KB" or "MB" or "GB" or "TB" or "PB"
            or "KiB" or "MiB" or "GiB" or "TiB" or "PiB";
    }
}

internal static partial class IanaZoneNames
{
    internal static bool Contains(string value)
    {
        if (value.Length is 0 or > MaximumNameLength) return false;
        int low = 0, high = Names.Length;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            // Search whole lines; the first/last intervals may not have a surrounding newline.
            int start = low + Names.AsSpan(start: low, length: middle - low).LastIndexOf('\n') + 1;
            int delimiter = Names.AsSpan(start: middle, length: high - middle).IndexOf('\n');
            int end = delimiter < 0 ? high : middle + delimiter;
            int comparison = value.AsSpan().SequenceCompareTo(Names.AsSpan(start: start, length: end - start));
            if (comparison == 0) return true;
            if (comparison < 0) high = start == low ? low : start - 1;
            else low = end + 1;
        }
        return false;
    }
}
