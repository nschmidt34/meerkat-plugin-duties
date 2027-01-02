using Meerkat.Plugins.Duties.Programs;

namespace Meerkat.Plugins.Duties.Tests;

/// <summary>The real runner, with a harmless program that is the same on every system.</summary>
public class ProgramRunnerTests
{
    private static readonly TimeSpan Plenty = TimeSpan.FromSeconds(20);

    private static ProgramRequest Request(string program, params string[] arguments) =>
        new(new CommandSpec { Program = program, Arguments = [.. arguments] }, Plenty);

    private static ProgramRequest Tool(params string[] arguments) => Request(TestTool.Path, arguments);

    // With the time the plugin itself gives the output after a program ended: less cuts it off on a busy machine.
    private static Task<ProgramResult> RunAsync(ProgramRequest request, OutputLog? log = null, CancellationToken cancellationToken = default) =>
        new ProgramRunner().RunAsync(request, log, cancellationToken);

    [Fact]
    public async Task Arguments_ArriveAsTheyAre_WithoutAShell()
    {
        var result = await RunAsync(Tool("args", "a b", "$HOME", "%PATH%", "; echo no", "*", "say \"hi\""));

        Assert.True(result.Succeeded);
        Assert.Equal("[a b]\n[$HOME]\n[%PATH%]\n[; echo no]\n[*]\n[say \"hi\"]", result.Output);
    }

    [Fact]
    public async Task BothStreamsAndTheExitCode_AreReported()
    {
        var log = new OutputLog();

        var result = await RunAsync(Tool("streams"), log);

        Assert.Equal((ProgramEnd.Exited, 3, false), (result.End, result.ExitCode, result.Succeeded));
        Assert.Equal("out\nred\n2%", result.Output);
        Assert.Equal("err", result.Error);
        Assert.Equal(["2%", "err", "out", "red"], log.Text.Split('\n').Order());
    }

    [Fact]
    public async Task AProgramThatAsks_GetsNoAnswer()
    {
        var result = await RunAsync(Tool("ask"));

        Assert.Equal("got:", result.Output);
    }

    [Fact]
    public async Task NothingRuns_WhenThereIsNoSuchProgram()
    {
        Assert.Equal(ProgramEnd.NotStarted, (await RunAsync(Request("no-such-program-here"))).End);
        Assert.Equal(ProgramEnd.NotStarted, (await RunAsync(Request("bin/sh"))).End);
        Assert.Equal(ProgramEnd.NotStarted, (await RunAsync(Request(Path.Combine(AppContext.BaseDirectory, "no-such-program-here")))).End);
        Assert.Equal(ProgramEnd.NotStarted, (await RunAsync(Request(Path.Combine(AppContext.BaseDirectory, "Meerkat.Plugins.Duties.TestTool.dll")))).End);
    }

    [Fact]
    public void Names_AreLookedUpInThePathOnly()
    {
        var folder = Path.GetDirectoryName(TestTool.Path)!;
        var name = Path.GetFileName(TestTool.Path)[..^TestTool.Extension.Length];
        var home = Path.Combine(Path.GetTempPath(), "home-x");
        var search = string.Join(Path.PathSeparator, ".", "relative", folder);

        Assert.Equal(TestTool.Path, ProgramRunner.Find(name, search, home));
        Assert.Null(ProgramRunner.Find(name, ".", home));
        Assert.Null(ProgramRunner.Find(name, null, home));
        Assert.Equal(Path.Combine(home, "tool"), ProgramRunner.ExpandHome("~/tool", home));
        Assert.Equal(TestTool.Path, ProgramRunner.Find(Path.Combine(folder, name), ".", home));
    }

    // A script would be started by cmd.exe, which reads the arguments again: against "never through a shell".
    [Fact]
    public void OnWindows_AProgramHasToBeAnExecutable_NotAScript()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var folder = Directory.CreateTempSubdirectory("duties-script-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "script.cmd"), "@echo off\r\n");
            File.WriteAllText(Path.Combine(folder, "notes.txt"), "text");
            var tool = Path.Combine(folder, "tool.exe");
            File.WriteAllText(tool, "x");

            Assert.Null(ProgramRunner.Find("script", folder, folder));
            Assert.Null(ProgramRunner.Find(Path.Combine(folder, "script.cmd"), null, folder));
            Assert.Null(ProgramRunner.Find(Path.Combine(folder, "notes.txt"), null, folder));
            Assert.Equal(tool, ProgramRunner.Find("tool", folder, folder));
            Assert.Equal(tool, ProgramRunner.Find("~\\tool", null, folder));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task ATooLongRunIsStopped_AndSoIsACancelledOne()
    {
        var slow = Tool("sleep", "30") with { Timeout = TimeSpan.FromMilliseconds(1500) };
        Assert.Equal(ProgramEnd.TimedOut, (await RunAsync(slow)).End);

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        Assert.Equal(ProgramEnd.Cancelled, (await RunAsync(Tool("sleep", "30"), null, cancel.Token)).End);
    }

    [Fact]
    public async Task SomethingLeftBehindWithTheOutput_DoesNotHoldItUp()
    {
        var started = DateTime.UtcNow;

        // The output stays open, so the whole time to read it passes.
        var runner = new ProgramRunner { DrainTimeout = TimeSpan.FromSeconds(1) };
        var result = await runner.RunAsync(Tool("leave"), null, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(result.IsOutputIncomplete);
        Assert.Equal("done", result.Output);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task MuchOutput_IsCutAndSaidSo()
    {
        var log = new OutputLog();

        var result = await RunAsync(Tool("lines", "5000"), log);

        Assert.True(result.IsOutputIncomplete);
        Assert.True(log.IsTruncated);
        Assert.EndsWith("\n5000", result.Output);
    }

    [Fact]
    public async Task Environment_IsSetAndRemoved()
    {
        var request = Tool("env", "DUTIES_TEST", "DUTIES_REMOVED") with
        {
            Environment = new Dictionary<string, string?> { ["DUTIES_TEST"] = "yes", ["DUTIES_REMOVED"] = null },
        };
        System.Environment.SetEnvironmentVariable("DUTIES_REMOVED", "still there");
        try
        {
            Assert.Equal("yes-unset", (await RunAsync(request)).Output);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("DUTIES_REMOVED", null);
        }
    }
}
