using System.Globalization;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties.Checking;

/// <summary>Ordered by how much it matters, most first.</summary>
public enum DutyLevel
{
    Overdue,

    /// <summary>The check cannot run, so nobody knows whether it was done.</summary>
    Unknown,
    DueSoon,

    /// <summary>Not looked at yet.</summary>
    Pending,
    Ok,
}

/// <param name="Text">What to say about it: "Last done 3 days ago".</param>
/// <param name="Since">Since when it is in this level, stable across refreshes.</param>
/// <param name="IsPastDue">For <see cref="DutyLevel.Unknown"/>: by what was known last, it is overdue by now.</param>
public sealed record DutyVerdict(DutyLevel Level, string Text, DateTimeOffset Since, bool IsPastDue = false);

public static class DutyEvaluator
{
    /// <summary>The least time between two checks that the passing of a due time brings about.</summary>
    internal static readonly TimeSpan ProgramGap = TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan FileGap = TimeSpan.FromMinutes(5);

    public static DutyVerdict Evaluate(Duty duty, CheckState? state, DateTimeOffset now, TimeZoneInfo zone) =>
        duty.Kind == DutyKind.Deadline ? Deadline(duty, now, zone) : Check(duty, state, now, zone);

    /// <summary>Whether it is time to check again by itself.</summary>
    public static bool IsCheckDue(Duty duty, CheckState? state, DateTimeOffset now)
    {
        if (duty.Kind != DutyKind.Check || duty.Interval <= TimeSpan.Zero)
        {
            return false;
        }

        if (state is null || now - state.CheckedAt >= duty.Interval || state.CheckedAt > now)
        {
            return true;
        }

        return IsOutdated(duty, state, now) && now - state.CheckedAt >= (duty.Source == CheckSource.Program ? ProgramGap : FileGap);
    }

    public static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    // The warning or the maximum age was reached since the last check. It may well have been done again
    // meanwhile, so this is looked at before anything is claimed.
    private static bool IsOutdated(Duty duty, CheckState state, DateTimeOffset now)
    {
        if (state is not { Problem: null, Done: { } done })
        {
            return false;
        }

        var due = done + duty.MaxAge.Span;
        return Passed(due - duty.WarnAhead.Span) || Passed(due);

        bool Passed(DateTimeOffset threshold) => state.CheckedAt < threshold && threshold <= now;
    }

    private static DutyVerdict Deadline(Duty duty, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!TryParseDate(duty.Date, out var date))
        {
            return new DutyVerdict(DutyLevel.Unknown, "No valid date is set.", new DateTimeOffset(now.Date, now.Offset));
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var days = date.DayNumber - today.DayNumber;
        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        DateTimeOffset Midnight(DateOnly of)
        {
            var clock = of.ToDateTime(TimeOnly.MinValue);
            return new DateTimeOffset(clock, zone.GetUtcOffset(clock));
        }

        if (days < 0)
        {
            return new DutyVerdict(DutyLevel.Overdue, $"Overdue by {Plural(-days, "day")} ({day})", Midnight(date));
        }

        if (days == 0)
        {
            return new DutyVerdict(DutyLevel.Overdue, $"Due today ({day})", Midnight(date));
        }

        var warn = Math.Max(0, duty.WarnDays);
        return days <= warn
            ? new DutyVerdict(DutyLevel.DueSoon, $"Due in {Plural(days, "day")} ({day})", Midnight(date.DayNumber > warn ? date.AddDays(-warn) : date))
            : new DutyVerdict(DutyLevel.Ok, $"Due in {Plural(days, "day")} ({day})", now);
    }

    private static DutyVerdict Check(Duty duty, CheckState? state, DateTimeOffset now, TimeZoneInfo zone)
    {
        var isManual = duty.Interval <= TimeSpan.Zero;
        if (state is null)
        {
            return new DutyVerdict(DutyLevel.Pending, isManual ? "Not checked yet. It is checked only when you ask." : "Not checked yet.", now);
        }

        if (state.Problem is { } problem)
        {
            var isPastDue = state.Done + duty.MaxAge.Span <= now;
            var known = state.Done is { } last
                ? $" Last known: done {Ago(now - last)}{(isPastDue ? ", which is too long ago by now" : string.Empty)}."
                : string.Empty;
            return new DutyVerdict(DutyLevel.Unknown, $"Cannot be checked: {problem}{known}", state.FailingSince ?? state.CheckedAt, isPastDue);
        }

        if (state.Done is not { } done)
        {
            return new DutyVerdict(DutyLevel.Pending, "Not checked yet.", now);
        }

        // Until the check that is about to run has looked, only what was true at the last one is claimed.
        var at = !isManual && IsOutdated(duty, state, now) ? state.CheckedAt : now;
        var due = done + duty.MaxAge.Span;
        var ago = $"Last done {Ago(now - done)} ({TimeZoneInfo.ConvertTime(done, zone):yyyy-MM-dd HH:mm})";
        var asOf = isManual ? $", as of {TimeZoneInfo.ConvertTime(state.CheckedAt, zone):yyyy-MM-dd HH:mm}" : string.Empty;
        if (at >= due)
        {
            return new DutyVerdict(DutyLevel.Overdue, $"{ago}; allowed are {Span(duty.MaxAge.Span)}{asOf}", due);
        }

        return at >= due - duty.WarnAhead.Span && duty.WarnAhead.Amount > 0
            ? new DutyVerdict(DutyLevel.DueSoon, $"{ago}; due in {Span(due - now)}{asOf}", due - duty.WarnAhead.Span)
            : new DutyVerdict(DutyLevel.Ok, $"{ago}{asOf}", now);
    }

    internal static string Ago(TimeSpan span) => span < TimeSpan.FromMinutes(1) ? "just now" : Span(span) + " ago";

    internal static string Span(TimeSpan span) =>
        span >= TimeSpan.FromHours(48) ? Plural((int)span.TotalDays, "day")
        : span >= TimeSpan.FromHours(1) ? Plural((int)span.TotalHours, "hour")
        : Plural(Math.Max(0, (int)span.TotalMinutes), "minute");

    internal static string Plural(int count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";
}
