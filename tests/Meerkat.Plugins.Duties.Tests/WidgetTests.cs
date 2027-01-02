using Meerkat.Abstractions;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Meerkat.Plugins.Duties.Tests;

/// <summary>What the widget reports and does, with programs that are stand-ins.</summary>
public class WidgetTests
{
    private static readonly DateTimeOffset Now = Setup.Start;

    [Fact]
    public Task Nothing_SetUpIsNothingToReport() => Headless.Run(async () =>
    {
        var setup = new Setup();

        var widget = await setup.StartAsync();

        Assert.Null(widget.Status);
        Assert.Empty(widget.Alerts);
        Assert.Empty(widget.Actions);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Severities_FollowWhatIsWrong() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now.AddHours(-3));
        setup.Items(Setup.Deadline("far", "Domain", "2027-06-01"), Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();
        Assert.Equal(new WidgetStatus("Duties", "2/2", WidgetSeverity.Ok), widget.Status);
        Assert.Empty(widget.Alerts);

        var changes = 0;
        widget.StatusChanged += (_, _) => changes++;
        setup.Store.EditFile(System.Text.Json.JsonSerializer.Serialize(new DutiesSettings
        {
            Items = [Setup.Deadline("near", "Token", "2026-12-10"), Setup.Backup("b", "Nightly backup")],
        }));
        await widget.Controller.CheckDueAsync();
        Assert.Equal(new WidgetStatus("Duties", "1 due", WidgetSeverity.Warning), widget.Status);
        var due = Assert.Single(widget.Alerts);
        Assert.Equal((WidgetSeverity.Warning, "Token is due soon", false, null), (due.Severity, due.Title, due.Prominent, due.Action));
        Assert.True(changes > 0);

        // A week later the token has ended and the backup has not run again.
        setup.Time.Advance(TimeSpan.FromDays(8));
        await widget.TickAsync();
        await widget.Controller.CheckDueAsync();
        Assert.Equal(new WidgetStatus("Duties", "2 overdue", WidgetSeverity.Error), widget.Status);
        Assert.Equal(["Nightly backup is overdue", "Token is overdue"], widget.Alerts.Select(alert => alert.Title).Order());
        Assert.All(widget.Alerts, alert => Assert.Equal(WidgetSeverity.Error, alert.Severity));
        Assert.Equal(new WidgetAlertAction("Run now", "run", "b"), widget.Alerts.Single(alert => alert.Title.StartsWith("Nightly")).Action);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AFailingCheck_IsItsOwnKindOfWarning() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now.AddHours(-3));
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();

        setup.Programs.Answers[FakePrograms.Check] = () => FakePrograms.Printed(string.Empty, 255, "unreachable");
        setup.Time.Advance(TimeSpan.FromHours(12));
        await widget.TickAsync();

        Assert.Equal(new WidgetStatus("Duties", "1 unchecked", WidgetSeverity.Warning), widget.Status);
        var alert = Assert.Single(widget.Alerts);
        Assert.Equal(("Nightly backup cannot be checked", WidgetSeverity.Warning, false), (alert.Title, alert.Severity, alert.Prominent));
        var since = alert.Since;

        // Still unreachable after the time would be up: still not "overdue", but with a card of its own.
        setup.Time.Advance(TimeSpan.FromHours(24));
        await widget.TickAsync();
        alert = Assert.Single(widget.Alerts);
        Assert.Equal(("Nightly backup cannot be checked", WidgetSeverity.Warning, true, since), (alert.Title, alert.Severity, alert.Prominent, alert.Since));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Checks_SurviveARestartWithoutRunningAgain() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now.AddHours(-3));
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();
        await widget.StopAsync(CancellationToken.None);

        setup.Time.Advance(TimeSpan.FromHours(2));
        var again = await setup.StartAsync();
        await again.TickAsync();

        Assert.Equal(1, setup.Programs.Count(FakePrograms.Check));
        Assert.Equal("1/1", again.Status!.Summary);
        await again.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task NothingIsStarted_WhileMeerkatIsHidden() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now);
        setup.Items(Setup.Backup("b", "Nightly backup"));
        setup.Overlay.Show(false);

        var widget = setup.Create();
        await widget.StartAsync(CancellationToken.None);
        await widget.TickAsync();
        Assert.Empty(setup.Programs.Started);

        setup.Overlay.Show(true);
        await Headless.Until(() => setup.Programs.Started.Count == 1, "the check");
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Run_LooksAgainAndReportsHowItReallyEnded() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now.AddHours(-40));
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();
        var run = widget.Actions.Single(action => action.Id == "run");
        var target = run.Targets!().Single().Targets.Single();
        Assert.Equal("copy-folder --from \"My Documents\"", run.Confirm!(target)!.Detail);

        // Ends with 0, but changes nothing: not a success.
        setup.Programs.Answers[FakePrograms.Copy] = () => FakePrograms.Printed("nothing to do");
        var result = await run.Run(target, CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Contains("the check is still not satisfied", result.Message);

        setup.Programs.Answers[FakePrograms.Copy] = () => FakePrograms.Printed(string.Empty, 12, "disk full");
        result = await run.Run(target, CancellationToken.None);
        Assert.Equal((false, "The program ended with exit code 12."), (result.Succeeded, result.Detail));
        Assert.Contains(widget.Alerts, alert => alert.Title == "Nightly backup: the last run failed");
        Assert.Contains("disk full", widget.Controller.OutputOf("b")!.Text);

        setup.Programs.Answers[FakePrograms.Copy] = () =>
        {
            setup.Programs.Answers_(FakePrograms.Check, Now);
            return FakePrograms.Printed("copied");
        };
        result = await run.Run(target, CancellationToken.None);
        Assert.Equal((true, "Nightly backup: the program ended with exit code 0."), (result.Succeeded, result.Message));
        Assert.Empty(widget.Alerts);
        Assert.Equal("1/1", widget.Status!.Summary);
        Assert.Equal(RunOutcome.Succeeded, setup.Store.Saved.Runs["b"].Outcome);
        await widget.StopAsync(CancellationToken.None);
    });

    [Theory]
    [InlineData(1, "within 1 minute and")]
    [InlineData(60, "within 60 minutes and")]
    public Task Run_ThatTakesTooLongSaysHowLongItHad(int minutes, string expected) => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now.AddHours(-3));
        setup.Programs.Answers[FakePrograms.Copy] = () => new ProgramResult(ProgramEnd.TimedOut, -1, string.Empty, string.Empty);
        var duty = Setup.Backup("b", "Nightly backup");
        duty.RunTimeoutMinutes = minutes;
        setup.Items(duty);
        var widget = await setup.StartAsync();

        await widget.Controller.RunAsync("b");

        Assert.Contains(expected, widget.Controller.RunOf("b")!.Detail);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Run_OnlyOnceAtATime_AndCancelIsNotAFailureToAlertAbout() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now);
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();
        setup.Programs.Pending[FakePrograms.Copy] = new TaskCompletionSource<ProgramResult>();

        var first = widget.Controller.RunAsync("b");
        Assert.False((await widget.Controller.RunAsync("b")).Succeeded);
        Assert.Equal("already running", widget.Actions.Single(action => action.Id == "run").Targets!()[0].Targets[0].Unavailable);
        widget.Controller.CancelRun("b");
        await first;

        Assert.Equal(1, setup.Programs.Count(FakePrograms.Copy));
        Assert.Equal(RunOutcome.Cancelled, setup.Store.Saved.Runs["b"].Outcome);
        Assert.Empty(widget.Alerts);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Run_CutShortByStoppingHasNoKnownOutcome() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now);
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();
        setup.Programs.Pending[FakePrograms.Copy] = new TaskCompletionSource<ProgramResult>();

        var run = widget.Controller.RunAsync("b");
        await widget.StopAsync(CancellationToken.None);
        Assert.False((await run).Succeeded);
        Assert.Equal(RunOutcome.Interrupted, setup.Store.Saved.Runs["b"].Outcome);

        // And so is one Meerkat never saw the end of.
        var settings = setup.Store.Saved;
        settings.Runs["b"] = new RunRecord { StartedAt = Now, Outcome = RunOutcome.Running };
        setup.Store.Save(DutiesWidget.WidgetId, settings);
        var again = await setup.StartAsync();

        Assert.Equal(RunOutcome.Interrupted, setup.Store.Saved.Runs["b"].Outcome);
        Assert.Equal("Nightly backup: outcome of the last run unknown", Assert.Single(again.Alerts).Title);
        again.Controller.Dismiss("b");
        Assert.Empty(again.Alerts);
        await again.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Run_SurvivesTheSettingsBeingReadAgain_AndEndsWithItsItem() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now);
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();
        setup.Programs.Pending[FakePrograms.Copy] = new TaskCompletionSource<ProgramResult>();

        var run = widget.Controller.RunAsync("b");
        setup.Store.EditFile(System.Text.Json.JsonSerializer.Serialize(setup.Store.Saved));
        setup.Programs.Pending[FakePrograms.Copy].SetResult(FakePrograms.Printed("copied"));
        await run;
        Assert.Equal(RunOutcome.Succeeded, setup.Store.Saved.Runs["b"].Outcome);

        setup.Programs.Pending[FakePrograms.Copy] = new TaskCompletionSource<ProgramResult>();
        run = widget.Controller.RunAsync("b");
        setup.Store.EditFile("{}");
        Assert.False((await run).Succeeded);
        Assert.Empty(setup.Store.Saved.Runs);
        await widget.StopAsync(CancellationToken.None);
    });

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public Task Run_LooksAgainAtEveryItemWithTheSameProgram_HoweverItEnded(int exitCode) => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Now);
        var other = Setup.Backup("c", "Another job");
        other.Run = new CommandSpec { Program = FakePrograms.Copy, Arguments = ["--from", "Elsewhere"] };
        setup.Items(Setup.Backup("a", "Copy"), Setup.Backup("b", "Offsite copy"), other);
        var widget = await setup.StartAsync();
        setup.Programs.Answers[FakePrograms.Copy] = () => FakePrograms.Printed("copied", exitCode);
        setup.Programs.Started.Clear();

        await widget.Controller.RunAsync("a");

        var looked = setup.Programs.Started
            .Where(request => request.Command.Program == FakePrograms.Check)
            .Select(request => request.Command.Arguments[0])
            .Order();
        Assert.Equal(["a", "b"], looked);
        Assert.Equal(1, setup.Programs.Count(FakePrograms.Copy));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AnAnswerForAChangedItem_IsDropped() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Pending[FakePrograms.Check] = new TaskCompletionSource<ProgramResult>();
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = setup.Create();
        await widget.StartAsync(CancellationToken.None);
        var check = widget.Controller.CheckAsync("b");

        var changed = setup.Store.Saved;
        changed.Items[0].Check!.Arguments = ["elsewhere"];
        setup.Store.EditFile(System.Text.Json.JsonSerializer.Serialize(changed));
        setup.Programs.Pending[FakePrograms.Check].SetResult(FakePrograms.Printed("1764738912"));
        await check;

        Assert.Empty(setup.Store.Saved.Checks);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Widget_IsCreatedFromWhatMeerkatOffers() => Headless.Run(async () =>
    {
        var setup = new Setup();
        var services = new ServiceCollection()
            .AddSingleton<IWidgetSettingsStore>(setup.Store)
            .AddSingleton<IOverlayState>(setup.Overlay)
            .AddSingleton<IOverlayCommands>(setup.Overlay)
            .AddSingleton<IOverlayWidget, DutiesWidget>()
            .BuildServiceProvider();

        var widget = services.GetRequiredService<IOverlayWidget>();

        Assert.Equal(("duties", "Backups & deadlines"), (widget.Id, widget.Title));
        await widget.StartAsync(CancellationToken.None);
        Assert.NotNull(widget.View);
        Assert.NotNull(widget.HeaderView);
        await widget.StopAsync(CancellationToken.None);
    });
}
