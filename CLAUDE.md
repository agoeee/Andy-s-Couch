# CLAUDE.md

Andy's Couch: a full-screen, controller-driven home screen for a Windows 11 mini PC. C#, .NET 8, WPF, no NuGet packages.

Read [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md) before changing code, above all "Lessons already learned". Also: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) and [docs/SETTINGS-FILE.md](docs/SETTINGS-FILE.md).

## Commands

```
dotnet run --project tests/AndysCouch.Tests     # tests for Core
dotnet build AndysCouch.sln                     # also compiles on Linux
dotnet run --project src/AndysCouch             # Windows only
```

## Where things are

- `src/AndysCouch.Core`: decisions, no Windows calls, tested
- `src/AndysCouch.Platform`: Windows APIs
- `src/AndysCouch`: the WPF app. `MainWindow.xaml.cs` is the center of everything

## Watch out for

- **Merging to `main` publishes a release that the mini PC offers to install.** Work on a branch.
- Keep `build-N` tags, the name `AndysCouch.exe` and the public repo, or updates stop working.
- New logic goes in Core with a test. Platform and window code cannot be tested automatically, so say what still has to be tried on a real PC.
- `TakeRemoteKey` runs while all of Windows waits. No slow work, no locks, no UI calls.
- Do not wait for other apps' windows on the UI thread.
- Never end an Edge process unless the window proves it belongs to the app. It may be the user's own browser.
- Old settings files must keep loading. Give new settings a default in `AppConfig`, and use the version numbers there for changes to existing ones.
- Keep it free of packages. The `.exe` is a single file and its size matters.
- Comments explain why, in plain words. Match that.
- Update the README when something the user sees changes.
