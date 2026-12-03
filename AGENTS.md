# Notes for coding assistants

This project is a plugin for [Meerkat](https://github.com/dominique-boerner/meerkat) on Linux, built
against the branch
[pr/10-machine-menu-entries-v2](https://github.com/nschmidt34/meerkat/tree/pr/10-machine-menu-entries-v2)
of a fork (draft pull requests, not merged). Meerkat
loads the assembly from its plugins folder; every public class in it that implements `IOverlayWidget`
becomes a widget. The contracts come from the source tree of Meerkat named by `MeerkatSource`; read
its types instead of guessing them, and `docs/building-widgets.md` there for how they are meant to be
used. See [README.md](README.md) for building, behaviour and settings.

## Commands

- `dotnet test Meerkat.Plugins.Duties.slnx -c Release` runs the tests. They need no display; the programs in
  them are stand-ins, apart from a few tests of the runner with harmless programs such as `printf`, `seq` and `sh`.
- `dotnet build Meerkat.Plugins.Duties/Meerkat.Plugins.Duties.csproj -c Release -t:InstallPlugin` installs the
  plugin for the user. Do not run it, and do not end Meerkat, without being asked.

## Rules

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
  output to what the plugin alone needs, and keep it the same for the same sources: where Meerkat asks to
  approve plugins, users approve exactly these files. Never write into the folder of the plugin.
