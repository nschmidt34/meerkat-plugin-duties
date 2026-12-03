using Meerkat.Plugins.Duties.Checking;
using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties.Tests;

/// <summary>The checker against files of its own and stand-ins for programs.</summary>
public sealed class CheckerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("duties-").FullName;
    private readonly FakePrograms _programs = new();
    private readonly FakeTime _time = new(Setup.Start);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Task<CheckResult> CheckAsync(Duty duty) => new DutyChecker(_programs, _time).CheckAsync(duty, CancellationToken.None);

    private string File_(string name, int hoursAgo)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, Setup.Start.UtcDateTime.AddHours(-hoursAgo));
        return path;
    }

    private static Duty Looks(CheckSource source, string path) => new() { Kind = DutyKind.Check, Source = source, Path = path };

    [Fact]
    public async Task FileTime_IsTheTimeItWasChanged()
    {
        var result = await CheckAsync(Looks(CheckSource.FileTime, File_("stamp", 5)));

        Assert.Equal(new CheckResult(Setup.Start.AddHours(-5), null), result);
    }

    [Fact]
    public async Task FileTime_FollowsALink()
    {
        var link = Path.Combine(_folder, "latest");
        File.CreateSymbolicLink(link, File_("snapshot", 30));

        Assert.Equal(Setup.Start.AddHours(-30), (await CheckAsync(Looks(CheckSource.FileTime, link))).Done);
    }

    [Fact]
    public async Task NewestInFolder_TakesTheYoungestEntry()
    {
        File_("old", 100);
        File_("new", 2);

        Assert.Equal(Setup.Start.AddHours(-2), (await CheckAsync(Looks(CheckSource.NewestInFolder, _folder))).Done);
    }

    [Fact]
    public async Task WhatIsNotThere_CannotBeChecked()
    {
        Assert.StartsWith("There is nothing at", (await CheckAsync(Looks(CheckSource.FileTime, Path.Combine(_folder, "gone")))).Problem);
        Assert.EndsWith("is empty.", (await CheckAsync(Looks(CheckSource.NewestInFolder, _folder))).Problem);
        Assert.EndsWith("is not a folder.", (await CheckAsync(Looks(CheckSource.NewestInFolder, File_("file", 1)))).Problem);
        Assert.Contains("full one", (await CheckAsync(Looks(CheckSource.FileTime, "relative/path"))).Problem);
        Assert.Equal("No file or folder is set.", (await CheckAsync(Looks(CheckSource.FileTime, " "))).Problem);
        Assert.Contains("future", (await CheckAsync(Looks(CheckSource.FileTime, File_("ahead", -48)))).Problem);
    }

    [Fact]
    public async Task Program_ItsAnswerCountsOnlyWithExitCodeZero()
    {
        var duty = Setup.Backup("b", "Backup");
        _programs.Answers[FakePrograms.Check] = () => FakePrograms.Printed("2026-12-03T05:15:00Z");
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 5, 15, 0, TimeSpan.Zero), (await CheckAsync(duty)).Done);

        _programs.Answers[FakePrograms.Check] = () => FakePrograms.Printed("2026-12-03T05:15:00Z", 255, "ssh: no route to host\n");
        Assert.Equal("The check program ended with exit code 255. ssh: no route to host", (await CheckAsync(duty)).Problem);

        _programs.Answers[FakePrograms.Check] = () => FakePrograms.Printed("all fine");
        Assert.Equal("The check program printed no time that can be read.", (await CheckAsync(duty)).Problem);

        _programs.Answers[FakePrograms.Check] = () => new ProgramResult(ProgramEnd.TimedOut, -1, string.Empty, string.Empty);
        Assert.Contains("did not finish", (await CheckAsync(duty)).Problem);

        _programs.Answers.Clear();
        Assert.Contains("There is no program", (await CheckAsync(duty)).Problem);

        // Nobody is there to answer a question while it runs by itself.
        Assert.Equal("never", _programs.Started[0].Environment["SSH_ASKPASS_REQUIRE"]);
    }
}
