# Notes for coding assistants

This project is a plugin for [Meerkat](https://github.com/dominique-boerner/meerkat) 2.x on Linux and Windows,
from one code base. The automated tests run on both; Meerkat 2.7.0 on Windows has loaded it and shown its tab, nothing more was run there: claim no more
for Windows than that. Meerkat loads the assembly from its plugins
folder; every public class in it that implements `IOverlayWidget` becomes a widget. The contracts come as
the packages `DominiqueBoerner.Meerkat.*` from nuget.org, or from the source tree named by `MeerkatSource`;
read their types instead of guessing them, and `docs/building-widgets.md` of Meerkat for how they are meant
to be used. See [README.md](README.md) for building and installing.
`Meerkat.Plugins.Duties/Meerkat.Plugins.Duties.xml` is what the plugin says about itself and its entry in
the registry of Meerkat: keep it true. `Version` in the project is what a release tag `v…` has to name, see
`.github/workflows/release.yml`.

## Commands

- `dotnet test Meerkat.Plugins.Duties.slnx -c Release` runs the tests. They need no display; the programs in
  them are stand-ins, and where the real runner is tested it starts `tests/Meerkat.Plugins.Duties.TestTool`,
  one small program that is the same on both systems (no `sh`, `printf`, `seq` or `sleep`).
- `dotnet build Meerkat.Plugins.Duties/Meerkat.Plugins.Duties.csproj -c Release -t:InstallPlugin` installs the
  plugin for the user. Do not run it, and do not end Meerkat, without being asked.

## Rules

- **One code base for Linux and Windows.** No `#if`; where the systems differ, ask `OperatingSystem.IsWindows()`
  at run time. Keep tests free of what only one system has.
- On Windows a program is an `.exe` or `.com` (the ending may be left out), never a `.cmd` or `.bat`: `cmd.exe`
  would read the arguments once more, which is a shell.
- Never run a configured check or "Run now" program of a real setup while developing.
- Store names and dates only, never a token, key or password, and never what a program printed on a run.
- Start programs without a shell, every argument as one argument.
- "Run now" keeps its question, wherever it is offered.
- A check that cannot run is not "overdue".
- Programs are polled rarely; opening the tab or restarting Meerkat starts none.
- Nothing about anybody's own setup (host names, paths, domains) belongs in this repository.
- Do not change the id of the widget (`duties`) or the meaning of its settings.
- Meerkat creates the widget with the services of its shell: keep one public constructor that asks for
  those only.
- Meerkat brings the contracts, Avalonia and the toolkit; they are built against, not copied. Keep the
  output to what the plugin alone needs, and keep it the same for the same sources. Never write into the folder
  of the plugin.
