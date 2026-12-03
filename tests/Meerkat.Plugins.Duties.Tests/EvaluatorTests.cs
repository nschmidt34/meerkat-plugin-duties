using Meerkat.Plugins.Duties.Checking;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties.Tests;

public class EvaluatorTests
{
    private static readonly DateTimeOffset Now = Setup.Start;

    private static DutyVerdict Deadline(string date) =>
        DutyEvaluator.Evaluate(Setup.Deadline("d", "Certificate", date), null, Now, TimeZoneInfo.Utc);

    private static Duty Backup() => Setup.Backup("b", "Backup");

    private static CheckState Checked(Duty duty, double checkedHoursAgo, double? doneHoursAgo, string? problem = null) => new()
    {
        Fingerprint = duty.CheckFingerprint,
        CheckedAt = Now.AddHours(-checkedHoursAgo),
        Done = doneHoursAgo is { } hours ? Now.AddHours(-hours) : null,
        Problem = problem,
        FailingSince = problem is null ? null : Now.AddHours(-checkedHoursAgo),
    };

    [Theory]
    [InlineData("2027-03-01", DutyLevel.Ok, "Due in 88 days (2027-03-01)")]
    [InlineData("2026-12-18", DutyLevel.Ok, "Due in 15 days (2026-12-18)")]
    [InlineData("2026-12-17", DutyLevel.DueSoon, "Due in 14 days (2026-12-17)")]
    [InlineData("2026-12-04", DutyLevel.DueSoon, "Due in 1 day (2026-12-04)")]
    [InlineData("2026-12-03", DutyLevel.Overdue, "Due today (2026-12-03)")]
    [InlineData("2026-11-30", DutyLevel.Overdue, "Overdue by 3 days (2026-11-30)")]
    [InlineData("soon", DutyLevel.Unknown, "No valid date is set.")]
    public void Deadline_IsJudgedByTheDay(string date, DutyLevel level, string text)
    {
        var verdict = Deadline(date);

        Assert.Equal((level, text), (verdict.Level, verdict.Text));
    }

    [Fact]
    public void Deadline_KeepsTheMomentSinceWhenItWarns()
    {
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero), Deadline("2026-12-17").Since);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero), Deadline("2026-11-30").Since);
    }

    [Theory]
    [InlineData(10, DutyLevel.Ok)]
    [InlineData(25.5, DutyLevel.DueSoon)]
    [InlineData(27, DutyLevel.Overdue)]
    public void Check_IsJudgedByItsAge(double doneHoursAgo, DutyLevel level)
    {
        var duty = Backup();

        Assert.Equal(level, DutyEvaluator.Evaluate(duty, Checked(duty, 0, doneHoursAgo), Now, TimeZoneInfo.Utc).Level);
    }

    [Fact]
    public void Check_ThatCannotRunIsNotTheSameAsOverdue()
    {
        var duty = Backup();

        var fresh = DutyEvaluator.Evaluate(duty, Checked(duty, 1, 3, "No route to host."), Now, TimeZoneInfo.Utc);
        var old = DutyEvaluator.Evaluate(duty, Checked(duty, 1, 50, "No route to host."), Now, TimeZoneInfo.Utc);

        Assert.Equal((DutyLevel.Unknown, false), (fresh.Level, fresh.IsPastDue));
        Assert.Equal("Cannot be checked: No route to host. Last known: done 3 hours ago.", fresh.Text);
        Assert.Equal((DutyLevel.Unknown, true), (old.Level, old.IsPastDue));
        Assert.Contains("too long ago by now", old.Text);
        Assert.Equal(Now.AddHours(-1), old.Since);
    }

    [Fact]
    public void Check_OldAnswerIsNotTurnedIntoOverdueBeforeLookingAgain()
    {
        var duty = Backup();

        // Checked ten hours ago, when it was done twenty hours before that: by now a night has passed.
        var state = Checked(duty, 10, 30);
        state.Done = Now.AddHours(-30);

        // The maximum age of 26 hours was passed 4 hours ago, after the last check.
        Assert.Equal(DutyLevel.Ok, DutyEvaluator.Evaluate(duty, state, Now, TimeZoneInfo.Utc).Level);
        Assert.True(DutyEvaluator.IsCheckDue(duty, state, Now));

        // A check made after that moment is believed.
        Assert.Equal(DutyLevel.Overdue, DutyEvaluator.Evaluate(duty, Checked(duty, 1, 30), Now, TimeZoneInfo.Utc).Level);
        Assert.False(DutyEvaluator.IsCheckDue(duty, Checked(duty, 1, 30), Now));
    }

    [Fact]
    public void Check_WhenOnlyAskedSaysAsOfWhen()
    {
        var duty = Backup();
        duty.IntervalHours = 0;

        var verdict = DutyEvaluator.Evaluate(duty, Checked(duty, 10, 30), Now, TimeZoneInfo.Utc);

        Assert.Equal(DutyLevel.Overdue, verdict.Level);
        Assert.EndsWith("as of 2026-12-03 02:00", verdict.Text);
        Assert.False(DutyEvaluator.IsCheckDue(duty, null, Now));
        Assert.False(DutyEvaluator.IsCheckDue(duty, Checked(duty, 1000, 2000), Now));
        Assert.Equal(DutyLevel.Pending, DutyEvaluator.Evaluate(duty, null, Now, TimeZoneInfo.Utc).Level);
    }

    [Theory]
    [InlineData(11.9, 12, false)]
    [InlineData(12, 13, true)]

    // A failed check waits for its interval too: a machine that is off is not asked again and again.
    [InlineData(2, null, false)]
    public void Programs_ArePolledRarely(double checkedHoursAgo, int? doneHoursAgo, bool isDue)
    {
        var duty = Backup();
        var state = Checked(duty, checkedHoursAgo, doneHoursAgo, doneHoursAgo is null ? "unreachable" : null);

        Assert.Equal(isDue, DutyEvaluator.IsCheckDue(duty, state, Now));
        Assert.True(DutyEvaluator.IsCheckDue(duty, null, Now));
    }

    [Fact]
    public void Deadline_IsNeverPolled() => Assert.False(DutyEvaluator.IsCheckDue(Setup.Deadline("d", "x", "2027-01-01"), null, Now));
}
