using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.Duties.Checking;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties.ViewModels;

public sealed partial class DutiesViewModel(DutiesController controller, IOverlayCommands commands, TimeProvider timeProvider) : ObservableObject
{
    // Reads the output of a running program; stopped when nothing runs.
    private DispatcherTimer? _outputTimer;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _summary = string.Empty;

    public ObservableCollection<DutyViewModel> Items { get; } = [];

    /// <summary>Brings the tab up to date, keeping the entries that are there, with what is open on them.</summary>
    public void Update()
    {
        var items = controller.Items
            .Select(duty => (Duty: duty, Verdict: controller.VerdictOf(duty)))
            .OrderBy(item => item.Verdict.Level)
            .ThenBy(item => item.Duty.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var gone in Items.Where(shown => items.All(item => item.Duty.Id != shown.Id)).ToList())
        {
            Items.Remove(gone);
        }

        for (var index = 0; index < items.Count; index++)
        {
            var (duty, verdict) = items[index];
            var shown = Items.FirstOrDefault(item => item.Id == duty.Id);
            if (shown is null)
            {
                Items.Insert(index, shown = new DutyViewModel(duty.Id));
            }
            else if (Items.IndexOf(shown) != index)
            {
                Items.Move(Items.IndexOf(shown), index);
            }

            Show(shown, duty, verdict);
        }

        IsEmpty = items.Count == 0;
        var attention = items.Count(item => item.Verdict.Level is DutyLevel.Overdue or DutyLevel.DueSoon or DutyLevel.Unknown);
        Summary = items.Count == 0 ? "nothing set up"
            : attention == 0 ? (items.Count == 1 ? "1 item" : $"{items.Count} items")
            : $"{attention} of {items.Count} need attention";

        if (controller.IsAnyRunning && _outputTimer is null)
        {
            _outputTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _outputTimer.Tick += (_, _) => ReadOutput();
            _outputTimer.Start();
        }
        else if (!controller.IsAnyRunning)
        {
            Stop();
        }
    }

    public void Stop()
    {
        _outputTimer?.Stop();
        _outputTimer = null;
    }

    public void ReadOutput()
    {
        foreach (var item in Items)
        {
            item.Output = controller.OutputOf(item.Id) is { Version: > 0 } log ? log.Text : null;
        }
    }

    private void Show(DutyViewModel shown, Duty duty, DutyVerdict verdict)
    {
        var state = controller.CheckOf(duty);
        var run = controller.RunOf(duty.Id);
        shown.Name = duty.Name;
        shown.StateText = verdict.Text;
        shown.IsError = verdict.Level == DutyLevel.Overdue;
        shown.IsWarning = verdict.Level is DutyLevel.DueSoon or DutyLevel.Unknown;
        shown.IsOk = verdict.Level == DutyLevel.Ok;
        shown.CanCheck = duty.Kind == DutyKind.Check;
        shown.IsChecking = controller.IsChecking(duty.Id);
        shown.CheckedText = duty.Kind != DutyKind.Check ? null
            : shown.IsChecking ? "Checking …"
            : state is null ? null
            : $"Checked {DutyEvaluator.Ago(timeProvider.GetUtcNow() - state.CheckedAt)}";
        shown.IsRunning = controller.IsRunning(duty.Id);
        shown.CanRun = duty.CanRun && !shown.IsRunning;

        // A question only stands for the program it named.
        var command = duty.Run?.Text ?? string.Empty;
        if (shown.IsAsking && (command != shown.CommandText || !shown.CanRun))
        {
            shown.IsAsking = false;
        }

        shown.CommandText = command;
        shown.Output = controller.OutputOf(duty.Id) is { Version: > 0 } log ? log.Text : null;
        var isOver = run is { Dismissed: false } && !shown.IsRunning;
        shown.RunText = shown.IsRunning ? "Running …"
            : isOver ? $"{OutcomeText(run!.Outcome)} {TimeZoneInfo.ConvertTime(run.EndedAt ?? run.StartedAt, timeProvider.LocalTimeZone):yyyy-MM-dd HH:mm}. {run.Detail}"
            : null;
        shown.IsRunProblem = isOver && run!.Outcome != RunOutcome.Succeeded;
        shown.CanDismiss = isOver;
    }

    private static string OutcomeText(RunOutcome outcome) => outcome switch
    {
        RunOutcome.Succeeded => "Run succeeded",
        RunOutcome.Failed => "Run failed",
        RunOutcome.TimedOut => "Run timed out",
        RunOutcome.Cancelled => "Run cancelled",
        RunOutcome.Interrupted => "Run interrupted",
        _ => "Run",
    };

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Refresh() => controller.CheckAllAsync();

    [RelayCommand]
    private void OpenSettings() => commands.OpenSettings();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Check(DutyViewModel item) => controller.CheckAsync(item.Id);

    [RelayCommand]
    private void AskRun(DutyViewModel item)
    {
        item.Question = $"Run the program for {item.Name}?";
        item.IsAsking = true;
    }

    [RelayCommand]
    private void CancelAsk(DutyViewModel item) => item.IsAsking = false;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ConfirmRun(DutyViewModel item)
    {
        if (item.IsAsking)
        {
            item.IsAsking = false;
            await controller.RunAsync(item.Id);
        }
    }

    [RelayCommand]
    private void CancelRun(DutyViewModel item) => controller.CancelRun(item.Id);

    [RelayCommand]
    private void Dismiss(DutyViewModel item) => controller.Dismiss(item.Id);
}
