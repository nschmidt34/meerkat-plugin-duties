using System.Globalization;
using System.Text.RegularExpressions;

namespace Meerkat.Plugins.Duties.Checking;

/// <summary>Reads the time a check program prints.</summary>
public static partial class Timestamps
{
    /// <summary>
    /// Takes the last line that is not empty: seconds since 1970 ("1764738912" or "1764738912.5") or an
    /// ISO 8601 date with or without time and offset. A time without offset is local time. Nothing else is
    /// guessed at, so that a stray "12:00" is not read as noon today.
    /// </summary>
    public static bool TryParse(string output, TimeZoneInfo local, out DateTimeOffset time)
    {
        time = default;
        var line = output.Split('\n').Select(part => part.Trim()).LastOrDefault(part => part.Length > 0);
        if (line is null)
        {
            return false;
        }

        if (UnixSeconds().IsMatch(line))
        {
            time = DateTimeOffset.FromUnixTimeMilliseconds((long)(double.Parse(line, CultureInfo.InvariantCulture) * 1000));
            return true;
        }

        var match = Iso().Match(line);
        if (!match.Success
            || !DateTime.TryParse(match.Groups["local"].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock))
        {
            return false;
        }

        var zone = match.Groups["offset"].Value;
        TimeSpan offset;
        if (zone.Length == 0)
        {
            offset = local.GetUtcOffset(clock);
        }
        else if (zone == "Z")
        {
            offset = TimeSpan.Zero;
        }
        else
        {
            var digits = zone[1..].Replace(":", string.Empty, StringComparison.Ordinal).PadRight(4, '0');
            offset = new TimeSpan(int.Parse(digits[..2], CultureInfo.InvariantCulture), int.Parse(digits[2..], CultureInfo.InvariantCulture), 0);
            if (offset > TimeSpan.FromHours(14))
            {
                return false;
            }

            if (zone[0] == '-')
            {
                offset = -offset;
            }
        }

        time = new DateTimeOffset(DateTime.SpecifyKind(clock, DateTimeKind.Unspecified), offset);
        return true;
    }

    [GeneratedRegex(@"^\d{9,11}(\.\d+)?$")]
    private static partial Regex UnixSeconds();

    [GeneratedRegex(@"^(?<local>\d{4}-\d{2}-\d{2}([T ]\d{2}:\d{2}(:\d{2}(\.\d+)?)?)?) ?(?<offset>Z|[+-]\d{2}(:?\d{2})?)?$")]
    private static partial Regex Iso();
}
