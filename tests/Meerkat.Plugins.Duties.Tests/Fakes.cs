using System.Text.Json;
using Meerkat.Abstractions;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties.Tests;

internal sealed class FakeOverlay : IOverlayState, IOverlayCommands
{
    public bool IsVisible { get; private set; } = true;

    public bool IsPanelOpen => true;

    public string PanelHotkeyText => "Ctrl+Alt+M";

    public int SettingsOpened { get; private set; }

    public event EventHandler? Changed;

    public void Show(bool isVisible)
    {
        IsVisible = isVisible;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void OpenSettings() => SettingsOpened++;

    public void OpenUrl(Uri url)
    {
    }
}

/// <summary>Keeps settings as text, as Meerkat does, so that only what survives that comes back.</summary>
internal sealed class FakeStore : IWidgetSettingsStore
{
    private readonly Dictionary<string, string> _settings = [];

    public event EventHandler? Reloaded;

    public T Load<T>(string widgetId)
        where T : class, new() => _settings.TryGetValue(widgetId, out var json) ? JsonSerializer.Deserialize<T>(json)! : new T();

    public void Save<T>(string widgetId, T settings)
        where T : class => _settings[widgetId] = JsonSerializer.Serialize(settings);

    public DutiesSettings Saved => Load<DutiesSettings>(DutiesWidget.WidgetId);

    public void EditFile(string json)
    {
        _settings[DutiesWidget.WidgetId] = json;
        Reloaded?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class FakeTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan span) => Now += span;
}

/// <summary>Stands in for every program. Nothing is ever started: what would be is written down.</summary>
internal sealed class FakePrograms : IProgramRunner
{
    public const string Check = "check-backup";
    public const string Copy = "copy-folder";

    public List<ProgramRequest> Started { get; } = [];

    /// <summary>What a program answers, by its name.</summary>
    public Dictionary<string, Func<ProgramResult>> Answers { get; } = [];

    /// <summary>A program named here runs until its answer is set, or it is cancelled.</summary>
    public Dictionary<string, TaskCompletionSource<ProgramResult>> Pending { get; } = [];

    public int Count(string program) => Started.Count(request => request.Command.Program == program);

    public static ProgramResult Printed(string output, int exitCode = 0, string error = "") =>
        new(ProgramEnd.Exited, exitCode, output, error);

    public void Answers_(string program, DateTimeOffset done) =>
        Answers[program] = () => Printed(done.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));

    public async Task<ProgramResult> RunAsync(ProgramRequest request, OutputLog? log, CancellationToken cancellationToken)
    {
        Started.Add(request);
        var name = request.Command.Program;
        if (Pending.TryGetValue(name, out var pending))
        {
            log?.Add($"{name} started");
            try
            {
                return await pending.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return new ProgramResult(ProgramEnd.Cancelled, -1, string.Empty, string.Empty);
            }
        }

        var result = Answers.TryGetValue(name, out var answer)
            ? answer()
            : new ProgramResult(ProgramEnd.NotStarted, -1, string.Empty, string.Empty, $"There is no program \"{name}\" that can be run.");
        foreach (var line in (result.Output + "\n" + result.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            log?.Add(line);
        }

        return result;
    }
}

internal sealed class Setup
{
    public static readonly DateTimeOffset Start = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    public FakeOverlay Overlay { get; } = new();

    public FakeStore Store { get; } = new();

    public FakeTime Time { get; } = new(Start);

    public FakePrograms Programs { get; } = new();

    public static Duty Deadline(string id, string name, string date, int warnDays = 14) =>
        new() { Id = id, Name = name, Kind = DutyKind.Deadline, Date = date, WarnDays = warnDays };

    public static Duty Backup(string id, string name, bool canRun = true) => new()
    {
        Id = id,
        Name = name,
        Kind = DutyKind.Check,
        Source = CheckSource.Program,
        Check = new CommandSpec { Program = FakePrograms.Check, Arguments = [id] },
        MaxAge = new(26, TimeUnit.Hours),
        WarnAhead = new(1, TimeUnit.Hours),
        Run = canRun ? new CommandSpec { Program = FakePrograms.Copy, Arguments = ["--from", "My Documents"] } : null,
    };

    public void Items(params Duty[] items)
    {
        var settings = Store.Saved;
        settings.Items = [.. items];
        Store.Save(DutiesWidget.WidgetId, settings);
    }

    public DutiesWidget Create() => new(Store, Overlay, Overlay, new DutiesEnvironment(Programs, Time));

    public async Task<DutiesWidget> StartAsync()
    {
        var widget = Create();
        await widget.StartAsync(CancellationToken.None);
        await widget.Controller.CheckDueAsync();
        return widget;
    }
}
