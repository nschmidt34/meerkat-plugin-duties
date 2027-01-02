using System.Globalization;
using Meerkat.Abstractions;
using Meerkat.Plugins.Duties.Checking;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties;

/// <summary>
/// Checks the items when it is time to, and runs their programs when asked. To be used on the UI thread;
/// the work itself happens in the background.
/// </summary>
public sealed class DutiesController(DutiesSettingsSource source, IDutyChecker checker, IProgramRunner programs, TimeProvider timeProvider)
{
    private readonly Dictionary<string, Task> _checks = [];
    private readonly HashSet<string> _checking = [];
    private readonly Dictionary<string, CancellationTokenSource> _runs = [];
    private readonly Dictionary<string, Task> _runTasks = [];
    private readonly Dictionary<string, OutputLog> _outputs = [];
    private CancellationTokenSource _lifetime = new();

    public event EventHandler? Changed;

    public IReadOnlyList<Duty> Items => source.Current.Items;

    public bool IsAnyRunning => _runs.Count > 0;

    public CheckState? CheckOf(Duty duty) =>
        source.Current.Checks.GetValueOrDefault(duty.Id) is { } state && state.Fingerprint == duty.CheckFingerprint ? state : null;

    public RunRecord? RunOf(string id) => source.Current.Runs.GetValueOrDefault(id);

    public DutyVerdict VerdictOf(Duty duty) =>
        DutyEvaluator.Evaluate(duty, CheckOf(duty), timeProvider.GetUtcNow(), timeProvider.LocalTimeZone);

    public bool IsChecking(string id) => _checking.Contains(id);

    public bool IsRunning(string id) => _runs.ContainsKey(id);

    public OutputLog? OutputOf(string id) => _outputs.GetValueOrDefault(id);

    public void Start()
    {
        if (_lifetime.IsCancellationRequested)
        {
            _lifetime = new CancellationTokenSource();
        }

        // A run that was still going when Meerkat ended has no known outcome.
        var orphans = source.Current.Runs.Where(run => run.Value.Outcome == RunOutcome.Running && !IsRunning(run.Key)).ToList();
        if (orphans.Count > 0)
        {
            source.Remember(_ =>
            {
                foreach (var (_, record) in orphans)
                {
                    record.Outcome = RunOutcome.Interrupted;
                    record.EndedAt = timeProvider.GetUtcNow();
                    record.Detail = "It was still running when Meerkat or the widget stopped. How far it got is not known.";
                }
            });
        }
    }

    public async Task StopAsync()
    {
        await _lifetime.CancelAsync();
        await Task.WhenAll([.. _checks.Values, .. _runTasks.Values]);
    }

    /// <summary>Checks what is due by itself.</summary>
    public Task CheckDueAsync() => Task.WhenAll(Items
        .Where(duty => !IsRunning(duty.Id) && DutyEvaluator.IsCheckDue(duty, CheckOf(duty), timeProvider.GetUtcNow()))
        .Select(duty => CheckAsync(duty.Id))
        .ToList());

    /// <summary>Checks everything, because the user asked.</summary>
    public Task CheckAllAsync() => Task.WhenAll(Items.Where(duty => duty.Kind == DutyKind.Check).Select(duty => CheckAsync(duty.Id)).ToList());

    public Task CheckAsync(string id)
    {
        if (_lifetime.IsCancellationRequested || source.Find(id) is not { Kind: DutyKind.Check } duty)
        {
            return Task.CompletedTask;
        }

        if (_checking.Contains(id))
        {
            return _checks[id];
        }

        _checking.Add(id);
        var task = CheckCoreAsync(duty, _lifetime.Token);
        _checks[id] = task;
        return task;
    }

    public void CancelRun(string id)
    {
        if (_runs.TryGetValue(id, out var run))
        {
            run.Cancel();
        }
    }

    /// <summary>What was removed while it ran has no place left from which to stop it.</summary>
    public void CancelRemoved()
    {
        foreach (var (id, run) in _runs.Where(run => source.Find(run.Key) is null).ToList())
        {
            run.Cancel();
        }
    }

    public void Dismiss(string id)
    {
        if (RunOf(id) is { } record && !IsRunning(id))
        {
            _outputs.Remove(id);
            source.Remember(_ => record.Dismissed = true);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Runs the program of an item. Whoever calls this has asked the user.</summary>
    public async Task<WidgetActionResult> RunAsync(string id)
    {
        if (source.Find(id) is not { } duty || duty.Run is not { IsSet: true } command)
        {
            return WidgetActionResult.Failure("There is no program to run for this any more.");
        }

        if (IsRunning(id) || _lifetime.IsCancellationRequested)
        {
            return WidgetActionResult.Failure($"{duty.Name}: not started, it is already running or the widget is stopping.");
        }

        var done = new TaskCompletionSource();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _runs[id] = cancellation;
        _runTasks[id] = done.Task;
        try
        {
            return await RunCoreAsync(duty, command, cancellation);
        }
        finally
        {
            _runs.Remove(id);
            done.SetResult();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task<WidgetActionResult> RunCoreAsync(Duty duty, CommandSpec command, CancellationTokenSource cancellation)
    {
        var lifetime = _lifetime.Token;
        var log = new OutputLog();
        _outputs[duty.Id] = log;
        var record = new RunRecord { StartedAt = timeProvider.GetUtcNow(), Outcome = RunOutcome.Running };

        // Written down before it starts: if Meerkat ends meanwhile, the next start knows about it.
        source.Remember(settings => settings.Runs[duty.Id] = record);
        Changed?.Invoke(this, EventArgs.Empty);

        var minutes = Math.Clamp(duty.RunTimeoutMinutes, 1, 24 * 60);
        ProgramResult result;
        try
        {
            result = await programs.RunAsync(new ProgramRequest(command, TimeSpan.FromMinutes(minutes)), log, cancellation.Token);
        }
        catch (Exception exception)
        {
            result = new ProgramResult(ProgramEnd.NotStarted, -1, string.Empty, string.Empty, exception.Message);
        }

        var (outcome, detail) = result.End switch
        {
            ProgramEnd.NotStarted => (RunOutcome.Failed, $"{result.Problem} Nothing ran."),
            ProgramEnd.TimedOut => (RunOutcome.TimedOut, $"It did not finish within {DutyEvaluator.Plural(minutes, "minute")} and was stopped. Part of the work may have happened."),
            ProgramEnd.Cancelled when lifetime.IsCancellationRequested =>
                (RunOutcome.Interrupted, "The widget stopped while it ran. How far it got is not known."),
            ProgramEnd.Cancelled => (RunOutcome.Cancelled, "Stopped on your request. Part of the work may have happened."),
            _ when result.ExitCode == 0 => (RunOutcome.Succeeded, "The program ended with exit code 0."),
            _ => (RunOutcome.Failed, string.Create(CultureInfo.InvariantCulture, $"The program ended with exit code {result.ExitCode}.")),
        };
        if (log.Version == 0 && result.Problem is not null)
        {
            log.Add(result.Problem);
        }

        record.Outcome = outcome;
        record.Detail = detail;
        record.EndedAt = timeProvider.GetUtcNow();

        // Put in anew: the settings may have been read again meanwhile. Not for an item that is gone.
        source.Remember(settings =>
        {
            if (source.Find(duty.Id) is not null)
            {
                settings.Runs[duty.Id] = record;
            }
        });
        Changed?.Invoke(this, EventArgs.Empty);

        // Look again: a check that started before the run ended says nothing about it. One program may do the
        // work of several items, so those with the same one are looked at too, however the run ended.
        if (!lifetime.IsCancellationRequested)
        {
            var touched = Items
                .Where(other => other.Id == duty.Id || (!IsRunning(other.Id) && RunsTheSame(other, command)))
                .Select(other => other.Id)
                .ToList();
            await Task.WhenAll(touched.Select(CheckAgainAsync).ToList());
        }

        if (outcome != RunOutcome.Succeeded)
        {
            return WidgetActionResult.Failure($"{duty.Name}: the run did not succeed.", detail);
        }

        if (source.Find(duty.Id) is { Kind: DutyKind.Check } current && VerdictOf(current) is { Level: DutyLevel.Overdue or DutyLevel.Unknown } verdict)
        {
            return WidgetActionResult.Failure($"{duty.Name}: the program ended with exit code 0, but the check is still not satisfied.", verdict.Text);
        }

        return WidgetActionResult.Success($"{duty.Name}: the program ended with exit code 0.");
    }

    private static bool RunsTheSame(Duty other, CommandSpec command) =>
        other.Run is { IsSet: true } run && run.Program == command.Program && run.Arguments.SequenceEqual(command.Arguments);

    private async Task CheckAgainAsync(string id)
    {
        if (_checking.Contains(id))
        {
            await _checks[id];
        }

        await CheckAsync(id);
    }

    private async Task CheckCoreAsync(Duty duty, CancellationToken cancellationToken)
    {
        var fingerprint = duty.CheckFingerprint;
        var startedAt = timeProvider.GetUtcNow();
        CheckResult result;
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
            result = await checker.CheckAsync(duty, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _checking.Remove(duty.Id);
            return;
        }
        catch (Exception exception)
        {
            result = CheckResult.Failed(exception.Message);
        }

        _checking.Remove(duty.Id);

        // The item may have been removed or pointed elsewhere in the meantime.
        if (source.Find(duty.Id) is { } current && current.CheckFingerprint == fingerprint)
        {
            var old = CheckOf(current);
            source.Remember(settings => settings.Checks[current.Id] = new CheckState
            {
                Fingerprint = fingerprint,
                CheckedAt = startedAt,
                Done = result.Done ?? old?.Done,
                Problem = result.Problem,
                FailingSince = result.Problem is null ? null : old?.FailingSince ?? startedAt,
            });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
