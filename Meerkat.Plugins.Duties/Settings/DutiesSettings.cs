using System.Text.Json.Serialization;
using Meerkat.Plugins.Duties.Programs;

namespace Meerkat.Plugins.Duties.Settings;

public enum DutyKind
{
    /// <summary>A name and a date, such as when a certificate ends.</summary>
    Deadline,

    /// <summary>Something that has to have been done recently, such as a backup.</summary>
    Check,
}

public enum CheckSource
{
    /// <summary>The time a file or folder was last changed.</summary>
    FileTime,

    /// <summary>The newest time among what lies directly in a folder.</summary>
    NewestInFolder,

    /// <summary>A program that prints the time.</summary>
    Program,
}

public enum TimeUnit
{
    Hours,
    Days,
}

public sealed record Age(int Amount, TimeUnit Unit)
{
    [JsonIgnore]
    public TimeSpan Span => Unit == TimeUnit.Days ? TimeSpan.FromDays(Amount) : TimeSpan.FromHours(Amount);
}

/// <summary>One thing to be reminded of. It holds names and times, never a token or another secret.</summary>
public sealed class Duty
{
    public const int DefaultWarnDays = 14;
    public const int DefaultProgramIntervalHours = 12;
    public const int DefaultFileIntervalHours = 1;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public DutyKind Kind { get; set; }

    /// <summary>Of a deadline, as "yyyy-MM-dd".</summary>
    public string? Date { get; set; }

    /// <summary>How many days before a deadline the warning starts.</summary>
    public int WarnDays { get; set; } = DefaultWarnDays;

    public CheckSource Source { get; set; }

    public string? Path { get; set; }

    public CommandSpec? Check { get; set; }

    /// <summary>Hours between two checks; 0 checks only when asked, null takes the default of the source.</summary>
    public int? IntervalHours { get; set; }

    public Age MaxAge { get; set; } = new(7, TimeUnit.Days);

    /// <summary>How long before the maximum age is reached the warning starts.</summary>
    public Age WarnAhead { get; set; } = new(1, TimeUnit.Days);

    /// <summary>What "Run now" starts, after asking.</summary>
    public CommandSpec? Run { get; set; }

    public int RunTimeoutMinutes { get; set; } = 60;

    [JsonIgnore]
    public bool CanRun => Run is { IsSet: true };

    [JsonIgnore]
    public TimeSpan Interval => TimeSpan.FromHours(
        IntervalHours ?? (Source == CheckSource.Program ? DefaultProgramIntervalHours : DefaultFileIntervalHours));

    /// <summary>Changes with what the check looks at, so that an old answer is not taken for the new question.</summary>
    [JsonIgnore]
    public string CheckFingerprint => Source == CheckSource.Program
        ? $"{Kind}|{Source}|{Check?.Program}|{string.Join('\u001f', Check?.Arguments ?? [])}"
        : $"{Kind}|{Source}|{Path}";
}

/// <summary>What the last check said.</summary>
public sealed class CheckState
{
    public string Fingerprint { get; set; } = string.Empty;

    public DateTimeOffset CheckedAt { get; set; }

    /// <summary>When it was last done, as far as the last check that worked said.</summary>
    public DateTimeOffset? Done { get; set; }

    /// <summary>Why the last check could not run; null if it did.</summary>
    public string? Problem { get; set; }

    public DateTimeOffset? FailingSince { get; set; }
}

public enum RunOutcome
{
    Running,
    Succeeded,
    Failed,
    TimedOut,
    Cancelled,

    /// <summary>Meerkat or the widget stopped while it ran: how far it got is not known.</summary>
    Interrupted,
}

/// <summary>The last "Run now" of an item. What the program printed is not kept.</summary>
public sealed class RunRecord
{
    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public RunOutcome Outcome { get; set; }

    public string? Detail { get; set; }

    public bool Dismissed { get; set; }
}

public sealed class DutiesSettings
{
    public List<Duty> Items { get; set; } = [];

    public Dictionary<string, CheckState> Checks { get; set; } = [];

    public Dictionary<string, RunRecord> Runs { get; set; } = [];
}
