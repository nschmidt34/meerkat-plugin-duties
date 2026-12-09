using Avalonia.Controls;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;
using Meerkat.Plugins.Duties.Views;

namespace Meerkat.Plugins.Duties.Tests;

/// <summary>The tab and the settings page, driven with the mouse.</summary>
public class ViewTests
{
    private static Window Show(DutiesWidget widget) =>
        Headless.Show(new StackPanel { Children = { widget.HeaderView, widget.View } });

    private static Button Visible(Window window, string style) =>
        window.All<Button>().Single(button => button.Classes.Contains(style) && button.IsEffectivelyVisible);

    private static bool Has(Window window, string style) =>
        window.All<Button>().Any(button => button.Classes.Contains(style) && button.IsEffectivelyVisible);

    [Fact]
    public Task Run_AsksFirstAndShowsWhatTheProgramSaid() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Setup.Start.AddHours(-40));
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();
        var window = Show(widget);
        Assert.Contains("Last done 40 hours ago", window.Classed<TextBlock>("state").Text);

        window.Click(Visible(window, "run"));
        Assert.Equal("Run the program for Nightly backup?", window.Classed<TextBlock>("questionText").Text);
        Assert.Equal("copy-folder --from \"My Documents\"", window.Classed<TextBlock>("command").Text);
        Assert.Equal(0, setup.Programs.Count(FakePrograms.Copy));
        window.Click(Visible(window, "cancel"));
        Assert.False(window.Classed<Border>("question").IsEffectivelyVisible);

        setup.Programs.Pending[FakePrograms.Copy] = new TaskCompletionSource<ProgramResult>();
        window.Click(Visible(window, "run"));
        window.Click(Visible(window, "confirm"));
        Assert.Equal(1, setup.Programs.Count(FakePrograms.Copy));
        Assert.Equal("Running …", window.Classed<TextBlock>("runText").Text);
        Assert.False(Has(window, "run"));
        widget.ViewModel.ReadOutput();
        Headless.Settle();
        Assert.Equal("copy-folder started", window.Classed<OutputBox>("output").Text);

        window.Click(Visible(window, "stop"));
        await Headless.Until(() => !widget.Controller.IsRunning("b"), "the end of the run");
        Assert.StartsWith("Run cancelled 2026-12-03 12:00.", window.Classed<TextBlock>("runText").Text);
        window.Click(Visible(window, "dismiss"));
        Assert.False(window.Classed<TextBlock>("runText").IsEffectivelyVisible);
        Assert.False(window.Classed<OutputBox>("output").IsEffectivelyVisible);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AQuestion_IsTakenBackWhenTheProgramChanges() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Setup.Start);
        setup.Items(Setup.Backup("b", "Nightly backup"));
        var widget = await setup.StartAsync();
        var window = Show(widget);
        window.Click(Visible(window, "run"));

        var changed = setup.Store.Saved;
        changed.Items[0].Run!.Arguments = ["--delete"];
        setup.Store.EditFile(System.Text.Json.JsonSerializer.Serialize(changed));
        Headless.Settle();

        Assert.False(window.Classed<Border>("question").IsEffectivelyVisible);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Check_RunsTheCheckOnRequest_AndEmptyPointsToTheSettings() => Headless.Run(async () =>
    {
        var setup = new Setup();
        var empty = await setup.StartAsync();
        var window = Show(empty);
        window.Click(window.ButtonWith("Settings"));
        Assert.Equal(1, setup.Overlay.SettingsOpened);
        await empty.StopAsync(CancellationToken.None);
        window.Close();

        var item = Setup.Backup("b", "Nightly backup", canRun: false);
        item.IntervalHours = 0;
        setup.Items(item);
        setup.Programs.Answers_(FakePrograms.Check, Setup.Start.AddHours(-1));
        var widget = await setup.StartAsync();
        window = Show(widget);
        Assert.Empty(setup.Programs.Started);
        Assert.False(Has(window, "run"));

        window.Click(Visible(window, "check"));
        await Headless.Until(() => widget.Status is { Summary: "1/1" }, "the check");
        window.Click(Visible(window, "refresh"));
        Assert.Equal(2, setup.Programs.Started.Count);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task SettingsPage_AddsChangesAndRemoves() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Programs.Answers_(FakePrograms.Check, Setup.Start);
        var widget = await setup.StartAsync();
        var view = widget.SettingsPage.CreateView();
        var window = Headless.Show(view, 640, 1600);
        var page = (DutiesSettingsPageViewModel)view.DataContext!;

        window.Click(Visible(window, "addDeadline"));
        page.Editor!.Name = "TLS certificate";
        page.Editor.Date = "31.03.2027";
        window.Click(Visible(window, "save"));
        Assert.StartsWith("Enter the date as", window.Classed<TextBlock>("problem").Text);
        Assert.Empty(setup.Store.Saved.Items);

        window.Classed<TextBox>("date").Text = "2027-03-31";
        window.Click(Visible(window, "save"));
        Assert.Equal(("TLS certificate", "2027-03-31", 14), setup.Store.Saved.Items.Select(item => (item.Name, item.Date!, item.WarnDays)).Single());
        Assert.Null(page.Editor);

        window.Click(Visible(window, "addCheck"));
        page.Editor!.Name = "Nightly backup";
        page.Editor.SourceIndex = (int)CheckSource.Program;
        page.Editor.CheckProgram = "check-backup --all";
        window.Click(Visible(window, "save"));
        Assert.StartsWith("Enter only the program", page.Editor!.Problem);
        page.Editor.CheckProgram = FakePrograms.Check;
        page.Editor.CheckArguments = "--host\nmy host";
        page.Editor.MaxAge = "26";
        page.Editor.MaxAgeUnit = (int)TimeUnit.Hours;
        page.Editor.WarnAhead = "2";
        window.Click(Visible(window, "save"));
        Assert.StartsWith("The warning has to start", page.Editor!.Problem);
        page.Editor.WarnAheadUnit = (int)TimeUnit.Hours;
        window.Click(Visible(window, "save"));
        var backup = setup.Store.Saved.Items[1];
        Assert.Equal(["--host", "my host"], backup.Check!.Arguments);
        Assert.Equal((new Age(26, TimeUnit.Hours), new Age(2, TimeUnit.Hours), (int?)null), (backup.MaxAge, backup.WarnAhead, backup.IntervalHours));
        Assert.Null(backup.Run);

        // Saved, it is checked without further ado, and keeps its answer when only the name changes.
        await Headless.Until(() => setup.Store.Saved.Checks.ContainsKey(backup.Id), "the first check");
        window.Click(window.All<Button>().Last(button => button.Classes.Contains("edit")));
        page.Editor!.Name = "Backup of the server";
        window.Click(Visible(window, "save"));
        Assert.True(setup.Store.Saved.Checks.ContainsKey(backup.Id));
        Assert.Equal(1, setup.Programs.Count(FakePrograms.Check));

        window.Click(window.All<Button>().Last(button => button.Classes.Contains("remove")));
        Assert.Single(setup.Store.Saved.Items);
        Assert.Empty(setup.Store.Saved.Checks);
        await widget.StopAsync(CancellationToken.None);
    });

    // The settings look for a program with a blank where it will be started: "~/" is the home folder.
    [Fact]
    public async Task Editor_TakesAProgramBelowHomeWithABlankInItsPath()
    {
        // Linux takes the home folder from HOME; Windows asks the system, so there the program lies in a
        // folder of its own below the real home folder, which is removed again.
        var home = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : Directory.CreateTempSubdirectory("duties-home-").FullName;
        var tools = Path.Combine(home, OperatingSystem.IsWindows() ? "duties-test my tools" : "my tools");
        var before = Environment.GetEnvironmentVariable("HOME");
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                Environment.SetEnvironmentVariable("HOME", home);
            }

            // The stand-in program answers with the time of a backup, under the name of a file of the user.
            var file = TestTool.CopyTo(tools, "last backup")[..^TestTool.Extension.Length];
            var shownFolder = "~/" + Path.GetRelativePath(home, tools).Replace('\\', '/');
            var shown = shownFolder + "/last backup";

            foreach (var program in new[] { shown, file })
            {
                var editor = Editor(program, program);
                var duty = editor.Build();
                Assert.Null(editor.Problem);
                Assert.Equal((program, program), (duty!.Check!.Program, duty.Run!.Program));
                var result = await new ProgramRunner().RunAsync(
                    new ProgramRequest(duty.Check, TimeSpan.FromSeconds(30)), null, CancellationToken.None);
                Assert.Equal((true, "1764738912"), (result.Succeeded, result.Output.Trim()));
            }

            // Arguments typed into the program field, and a file that is not there.
            foreach (var program in new[] { shown + " --all", shownFolder + "/gone", file + " --all" })
            {
                foreach (var editor in new[] { Editor(program, string.Empty), Editor(FakePrograms.Check, program) })
                {
                    Assert.Null(editor.Build());
                    Assert.StartsWith("Enter only the program", editor.Problem);
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOME", before);
            // On Windows the home folder is the real one: only the folder of the test goes.
            Directory.Delete(OperatingSystem.IsWindows() ? tools : home, recursive: true);
        }

        static DutyEditorViewModel Editor(string check, string run) =>
            new(new Duty { Kind = DutyKind.Check }, isNew: true)
            {
                Name = "Backup",
                SourceIndex = (int)CheckSource.Program,
                CheckProgram = check,
                RunProgram = run,
            };
    }
}
