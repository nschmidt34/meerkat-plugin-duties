using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media.Imaging;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties.Tests;

/// <summary>
/// Pictures of the tab and the settings page with invented items. They are made only when the environment
/// variable DUTIES_SHOTS names a folder for them.
/// </summary>
public class Screenshots
{
    // The width of the page in the panel at its usual and at its narrowest size.
    private const double Usual = 592;
    private const double Narrow = 432;

    private static readonly string? Folder = Environment.GetEnvironmentVariable("DUTIES_SHOTS");

    private static async Task<(Setup Setup, DutiesWidget Widget)> StartAsync()
    {
        var setup = new Setup();
        var offsite = Setup.Backup("offsite", "Offsite copy of the documents");
        offsite.Check = new CommandSpec { Program = "offsite-last" };
        offsite.Run = new CommandSpec { Program = "/home/alex/bin/copy-documents", Arguments = ["--to", "backup-box"] };
        offsite.MaxAge = new(7, TimeUnit.Days);
        offsite.WarnAhead = new(2, TimeUnit.Days);
        var nas = Setup.Backup("nas", "Photos on the NAS", canRun: false);
        nas.Check = new CommandSpec { Program = "nas-last" };
        var server = Setup.Backup("server", "Nightly server backup", canRun: false);
        setup.Items(
            Setup.Deadline("token", "Deploy token", "2026-12-09"),
            Setup.Deadline("cert", "TLS certificate of the intranet", "2027-02-14"),
            server,
            offsite,
            nas);
        setup.Programs.Answers_(FakePrograms.Check, Setup.Start.AddHours(-7));
        setup.Programs.Answers_("offsite-last", Setup.Start.AddDays(-9));
        setup.Programs.Answers["nas-last"] = () => FakePrograms.Printed(string.Empty, 255, "ssh: connect to host nas: No route to host");
        return (setup, await setup.StartAsync());
    }

    private static Window Page(Control content, double width)
    {
        var page = new Border { Padding = new(16, 12), Child = content };
        page[!Border.BackgroundProperty] = new DynamicResourceExtension("Overlay.SurfaceSolid");
        var window = new Window { Content = page, Width = width + 32, SizeToContent = SizeToContent.Height };
        window.Show();
        Headless.Settle();
        return window;
    }

    private static Window Tab(DutiesWidget widget, double width = Usual) =>
        Page(new StackPanel { Spacing = 12, Children = { widget.HeaderView, widget.View } }, width);

    private static void Save(Window window, string name, bool close = true)
    {
        Headless.Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Headless.Settle();
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn.");
        frame.Save(Path.Combine(Folder!, name + ".png"), new PngBitmapEncoderOptions());
        if (close)
        {
            window.Close();
        }
    }

    private static Button First(Window window, string style) =>
        window.All<Button>().First(button => button.Classes.Contains(style) && button.IsEffectivelyVisible);

    [Fact]
    public Task Tab_Pictures() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        foreach (var (name, width) in new[] { ("01-items", Usual), ("02-items-narrow", Narrow) })
        {
            var (_, widget) = await StartAsync();
            Save(Tab(widget, width), name);
            await widget.StopAsync(CancellationToken.None);
        }

        var (setup, running) = await StartAsync();
        var window = Tab(running);
        window.Click(First(window, "run"));
        Save(window, "03-question", close: false);

        const string copy = "/home/alex/bin/copy-documents";
        setup.Programs.Answers[copy] = () => FakePrograms.Printed(
            "sending incremental file list\nreports/2026-11.pdf\nreports/2026-12.pdf", 23, "rsync error: some files could not be transferred (code 23)");
        window.Click(First(window, "confirm"));
        await Headless.Until(() => !running.Controller.IsRunning("offsite"), "the end of the run");
        Save(window, "04-run-failed");
        await running.StopAsync(CancellationToken.None);

        var empty = await new Setup().StartAsync();
        Save(Tab(empty), "05-empty");
        await empty.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Settings_Pictures() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        var (_, widget) = await StartAsync();
        var view = widget.SettingsPage.CreateView();
        view.VerticalAlignment = VerticalAlignment.Top;
        var window = Page(view, Usual);
        window.Click(window.All<Button>().Where(button => button.Classes.Contains("edit")).ElementAt(3));
        Save(window, "06-settings-check");

        view = widget.SettingsPage.CreateView();
        view.VerticalAlignment = VerticalAlignment.Top;
        window = Page(view, Usual);
        window.Click(First(window, "addDeadline"));
        window.Click(First(window, "save"));
        Save(window, "07-settings-deadline");
        await widget.StopAsync(CancellationToken.None);
    });
}
