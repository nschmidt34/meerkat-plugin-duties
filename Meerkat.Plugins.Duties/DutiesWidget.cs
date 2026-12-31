using Avalonia.Controls;
using Avalonia.Threading;
using Meerkat.Abstractions;
using Meerkat.Plugins.Duties.Checking;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;
using Meerkat.Plugins.Duties.ViewModels;
using Meerkat.Plugins.Duties.Views;

namespace Meerkat.Plugins.Duties;

/// <summary>What the widget reaches outside of Meerkat with; tests put their own in its place.</summary>
internal sealed record DutiesEnvironment(IProgramRunner Programs, TimeProvider TimeProvider)
{
    public static DutiesEnvironment OfThisComputer() => new(new ProgramRunner(), TimeProvider.System);
}

/// <summary>
/// Backups and deadlines: dates that must not be missed and things that must have been done recently,
/// each with a program to catch up, if the user set one.
/// </summary>
public sealed class DutiesWidget : IOverlayWidget
{
    public const string WidgetId = "duties";

    private readonly DutiesSettingsSource _source;
    private readonly DutiesController _controller;
    private readonly IOverlayState _overlayState;
    private readonly DutiesViewModel _viewModel;
    private readonly DutiesSettingsPage _settingsPage;
    private DispatcherTimer? _timer;
    private bool _isRunning;
    private DutiesView? _view;
    private DutiesHeaderView? _headerView;

    /// <summary>Meerkat creates the widget of a plugin with the services it offers; the rest is built here.</summary>
    public DutiesWidget(IWidgetSettingsStore settingsStore, IOverlayState overlayState, IOverlayCommands overlayCommands)
        : this(settingsStore, overlayState, overlayCommands, DutiesEnvironment.OfThisComputer())
    {
    }

    internal DutiesWidget(
        IWidgetSettingsStore settingsStore,
        IOverlayState overlayState,
        IOverlayCommands overlayCommands,
        DutiesEnvironment environment)
    {
        _overlayState = overlayState;
        _source = new DutiesSettingsSource(settingsStore);
        _controller = new DutiesController(
            _source, new DutyChecker(environment.Programs, environment.TimeProvider), environment.Programs, environment.TimeProvider);
        _viewModel = new DutiesViewModel(_controller, overlayCommands, environment.TimeProvider);
        _settingsPage = new DutiesSettingsPage(_source);
        _controller.Changed += (_, _) => Publish();
        _source.Changed += (_, _) =>
        {
            _controller.CancelRemoved();
            Publish();
            _ = CheckDueAsync();
        };
    }

    public event EventHandler? StatusChanged;

    public string Id => WidgetId;

    public string Title => "Backups & deadlines";

    public string Icon => "";

    public Control View => _view ??= new DutiesView { DataContext = _viewModel };

    public Control HeaderView => _headerView ??= new DutiesHeaderView { DataContext = _viewModel };

#pragma warning disable CS0618 // Meerkat still shows such a page; moving to IOverlayWidget.Settings is open.
    public IWidgetSettingsPage SettingsPage => _settingsPage;
#pragma warning restore CS0618

    public WidgetStatus? Status { get; private set; }

    public IReadOnlyList<WidgetAlert> Alerts { get; private set; } = [];

    public IReadOnlyList<WidgetAction> Actions
    {
        get
        {
            if (!_isRunning || _controller.Items.Count == 0)
            {
                return [];
            }

            var actions = new List<WidgetAction>
            {
                new()
                {
                    Id = "check",
                    Title = "Check backups and deadlines now",
                    Run = async (_, _) =>
                    {
                        await _controller.CheckAllAsync();
                        return WidgetActionResult.Success(Status is { } status ? $"Backups and deadlines: {status.Summary}" : "Checked.");
                    },
                },
            };
            if (_controller.Items.Any(duty => duty.CanRun))
            {
                actions.Add(new WidgetAction
                {
                    Id = DutiesReport.RunActionId,
                    Title = "Run now for a backup or deadline",
                    TargetPrompt = "Choose an item …",
                    Targets = () =>
                    [
                        new WidgetActionTargetGroup("Items",
                        [
                            .. _controller.Items.Where(duty => duty.CanRun).Select(duty => new WidgetActionTarget(
                                duty.Id,
                                duty.Name,
                                Unavailable: _controller.IsRunning(duty.Id) ? "already running" : null)),
                        ]),
                    ],
                    Confirm = target => _controller.Items.FirstOrDefault(duty => duty.Id == target?.Id) is { CanRun: true } duty
                        ? new WidgetActionConfirmation($"Run the program for {duty.Name}?", duty.Run!.Text, "Run")
                        : null,

                    // Not cancelled with the search: what was started is followed to its end; the tab can stop it.
                    Run = (target, _) => _controller.RunAsync(target?.Id ?? string.Empty),
                });
            }

            return actions;
        }
    }

    internal DutiesViewModel ViewModel => _viewModel;

    internal DutiesController Controller => _controller;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _isRunning = true;
        _controller.Start();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += OnTick;
        _timer.Start();
        _overlayState.Changed += OnOverlayChanged;
        Publish();
        _ = CheckDueAsync();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _isRunning = false;
        _timer?.Stop();
        _timer = null;
        _overlayState.Changed -= OnOverlayChanged;
        await _controller.StopAsync();
        _viewModel.Stop();
    }

    /// <summary>What the timer does every minute: days pass, and some checks are due.</summary>
    internal Task TickAsync()
    {
        Publish();
        return CheckDueAsync();
    }

    private void OnTick(object? sender, EventArgs e) => _ = TickAsync();

    private void OnOverlayChanged(object? sender, EventArgs e)
    {
        if (_overlayState.IsVisible)
        {
            _ = TickAsync();
        }
    }

    // Nothing is started while the user has hidden Meerkat.
    private Task CheckDueAsync() => _isRunning && _overlayState.IsVisible ? _controller.CheckDueAsync() : Task.CompletedTask;

    private void Publish()
    {
        _viewModel.Update();
        var (status, alerts) = DutiesReport.Of(_controller);
        if (status == Status && alerts.SequenceEqual(Alerts))
        {
            return;
        }

        Status = status;
        Alerts = alerts;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
