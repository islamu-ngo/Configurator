namespace Configurator.Core.Definitions;

internal static class DefinitionNetworkFormats
{
    /// <summary>Accumulates an already-verified short ASCII digit span without culture-sensitive parsing.</summary>
    private static int Number(ReadOnlySpan<char> digits)
    {
        int number = 0;
        foreach (char digit in digits) number = number * 10 + (digit - '0');
        return number;
    }

    internal static bool Hostname(string value) => Hostname(value.AsSpan());

    private static bool Hostname(ReadOnlySpan<char> value)
    {
        ReadOnlySpan<char> host = !value.IsEmpty && value[^1] == '.' ? value[..^1] : value;
        if (host.Length is 0 or > 253) return false;
        int labelStart = 0;
        for (int index = 0; index <= host.Length; index++)
        {
            if (index < host.Length && host[index] != '.')
            {
                if (!char.IsAsciiLetterOrDigit(host[index]) && host[index] != '-') return false;
                continue;
            }
            if (!ValidLabel(host[labelStart..index])) return false;
            labelStart = index + 1;
        }
        return true;
    }

    private static bool ValidLabel(ReadOnlySpan<char> label) =>
        label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-';

    internal static bool IPv4(string value) => IPv4(value.AsSpan());

    private static bool IPv4(ReadOnlySpan<char> value)
    {
        if (value.Length is < 7 or > 15) return false;
        int octets = 0;
        int start = 0;
        for (int index = 0; index <= value.Length; index++)
        {
            if (index < value.Length && value[index] != '.')
            {
                if (!char.IsAsciiDigit(value[index])) return false;
                continue;
            }
            ReadOnlySpan<char> octet = value[start..index];
            if (octet.Length is 0 or > 3 || octet.Length > 1 && octet[0] == '0' || Number(octet) > 255) return false;
            octets++;
            start = index + 1;
        }
        return octets == 4;
    }

    internal static bool IPv6(string value) => IPv6(value.AsSpan());

    /// <summary>RFC 4291 text form: eight hex groups, at most one <c>::</c> compression, optional IPv4 tail.</summary>
    private static bool IPv6(ReadOnlySpan<char> value)
    {
        if (value.Length is < 2 or > 45) return false;
        int compression = value.IndexOf("::");
        if (compression < 0) return Groups(value, ipv4Tail: true) == 8;
        if (value[(compression + 1)..].IndexOf("::") >= 0) return false;
        int head = Groups(value[..compression], ipv4Tail: false);
        int tail = Groups(value[(compression + 2)..], ipv4Tail: true);
        return head >= 0 && tail >= 0 && head + tail <= 7;
    }

    // Returns the number of 16-bit groups, or -1 when the span is malformed. An empty span has zero groups.
    private static int Groups(ReadOnlySpan<char> text, bool ipv4Tail)
    {
        if (text.Length == 0) return 0;
        int count = 0;
        int start = 0;
        for (int index = 0; index <= text.Length; index++)
        {
            if (index < text.Length && text[index] != ':') continue;
            ReadOnlySpan<char> group = text[start..index];
            if (ipv4Tail && index == text.Length && group.Contains('.'))
                return IPv4(group) ? count + 2 : -1;
            if (!HexGroup(group)) return -1;
            count++;
            start = index + 1;
        }
        return count;
    }

    private static bool HexGroup(ReadOnlySpan<char> group)
    {
        if (group.Length is 0 or > 4) return false;
        foreach (char character in group)
            if (!char.IsAsciiHexDigit(character)) return false;
        return true;
    }

    internal static bool Cidr(string value)
    {
        int slash = value.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0 || value.IndexOf('/', slash + 1) >= 0) return false;
        ReadOnlySpan<char> prefix = value.AsSpan(slash + 1);
        if (prefix.Length is 0 or > 3 || prefix.Length > 1 && prefix[0] == '0') return false;
        foreach (char character in prefix)
            if (!char.IsAsciiDigit(character)) return false;
        int bits = Number(prefix);
        ReadOnlySpan<char> address = value.AsSpan(start: 0, length: slash);
        return IPv4(address) ? bits <= 32 : IPv6(address) && bits <= 128;
    }

    internal static bool HostAndPort(ReadOnlySpan<char> authority)
    {
        if (authority.Length == 0 || authority.Contains('@')) return false;
        if (authority[0] == '[')
        {
            int close = authority.IndexOf(']');
            if (close < 0 || !IPv6(authority[1..close])) return false;
            ReadOnlySpan<char> rest = authority[(close + 1)..];
            return rest.IsEmpty || rest[0] == ':' && Port(rest[1..]);
        }
        return NamedHostAndPort(authority);
    }

    private static bool NamedHostAndPort(ReadOnlySpan<char> authority)
    {
        int colon = authority.IndexOf(':');
        ReadOnlySpan<char> host = colon < 0 ? authority : authority[..colon];
        if (!Hostname(host) && !IPv4(host)) return false;
        return colon < 0 || Port(authority[(colon + 1)..]);
    }

    internal static bool Port(ReadOnlySpan<char> port)
    {
        if (port.Length is 0 or > 5 || port[0] == '0') return false;
        foreach (char character in port)
            if (!char.IsAsciiDigit(character)) return false;
        return Number(port) <= 65535;
    }

    internal static bool EmailAddress(string value)
    {
        int separator = value.IndexOf('@', StringComparison.Ordinal);
        if (separator is < 1 or > 64 || separator != value.LastIndexOf('@') || value.Length > 254) return false;
        ReadOnlySpan<char> local = value.AsSpan(start: 0, length: separator);
        if (!EmailLocalPart(local)) return false;
        string domain = value[(separator + 1)..];
        return !domain.EndsWith('.') && Hostname(domain);
    }

    private static bool EmailLocalPart(ReadOnlySpan<char> local)
    {
        if (local[0] == '.' || local[^1] == '.' || local.Contains("..", StringComparison.Ordinal)) return false;
        foreach (char character in local)
            if (!char.IsAsciiLetterOrDigit(character) && ".!#$%&'*+-/=?^_`{|}~".IndexOf(character, StringComparison.Ordinal) < 0) return false;
        return true;
    }
}
