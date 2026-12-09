# Meerkat.Plugins.Duties

The widget "Backups & deadlines" (id `duties`) for [Meerkat](https://github.com/dominique-boerner/meerkat)
on Linux and Windows, loaded as a plugin.

It is a separate plugin: not part of Meerkat and not endorsed by the Meerkat project.

## What it does

It keeps an eye on two kinds of things:

- **Deadlines:** a name and a date, such as when an access token or a certificate ends. Only names and
  dates are stored, never a token, key or password.
- **Checks:** something that has to have been done recently, such as a backup. When it was last done is
  read from the time of a file or folder, from the newest entry in a folder, or from a program of yours that
  prints the time. Each has a maximum age.

Each item may have a **Run now** program, for instance one that makes the backup. It starts only after a
question that shows the whole command; what it prints is shown on the card while it runs, and how it ended
stays there until dismissed. A run can be stopped.

## What it can change

Read this before you set it up. The plugin changes nothing on its own, but it starts **your programs**, with
all your rights:

- **Check programs run by themselves**, without a question: as soon as an item with such a program is saved,
  and then on a schedule (not with an interval of `0`). Use programs that only look.
- **Run now programs run after you agreed** to the question that shows the command. They can do anything you
  can do, on this computer or elsewhere. After a run, checks are run again.
- A run is stopped, with what it started on this computer, when you press *Stop*, when its time limit passes,
  and when Meerkat quits or the widget is switched off. Part of the work may then have happened.
- It reads the times of the files and folders you name, and writes its settings (see
  [What is stored](#what-is-stored)).

Risks to keep in mind: a wrong program or argument does the wrong thing; and a reminder is only as good as
its check. Nothing is checked or reported while Meerkat does not run, and no check is started by itself while
it is hidden. Do not make this the only thing that tells you that a backup failed or a certificate ends.

## Requirements

- **Meerkat 2.0.0 or later** (widget contracts 2.x); an earlier Meerkat does not load this plugin. The downloads of
  Meerkat are for Windows; on Linux it is built from source, see [Install](#install).
- **Linux or Windows**, from one code base and one assembly. Where the systems differ (the separator of
  `PATH`, the folders of a path, the endings of programs) it asks the system at run time. The automated tests run on both; see [What is tested and what is not](#what-is-tested-and-what-is-not)
  for what was tried in Meerkat itself.
- The .NET 10 SDK.
- No other program for the plugin itself, on this computer or elsewhere. What your own check and Run now
  programs need (such as `ssh`, here and on the machines they reach) is up to you.
- The tests need no program of the computer: where they start one, it is the small stand-in
  `tests/Meerkat.Plugins.Duties.TestTool`, which is built with them.

## Build

The contracts of Meerkat come as packages from nuget.org, so this repository is all it takes:

```sh
git clone https://github.com/nschmidt34/meerkat-plugin-duties.git
cd meerkat-plugin-duties
dotnet test Meerkat.Plugins.Duties.slnx -c Release
```

To build against a source tree of Meerkat instead, give `-p:MeerkatSource=/full/path/to/meerkat`, or put a file
`Local.props` next to this README (kept out of git):

```xml
<Project>
  <PropertyGroup>
    <MeerkatSource>/full/path/to/meerkat</MeerkatSource>
  </PropertyGroup>
</Project>
```

## Install

Meerkat itself, if you do not run it yet (the SDK it asks for is 10.0.404 or later):

```sh
git clone --branch v2.0.0 https://github.com/dominique-boerner/meerkat.git
dotnet publish meerkat/src/Meerkat.App -c Release -o ~/meerkat-app
~/meerkat-app/Meerkat
```

Then quit Meerkat (its tray menu, or `~/meerkat-app/Meerkat quit`), install the plugin from the folder of this
repository, and start Meerkat again:

```sh
dotnet build Meerkat.Plugins.Duties/Meerkat.Plugins.Duties.csproj -c Release -t:InstallPlugin
```

This replaces the folder `~/.local/share/Meerkat/plugins/Meerkat.Plugins.Duties` (below `$XDG_DATA_HOME`
where that is set) on Linux, or `%LocalAppData%\Meerkat\plugins\Meerkat.Plugins.Duties` on Windows; another place
with `-p:PluginsDirectory=…`. To remove the plugin, quit Meerkat and delete
that folder.

**No approval step.** Meerkat loads whatever is in the plugins folder **without asking**.

A plugin runs inside Meerkat with all your rights, and the secret store does not separate plugins from each
other. Install only what you trust.

## What the status bar says

| State | Chip | Card or alert |
|---|---|---|
| Overdue deadline (also on its day) or check older than its maximum age | red, "n overdue" | error |
| Within the warning time | yellow, "n due" | warning |
| The check cannot run | yellow, "n unchecked" | warning; prominent once, by the last known answer, the time would be up |
| A "Run now" failed, timed out or was interrupted | yellow, "run failed" | warning, until dismissed or run again |
| All is well | green, "5/5" | none |

A check that cannot run (the program fails, the folder is gone, a machine does not answer) is never reported
as overdue: nobody knows whether it was done. A run you stopped yourself raises nothing. Alerts about items
with a program offer **Run now**, which asks the same question. The action search offers "Run now for a backup
or deadline" and "Check backups and deadlines now".

## When checks happen

- A program is run every **12 hours** unless you set another interval (at least 1 hour), a file or folder is
  looked at every hour. `0` means only when you ask.
- When a warning time or maximum age passes since the last answer, the check is repeated before anything is
  claimed (at the earliest 15 minutes after the last one, 5 for files). So a backup that ran last night is not
  reported as missing because the last look was yesterday.
- A failed check is not retried before its interval is over.
- The answers are kept, so restarting Meerkat runs nothing early. Opening the tab starts no check that is not
  due.
- Nothing is started by itself while Meerkat is hidden.
- **Check** and the refresh button run the programs right away.

The plugin never wakes a machine. Whether a program of yours does, or counts as activity that keeps a machine
from going to sleep, is up to that program: do not poll a machine that should sleep more often than it needs to
go to sleep; better let the backup leave a stamp file on this computer, or let the program answer from a note
of its own while the machine is off.

## Programs

Programs are started **without a shell**: one program, and the arguments one per line, each handed over as it
is. No quoting, no `~`, no variables, no pipes in arguments; put such things into a script of your own. The
program is a full path, a path starting with `~/` (on Windows `~\` too), or a name found in `PATH`. It starts in
your home folder with the environment of Meerkat and gets no input, so it cannot ask for a password (for
`ssh` use `-o BatchMode=yes`). A full path or one starting with `~/` may contain spaces: enter it without
quotes. The settings take it only if that file is there.

On Windows it has to be a program: `.exe` or `.com`, and the ending may be left out. A script such as `.cmd` or
`.bat` is not started, as `cmd.exe` would read its arguments once more, which is a shell; start it from a
program of your own, or name the program that runs it (such as `powershell.exe` with its arguments).

A **check program** prints on its last line when it was last done, and ends with exit code 0:

- seconds since 1970, such as `1798758000` (`stat -c %Y`, `date +%s`), or
- an ISO 8601 date, such as `2027-01-31T22:00:00+01:00`, `2027-01-31 22:00` or `2027-01-31` (local time without
  an offset).

Any other exit code, no readable time or more than two minutes mean "cannot be checked". Check programs get
`SSH_ASKPASS_REQUIRE=never` and `GIT_TERMINAL_PROMPT=0`, so that no password window appears by itself.

A **Run now program** succeeded if it ends with exit code 0; for a check, the check is then repeated, and if it
is still not satisfied, that is said instead of success. Checks of other items with the same Run now program and
arguments are repeated too, however the run ended: one program may do the work of several. It is stopped after
the time set (60 minutes unless changed). Quitting Meerkat or switching the widget off also stops it; the card
then says that the outcome is unknown. Stopping a local `ssh` does not necessarily stop what it started on the
other machine.

## What is stored

In the settings file of Meerkat under `WidgetSettings.duties`: the items (names, dates, paths, programs and
their arguments), the last answer of each check and the outcome of each last run. What programs printed is not
stored, except for the last line of an error of a failed check (up to 200 characters). **Do not put secrets into
arguments**; let your script read them from where you keep them.

## Pictures

With `DUTIES_SHOTS=/some/folder` set, `dotnet test` also draws the tab and the settings with made-up items
into that folder.

## What is tested and what is not

**Since the move to Meerkat 2.0.0** only this was done: the automated tests, against the packages of nuget.org
and against the source of Meerkat, and a trial on a virtual X server (Xvfb with openbox, not a real desktop):
the plugin, packed as a release packs it, was loaded by Meerkat built from the tag `v2.0.0` with an empty home
folder, was listed as active on the *Plugins* page and showed its tab. Nothing was set up there: no real
machine, printer or program was reached. On Windows the plugin, built from this source and put into the plugins folder, was loaded by Meerkat 2.7.0 built from its tag, was listed as active and showed its tab. Nothing was set up there: no real machine, printer or program was reached. Besides that, only the
automated tests were run there. **Any real use
described below was before the move**, with a build against the draft pull requests that led to Meerkat's Linux
app.

**Automated tests** run without a display. In the widget tests the programs, the clock and the settings store
are stand-ins; the file and folder checks look at temporary files, and the tests of the program runner start one small
program of their own (`tests/Meerkat.Plugins.Duties.TestTool`), which is the same on Linux and Windows.

**In real use**, on one computer with KDE Plasma on Wayland, with a private build of that draft with further
changes: "Run now" of a backup program worked, and the item was checked again afterwards.

**Nothing else has been verified on real data**, among it deadlines and their warnings, the scheduled checks,
file and folder checks, failed, stopped or timed-out runs, and alerts.

## No warranty

This is provided as it is, without warranty of any kind; you use it at your own risk. See [LICENSE](LICENSE).

## License

MIT, see [LICENSE](LICENSE). Small parts are derived from Meerkat, see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
