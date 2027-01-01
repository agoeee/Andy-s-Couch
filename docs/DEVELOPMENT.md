# Building and releasing Andy's Couch

Building and running is in the [README](../README.md#build-and-run). Everything here assumes the .NET 8 SDK.

## Test

```
dotnet run --project tests\AndysCouch.Tests
```

The tests are one plain program, `tests/AndysCouch.Tests/Program.cs`, without a test framework. Each check is a line such as:

```csharp
Eq("Mario Kart Wii", TitleCleaner.Display("Mario Kart Wii"), "plain");
```

It prints `FAIL` lines and a total. Only Core is tested. Anything involving windows, controllers or sound has to be tried on a real Windows PC, best on the mini PC itself with a TV attached.

Run the tests on Windows. On Linux most pass, but a few fail because they use Windows paths and file locking (on 2027-01-01: 263 passed, 4 failed). GitHub runs them on Windows, where they all pass.

## Releases are automatic

**Every push to `main` becomes a release, and the mini PC is offered it.** `.github/workflows/build.yml`:

1. Runs the tests.
2. Builds a single `AndysCouch.exe` with version `1.0.<run number>`.
3. Publishes it as release `build-<run number>`.

Branches and pull requests are built and tested too, but not released. Their `.exe` can be downloaded from the run's page under Actions. So:

- Work on a branch, try that `.exe` on the mini PC, and merge only when it works.
- Even a change to the documentation makes a new release when merged. To avoid that, put `[skip ci]` in the merge commit's message.
- To undo a bad release, revert the commit on `main`. The couch only moves to higher build numbers, so deleting a release does not bring back the older one on a PC that already updated.

## How an update gets installed

`Updater.cs` asks GitHub for the newest release and compares its number with its own. It downloads the new `.exe` next to the running one, checks it against the SHA-256 that GitHub lists, renames the running file to `AndysCouch.exe.old`, puts the new one in its place and restarts. The old file is deleted at the next start. If anything goes wrong, the original is put back.

This depends on three things, so do not change them lightly: the tag format `build-N`, the file name `AndysCouch.exe`, and the repo being public.

A copy you build yourself has version 1.0.0, so it sees every release as newer.

## Branches

As of 2027-01-01 every branch except one is already part of `main` and can be deleted. `probe/plex-layout` holds temporary test tools for looking at how Plex describes its buttons. It was never meant to be merged.
