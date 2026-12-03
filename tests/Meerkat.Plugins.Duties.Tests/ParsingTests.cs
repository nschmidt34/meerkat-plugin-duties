using Meerkat.Plugins.Duties.Checking;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties.Tests;

public class ParsingTests
{
    private static readonly TimeZoneInfo Plus2 = TimeZoneInfo.CreateCustomTimeZone("plus2", TimeSpan.FromHours(2), "plus2", "plus2");

    [Theory]
    [InlineData("1764738912", "2025-12-03T05:15:12+00:00")]
    [InlineData("1764738912.5\n", "2025-12-03T05:15:12.5+00:00")]
    [InlineData("some words\n2026-12-03T05:15:12+01:00\n\n", "2026-12-03T05:15:12+01:00")]
    [InlineData("2026-12-03 05:15:12 +0100", "2026-12-03T05:15:12+01:00")]
    [InlineData("2026-12-03T05:15:12.123456789Z", "2026-12-03T05:15:12.123456789+00:00")]
    [InlineData("2026-12-03 05:15", "2026-12-03T05:15:00+02:00")]
    [InlineData("2026-12-03", "2026-12-03T00:00:00+02:00")]
    [InlineData("2026-12-03T05:15:00-03", "2026-12-03T05:15:00-03:00")]
    public void Timestamp_IsReadFromTheLastLine(string output, string expected)
    {
        Assert.True(Timestamps.TryParse(output, Plus2, out var time));
        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12:00")]
    [InlineData("yesterday")]
    [InlineData("42")]
    [InlineData("2026-13-40")]
    [InlineData("2026-12-03T05:15:00+99:00")]
    [InlineData("1764738912\nbackup failed")]
    public void Timestamp_IsNotGuessed(string output) => Assert.False(Timestamps.TryParse(output, Plus2, out _));

    [Fact]
    public void Arguments_AreOnePerLineAndKeepTheirBlanks()
    {
        var command = CommandSpec.From("  rsync ", "-a\r\n/home/x/My Documents/\n\n$(not expanded)\n");

        Assert.Equal("rsync", command.Program);
        Assert.Equal(["-a", "/home/x/My Documents/", "$(not expanded)"], command.Arguments);
        Assert.Equal("rsync -a \"/home/x/My Documents/\" \"$(not expanded)\"", command.Text);
    }

    [Theory]
    [InlineData(CheckSource.Program, null, 12)]
    [InlineData(CheckSource.FileTime, null, 1)]
    [InlineData(CheckSource.Program, 48, 48)]
    public void Interval_DefaultsByKindOfSource(CheckSource source, int? hours, int expected) =>
        Assert.Equal(TimeSpan.FromHours(expected), new Duty { Source = source, IntervalHours = hours }.Interval);
}
