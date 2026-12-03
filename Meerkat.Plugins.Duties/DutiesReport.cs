using Meerkat.Abstractions;
using Meerkat.Plugins.Duties.Checking;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties;

/// <summary>What the status bar and the cards say.</summary>
public static class DutiesReport
{
    public const string RunActionId = "run";

    public static (WidgetStatus? Status, IReadOnlyList<WidgetAlert> Alerts) Of(DutiesController controller)
    {
        var items = controller.Items
            .Select(duty => (Duty: duty, Verdict: controller.VerdictOf(duty), Run: controller.RunOf(duty.Id)))
            .OrderBy(item => item.Verdict.Level)
            .ThenBy(item => item.Duty.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var alerts = new List<WidgetAlert>();
        var failedRuns = 0;
        foreach (var (duty, verdict, run) in items)
        {
            var action = duty.CanRun && !controller.IsRunning(duty.Id)
                ? new WidgetAlertAction("Run now", RunActionId, duty.Id)
                : null;
            var alert = verdict.Level switch
            {
                DutyLevel.Overdue => new WidgetAlert(WidgetSeverity.Error, $"{duty.Name} is overdue", verdict.Text, verdict.Since) { Action = action },
                DutyLevel.DueSoon => new WidgetAlert(WidgetSeverity.Warning, $"{duty.Name} is due soon", verdict.Text, verdict.Since) { Action = action },

                // Not knowing is not the same as overdue; it gets a card of its own only once the time would be up.
                DutyLevel.Unknown => new WidgetAlert(WidgetSeverity.Warning, $"{duty.Name} cannot be checked", verdict.Text, verdict.Since, verdict.IsPastDue),
                _ => null,
            };
            if (alert is not null)
            {
                alerts.Add(alert);
            }

            // A run the user stopped is their choice; it is only shown on the page.
            if (run is { Dismissed: false, Outcome: RunOutcome.Failed or RunOutcome.TimedOut or RunOutcome.Interrupted })
            {
                failedRuns++;
                alerts.Add(new WidgetAlert(
                    WidgetSeverity.Warning,
                    run.Outcome == RunOutcome.Interrupted ? $"{duty.Name}: outcome of the last run unknown" : $"{duty.Name}: the last run failed",
                    run.Detail ?? string.Empty,
                    run.EndedAt ?? run.StartedAt));
            }
        }

        return (StatusOf([.. items.Select(item => item.Verdict.Level)], failedRuns), alerts);
    }

    private static WidgetStatus? StatusOf(List<DutyLevel> levels, int failedRuns)
    {
        // Nothing set up, or nothing looked at yet: nothing to report.
        if (levels.Count == 0 || (failedRuns == 0 && levels.All(level => level == DutyLevel.Pending)))
        {
            return null;
        }

        int Count(DutyLevel level) => levels.Count(each => each == level);
        var (summary, severity) =
            Count(DutyLevel.Overdue) > 0 ? ($"{Count(DutyLevel.Overdue)} overdue", WidgetSeverity.Error)
            : Count(DutyLevel.DueSoon) > 0 ? ($"{Count(DutyLevel.DueSoon)} due", WidgetSeverity.Warning)
            : Count(DutyLevel.Unknown) > 0 ? ($"{Count(DutyLevel.Unknown)} unchecked", WidgetSeverity.Warning)
            : failedRuns > 0 ? ("run failed", WidgetSeverity.Warning)
            : ($"{Count(DutyLevel.Ok)}/{levels.Count}", WidgetSeverity.Ok);
        return new WidgetStatus("Duties", summary, severity);
    }
}
