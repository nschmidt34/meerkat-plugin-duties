using Meerkat.Plugins.Duties.Programs;
using Meerkat.Plugins.Duties.Settings;

namespace Meerkat.Plugins.Duties.Checking;

/// <summary>Either when it was last done, or why that could not be found out.</summary>
public sealed record CheckResult(DateTimeOffset? Done, string? Problem)
{
    public static CheckResult At(DateTimeOffset done) => new(done, null);

    public static CheckResult Failed(string problem) => new(null, problem);
}

public interface IDutyChecker
{
    /// <summary>Looks once. Throws only when cancelled.</summary>
    Task<CheckResult> CheckAsync(Duty duty, CancellationToken cancellationToken);
}

public sealed class DutyChecker(IProgramRunner programs, TimeProvider timeProvider) : IDutyChecker
{
    // A time this far ahead means a wrong clock or a wrong file, not something done just now.
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromHours(1);

    internal TimeSpan ProgramTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>A folder on a share that is gone may never answer.</summary>
    internal TimeSpan FileTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public async Task<CheckResult> CheckAsync(Duty duty, CancellationToken cancellationToken)
    {
        var result = duty.Source == CheckSource.Program
            ? await RunAsync(duty, cancellationToken)
            : await LookAsync(duty, cancellationToken);
        return result.Done > timeProvider.GetUtcNow() + FutureTolerance
            ? CheckResult.Failed($"The time found lies in the future ({result.Done:yyyy-MM-dd HH:mm}).")
            : result;
    }

    private async Task<CheckResult> RunAsync(Duty duty, CancellationToken cancellationToken)
    {
        if (duty.Check is not { IsSet: true } command)
        {
            return CheckResult.Failed("No check program is set.");
        }

        // Nobody sits there to answer a question when a check runs by itself.
        var request = new ProgramRequest(command, ProgramTimeout)
        {
            Environment = new Dictionary<string, string?> { ["SSH_ASKPASS_REQUIRE"] = "never", ["GIT_TERMINAL_PROMPT"] = "0" },
        };
        var result = await programs.RunAsync(request, null, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result.End switch
        {
            ProgramEnd.NotStarted => CheckResult.Failed(result.Problem ?? "The check program could not be started."),
            ProgramEnd.TimedOut => CheckResult.Failed($"The check program did not finish within {ProgramTimeout.TotalSeconds:0} seconds."),
            ProgramEnd.Cancelled => CheckResult.Failed("The check was cancelled."),
            _ when result.ExitCode != 0 => CheckResult.Failed($"The check program ended with exit code {result.ExitCode}.{LastLine(result.Error)}"),
            _ when Timestamps.TryParse(result.Output, timeProvider.LocalTimeZone, out var done) => CheckResult.At(done),
            _ => CheckResult.Failed("The check program printed no time that can be read."),
        };
    }

    private static string LastLine(string text)
    {
        var line = text.Split('\n').Select(part => part.Trim()).LastOrDefault(part => part.Length > 0);
        return line is null ? string.Empty : " " + (line.Length > 200 ? line[..200] + " …" : line);
    }

    private async Task<CheckResult> LookAsync(Duty duty, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(duty.Path))
        {
            return CheckResult.Failed("No file or folder is set.");
        }

        var path = ProgramRunner.ExpandHome(duty.Path.Trim(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (!System.IO.Path.IsPathRooted(path))
        {
            return CheckResult.Failed("The path has to be a full one, or start with \"~/\".");
        }

        try
        {
            return await Task.Run(() => Look(path, duty.Source), CancellationToken.None).WaitAsync(FileTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            return CheckResult.Failed($"{path} did not answer.");
        }
    }

    private static CheckResult Look(string path, CheckSource source)
    {
        try
        {
            FileSystemInfo entry = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);

            // A link stands for what it points to.
            if (entry.LinkTarget is not null)
            {
                entry = entry.ResolveLinkTarget(returnFinalTarget: true) ?? entry;
                entry.Refresh();
            }

            if (!entry.Exists)
            {
                return CheckResult.Failed($"There is nothing at {path}.");
            }

            if (source == CheckSource.FileTime)
            {
                return CheckResult.At(new DateTimeOffset(entry.LastWriteTimeUtc, TimeSpan.Zero));
            }

            if (entry is not DirectoryInfo folder)
            {
                return CheckResult.Failed($"{path} is not a folder.");
            }

            var newest = folder.EnumerateFileSystemInfos().Select(child => (DateTime?)child.LastWriteTimeUtc).Max();
            return newest is { } time
                ? CheckResult.At(new DateTimeOffset(time, TimeSpan.Zero))
                : CheckResult.Failed($"{path} is empty.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return CheckResult.Failed($"{path} cannot be read: {exception.Message}");
        }
    }
}
