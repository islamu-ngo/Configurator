namespace Configurator.Core.Definitions;

internal static class DefinitionTimeFormats
{
    internal static bool IsoDate(ReadOnlySpan<char> text)
    {
        if (text.Length != 10 || text[4] != '-' || text[7] != '-') return false;
        return TryAsciiNumber(text[..4], out int year) && year != 0
            && TryAsciiNumber(text[5..7], out int month) && month is >= 1 and <= 12
            && TryAsciiNumber(text[8..], out int day) && day > 0 && day <= DaysInMonth(year: year, month: month);
    }

    private static int DaysInMonth(int year, int month) => month switch
    {
        2 => year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28,
        4 or 6 or 9 or 11 => 30,
        _ => 31
    };

    internal static bool IsoDateTime(string text)
    {
        if (text.Length is < 20 or > 35 || text[10] != 'T') return false;
        return IsoDate(text.AsSpan(start: 0, length: 10))
            && Clock(text.AsSpan(start: 11, length: 8)) && ZoneAfterFraction(text.AsSpan(19));
    }

    private static bool Clock(ReadOnlySpan<char> time) => time[2] == ':' && time[5] == ':'
        && TryAsciiNumber(time[..2], out int hour) && hour <= 23
        && TryAsciiNumber(time[3..5], out int minute) && minute <= 59
        && TryAsciiNumber(time[6..], out int second) && second <= 59;

    private static bool ZoneAfterFraction(ReadOnlySpan<char> zone)
    {
        if (zone[0] == '.')
        {
            int end = 1;
            while (end < zone.Length && char.IsAsciiDigit(zone[end])) end++;
            if (end is < 2 or > 10) return false;
            zone = zone[end..];
        }
        return zone is "Z" || ZoneOffset(zone);
    }

    private static bool ZoneOffset(ReadOnlySpan<char> zone) => zone.Length == 6 && zone[0] is '+' or '-' && zone[3] == ':'
        && TryAsciiNumber(zone[1..3], out int offsetHour) && offsetHour <= 23
        && TryAsciiNumber(zone[4..], out int offsetMinute) && offsetMinute <= 59;

    private static bool TryAsciiNumber(ReadOnlySpan<char> digits, out int number)
    {
        number = 0;
        foreach (char digit in digits)
        {
            if (!char.IsAsciiDigit(digit)) return false;
            number = number * 10 + digit - '0';
        }
        return true;
    }

    /// <summary>RFC 3339 Appendix A duration: <c>PnW</c>, or date and/or time components in descending order.</summary>
    internal static bool Duration(string value)
    {
        if (value.Length < 3 || value[0] != 'P') return false;
        if (value[^1] == 'W') return WeekCount(value.AsSpan(start: 1, length: value.Length - 2));
        int time = value.IndexOf('T', StringComparison.Ordinal);
        if (time == value.Length - 1) return false;
        if (time < 0) return Components(value.AsSpan(1), "YMD");
        return Components(value.AsSpan(start: 1, length: time - 1), "YMD")
            && Components(value.AsSpan(time + 1), "HMS");
    }

    private static bool WeekCount(ReadOnlySpan<char> digits)
    {
        foreach (char digit in digits)
            if (!char.IsAsciiDigit(digit)) return false;
        return true;
    }

    private static bool Components(ReadOnlySpan<char> text, string units)
    {
        int unit = 0;
        int digits = 0;
        foreach (char character in text)
        {
            if (char.IsAsciiDigit(character)) { digits++; continue; }
            int position = units.IndexOf(character, unit);
            if (digits == 0 || position < 0) return false;
            unit = position + 1;
            digits = 0;
        }
        return digits == 0;
    }

    private static readonly (int Minimum, int Maximum, string[] Names)[] CronFields =
    [
        (0, 59, []), (0, 23, []), (1, 31, []),
        (1, 12, ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"]),
        (0, 7, ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"])
    ];

    /// <summary>Five-field POSIX cron with lists, ranges, steps and English month/day abbreviations.</summary>
    internal static bool Cron(string value)
    {
        if (value.Length > 1024) return false;
        string[] fields = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5) return false;
        for (int index = 0; index < fields.Length; index++)
        {
            foreach (string item in fields[index].Split(','))
                if (!CronItem(item, index)) return false;
        }
        return true;
    }

    private static bool CronItem(string item, int index)
    {
        int slash = item.IndexOf('/', StringComparison.Ordinal);
        string range = slash < 0 ? item : item[..slash];
        if (slash >= 0 && !CronStep(item.AsSpan(slash + 1), CronFields[index].Maximum)) return false;
        if (range == "*") return true;
        int dash = range.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0) return CronValue(range, index, out _);
        return CronValue(range[..dash], index, out int low)
            && CronValue(range[(dash + 1)..], index, out int high) && low <= high;
    }

    private static bool CronStep(ReadOnlySpan<char> step, int maximum) =>
        int.TryParse(step, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number)
        && number >= 1 && number <= maximum + 1;

    private static bool CronValue(string text, int index, out int number)
    {
        (int minimum, int maximum, string[] names) = CronFields[index];
        int position = Array.FindIndex(names, name => name.Equals(text, StringComparison.OrdinalIgnoreCase));
        number = position >= 0 ? position + minimum : -1;
        if (position >= 0) return true;
        return text.Length is > 0 and <= 2 && int.TryParse(text, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out number) && number >= minimum && number <= maximum;
    }
}
