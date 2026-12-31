using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.Duties.Checking;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Views;

namespace Meerkat.Plugins.Duties.Settings;

#pragma warning disable CS0618 // Meerkat still shows such a page; moving to IOverlayWidget.Settings is open.
public sealed class DutiesSettingsPage(DutiesSettingsSource source) : IWidgetSettingsPage
#pragma warning restore CS0618
{
    public Control CreateView() => new DutiesSettingsView { DataContext = new DutiesSettingsPageViewModel(source) };
}

/// <summary>An item as the list of the settings shows it.</summary>
public sealed class DutyRow(Duty duty)
{
    public string Id { get; } = duty.Id;

    public string Name { get; } = duty.Name;

    public string Details { get; } = duty.Kind == DutyKind.Deadline
        ? $"Deadline {duty.Date}"
        : duty.Source switch
        {
            CheckSource.Program => $"Program {duty.Check?.Text}",
            CheckSource.NewestInFolder => $"Newest in {duty.Path}",
            _ => $"Time of {duty.Path}",
        };
}

/// <summary>An item being entered or changed. Nothing is stored until it is saved and everything holds.</summary>
public sealed partial class DutyEditorViewModel : ObservableObject
{
    private readonly Duty _original;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _date;

    [ObservableProperty]
    private string _warnDays;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPathSource), nameof(IsProgramSource), nameof(IntervalPlaceholder))]
    private int _sourceIndex;

    [ObservableProperty]
    private string _path;

    [ObservableProperty]
    private string _checkProgram;

    [ObservableProperty]
    private string _checkArguments;

    [ObservableProperty]
    private string _interval;

    [ObservableProperty]
    private string _maxAge;

    [ObservableProperty]
    private int _maxAgeUnit;

    [ObservableProperty]
    private string _warnAhead;

    [ObservableProperty]
    private int _warnAheadUnit;

    [ObservableProperty]
    private string _runProgram;

    [ObservableProperty]
    private string _runArguments;

    [ObservableProperty]
    private string _runTimeout;

    [ObservableProperty]
    private string? _problem;

    public DutyEditorViewModel(Duty duty, bool isNew)
    {
        _original = duty;
        Heading = isNew
            ? duty.Kind == DutyKind.Deadline ? "NEW DEADLINE" : "NEW CHECK"
            : duty.Kind == DutyKind.Deadline ? "CHANGE DEADLINE" : "CHANGE CHECK";
        _name = duty.Name;
        _date = duty.Date ?? string.Empty;
        _warnDays = Number(duty.WarnDays);
        _sourceIndex = (int)duty.Source;
        _path = duty.Path ?? string.Empty;
        _checkProgram = duty.Check?.Program ?? string.Empty;
        _checkArguments = duty.Check?.ArgumentLines ?? string.Empty;
        _interval = duty.IntervalHours is { } hours ? Number(hours) : string.Empty;
        _maxAge = Number(duty.MaxAge.Amount);
        _maxAgeUnit = (int)duty.MaxAge.Unit;
        _warnAhead = Number(duty.WarnAhead.Amount);
        _warnAheadUnit = (int)duty.WarnAhead.Unit;
        _runProgram = duty.Run?.Program ?? string.Empty;
        _runArguments = duty.Run?.ArgumentLines ?? string.Empty;
        _runTimeout = Number(duty.RunTimeoutMinutes);
    }

    public string Heading { get; }

    public string Id => _original.Id;

    public bool IsDeadline => _original.Kind == DutyKind.Deadline;

    public bool IsCheck => _original.Kind == DutyKind.Check;

    public bool IsPathSource => (CheckSource)SourceIndex != CheckSource.Program;

    public bool IsProgramSource => (CheckSource)SourceIndex == CheckSource.Program;

    public string IntervalPlaceholder => Number(IsProgramSource ? Duty.DefaultProgramIntervalHours : Duty.DefaultFileIntervalHours);

    /// <summary>The item as entered, or null with <see cref="Problem"/> saying what is wrong.</summary>
    public Duty? Build()
    {
        Problem = null;
        if (string.IsNullOrWhiteSpace(Name))
        {
            return Wrong("Enter a name.");
        }

        var duty = new Duty { Id = _original.Id, Kind = _original.Kind, Name = Name.Trim() };
        if (IsDeadline)
        {
            if (!DutyEvaluator.TryParseDate(Date, out _))
            {
                return Wrong("Enter the date as year-month-day, such as 2027-03-31.");
            }

            if (!TryNumber(WarnDays, 0, 3650, out var days))
            {
                return Wrong("Warn ahead: a number of days from 0 to 3650.");
            }

            duty.Date = Date.Trim();
            duty.WarnDays = days;
        }
        else
        {
            duty.Source = (CheckSource)SourceIndex;
            duty.Path = string.IsNullOrWhiteSpace(Path) ? null : Path.Trim();
            duty.Check = Command(CheckProgram, CheckArguments);
            if (IsPathSource && (duty.Path is null || !(System.IO.Path.IsPathFullyQualified(duty.Path) || duty.Path.StartsWith("~/", StringComparison.Ordinal))))
            {
                return Wrong("Enter a full path, or one that starts with \"~/\".");
            }

            if (IsProgramSource && duty.Check is null)
            {
                return Wrong("Enter the program that prints when it was last done.");
            }

            if (!string.IsNullOrWhiteSpace(Interval))
            {
                if (!TryNumber(Interval, 0, 720, out var hours))
                {
                    return Wrong("Check every: hours from 1 to 720, or 0 for only when you ask.");
                }

                duty.IntervalHours = hours;
            }

            if (!TryNumber(MaxAge, 1, 3650, out var amount))
            {
                return Wrong("Maximum age: a number from 1 to 3650.");
            }

            if (!TryNumber(WarnAhead, 0, 3650, out var ahead))
            {
                return Wrong("Warn ahead: a number from 0 to 3650.");
            }

            duty.MaxAge = new Age(amount, (TimeUnit)MaxAgeUnit);
            duty.WarnAhead = new Age(ahead, (TimeUnit)WarnAheadUnit);
            if (ahead > 0 && duty.WarnAhead.Span >= duty.MaxAge.Span)
            {
                return Wrong("The warning has to start less far ahead than the maximum age, or it would never end.");
            }
        }

        duty.Run = Command(RunProgram, RunArguments);
        if (duty.Run is null && !string.IsNullOrWhiteSpace(RunArguments))
        {
            return Wrong("There are arguments for \"Run now\" but no program.");
        }

        if (!TryNumber(RunTimeout, 1, 1440, out var minutes))
        {
            return Wrong("Stop after: minutes from 1 to 1440.");
        }

        duty.RunTimeoutMinutes = minutes;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var command in new[] { IsProgramSource && IsCheck ? duty.Check : null, duty.Run })
        {
            // A blank is fine in the path of a file that is there, looked for where it will be started.
            if (command is not null && command.Program.Contains(' ', StringComparison.Ordinal)
                && !ProgramRunner.FileExists(command.Program, home))
            {
                return Wrong("Enter only the program in its field; the arguments go below, one per line.");
            }
        }

        return duty;
    }

    private static CommandSpec? Command(string program, string arguments) =>
        string.IsNullOrWhiteSpace(program) ? null : CommandSpec.From(program, arguments);

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static bool TryNumber(string text, int least, int most, out int number) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= least && number <= most;

    private Duty? Wrong(string problem)
    {
        Problem = problem;
        return null;
    }
}

public sealed partial class DutiesSettingsPageViewModel : ObservableObject
{
    private readonly DutiesSettingsSource _source;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    private DutyEditorViewModel? _editor;

    public DutiesSettingsPageViewModel(DutiesSettingsSource source)
    {
        _source = source;
        ShowItems();
    }

    public ObservableCollection<DutyRow> Items { get; } = [];

    public bool IsEditing => Editor is not null;

    private void ShowItems()
    {
        Items.Clear();
        foreach (var duty in _source.Current.Items)
        {
            Items.Add(new DutyRow(duty));
        }

        HasItems = Items.Count > 0;
    }

    [RelayCommand]
    private void AddDeadline() => Editor = new DutyEditorViewModel(new Duty { Kind = DutyKind.Deadline }, isNew: true);

    [RelayCommand]
    private void AddCheck() => Editor = new DutyEditorViewModel(new Duty { Kind = DutyKind.Check }, isNew: true);

    [RelayCommand]
    private void Edit(DutyRow row)
    {
        if (_source.Find(row.Id) is { } duty)
        {
            Editor = new DutyEditorViewModel(duty, isNew: false);
        }
    }

    [RelayCommand]
    private void Remove(DutyRow row)
    {
        if (Editor?.Id == row.Id)
        {
            Editor = null;
        }

        _source.Edit(settings =>
        {
            settings.Items.RemoveAll(duty => duty.Id == row.Id);
            settings.Checks.Remove(row.Id);
            settings.Runs.Remove(row.Id);
        });
        ShowItems();
    }

    [RelayCommand]
    private void Save()
    {
        if (Editor?.Build() is not { } duty)
        {
            return;
        }

        _source.Edit(settings =>
        {
            var index = settings.Items.FindIndex(item => item.Id == duty.Id);
            if (index < 0)
            {
                settings.Items.Add(duty);
                return;
            }

            // An answer to another question is of no use.
            if (settings.Items[index].CheckFingerprint != duty.CheckFingerprint)
            {
                settings.Checks.Remove(duty.Id);
            }

            settings.Items[index] = duty;
        });
        Editor = null;
        ShowItems();
    }

    [RelayCommand]
    private void Cancel() => Editor = null;
}
