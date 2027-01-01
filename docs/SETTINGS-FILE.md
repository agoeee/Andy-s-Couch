# The settings file

`%AppData%\AndysCouch\config.json`. Close the couch before editing. It writes the file again every time it starts and whenever a setting changes, so comments in it are lost.

If the file cannot be read, it is copied to `config.json.bak` and replaced with the defaults. Anything missing is filled in from the defaults.

## Top level

| Setting | Default | What it does |
| --- | --- | --- |
| `romFolder` | empty | One folder with the games for every console |
| `showAllApps` | `true` | Show the All apps row |
| `launchAtLogin` | `false` | Start with Windows. Windows' own setting wins |
| `autoHideTaskbar` | `false` | Windows' own setting wins here too |
| `fullScreenStoreApps` | `true` | Open every app full screen, not only Store apps |
| `muteHiddenApps` | `true` | Silence apps that are not in front |
| `arrowsInApps` | `true` | The remote's highlight inside apps |
| `fillScreenWithVideo` | `true` | Hide the scroll bar while a video plays |
| `checkForUpdatesOnStart` | `true` | Look for a new version when the couch starts |
| `updateRepo` | `agoeee/Andy-s-Couch` | Where new versions come from |
| `pinnedApps`, `emulators`, `systems` | see below | |
| `pinnedAppsVersion`, `gamesVersion` | | Used for upgrading older files. Leave them alone |

## `pinnedApps`

| Setting | What it does |
| --- | --- |
| `name` | Shown on the tile |
| `match` | Start menu names to look for, best first |
| `exclude` | Skip apps with any of these in their name |
| `url` | Website to open in its own Edge window when no app matches |
| `color` | Tile color, like `#E50914` |

Removing a default pin is remembered. Removing all of them brings the defaults back.

## `emulators`

| Setting | What it does |
| --- | --- |
| `id` | The name that `systems` refers to |
| `name` | Shown on the tile |
| `exePath` | Full path to the program |
| `arguments` | `{rom}` becomes the game, `{core}` the RetroArch core |

## `systems`

| Setting | What it does |
| --- | --- |
| `id` | Must be different for each. `ps2` and `xbox` have a special meaning: their discs are recognised by what is inside |
| `name` | Title of the row |
| `emulator` | `id` of the emulator |
| `core` | For RetroArch, such as `snes9x` |
| `romFolder` | Optional folder just for this console |
| `extensions` | File types, like `[".iso", ".rvz"]` |
| `libretroRepo` | Which libretro thumbnail collection has the covers |
| `artAspect` | Cover width divided by height: 0.71 is a DVD case, 1 is square |
| `color` | Row color |

The README has a full example for PlayStation 2.

## Other files in the same folder

| File | What it is |
| --- | --- |
| `art` | Downloaded covers. Safe to delete; they can be downloaded again |
| `error.log`, `error.log.old` | Problems. A new file starts at 1 MB |
