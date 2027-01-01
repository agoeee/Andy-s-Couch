# Andy's Couch

A full-screen home screen for a Windows 11 mini PC, in the style of Android TV. Use it with a controller from the couch. It opens the real Windows apps for Netflix, Disney+, Prime Video, Plex and Apple Music, opens YouTube and Fubo in their own windows, and starts GameCube, Wii, Dreamcast, NES, SNES, Nintendo 64, Game Boy, Genesis, Master System and Game Gear games in Dolphin, Redream and RetroArch.

![Home screen with Netflix selected](docs/home-apps.png)

| Games | Settings |
|---|---|
| ![Home screen with a GameCube game selected](docs/home-games.png) | ![Settings screen](docs/settings.png) |

*These are design mockups. In the running app, tiles show the real app icons, and game tiles show box art once it's downloaded.*

## Build and run

1. On the Windows PC, install the **.NET 8 SDK** (x64): <https://dotnet.microsoft.com/download/dotnet/8.0>
2. Open a terminal in this folder and run:

   ```
   dotnet run --project src\AndysCouch
   ```

   Or open `AndysCouch.sln` in Visual Studio 2022 and press F5.
3. To get a standalone `.exe`:

   ```
   dotnet publish src\AndysCouch -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
   ```

   Then run `publish\AndysCouch.exe`. Copy it anywhere you like.

To run the logic tests: `dotnet run --project tests\AndysCouch.Tests`

## First run

1. Open **Settings**: press **Start** on the controller, press **S** on the keyboard, or click the gear.
2. Choose **Dolphin program** and **Redream program** (point each one at its `.exe`). **RetroArch program** fills itself in if RetroArch is where its installer puts it, `C:\RetroArch-Win64`. You only need the emulators for the games you have.
3. Choose your **ROMs folder**. One folder is enough for everything: the couch searches it and all its subfolders, sorts the games by console, and ignores the rest. It keeps an eye on the folder, so games you add, rename or remove show up by themselves within a few seconds.
4. Optional: **Download missing box art**. This pulls covers from the libretro thumbnail collection on GitHub, matched by file name. It works best with Redump-style names like `Super Smash Bros. Melee (USA) (En,Ja) (Rev 2).rvz`.
5. Optional: turn on **Start Andy's Couch with Windows** and **Auto-hide the taskbar**.

Install Netflix, Disney+, Prime Video, Plex and Apple Music from the Microsoft Store. YouTube and Fubo need no install: each opens in its own Edge window, using the sign-ins you have in Edge. A pinned tile for an app that isn't installed opens the Store search for it.

## Controls

Works with controllers over **Bluetooth or USB**: Xbox, PlayStation (DualShock 4, DualSense, DualSense Edge), Switch Pro, and most other gamepads (8BitDo, Logitech and similar).

| Xbox | PlayStation | Switch Pro | Keyboard | Does |
|---|---|---|---|---|
| D-pad / left stick | D-pad / left stick | D-pad / left stick | Arrow keys | Move |
| A | Cross | A | Enter | Open |
| B | Circle | B | Esc | Back (closes Settings) |
| LB / RB | L1 / R1 | L / R | Page Up / Page Down | Jump to the previous or next letter (games and All apps) |
| Start | Options | + | S | Settings |

### TV remote

A remote with a USB receiver, or a Bluetooth one, works like this (Windows sees it as a keyboard):

| Button | In the couch | In a pinned app |
|---|---|---|
| Arrows | Move | Move a highlight between the buttons and posters. While a video plays they go to the player, usually to skip and change the volume |
| OK | Open | Open what's highlighted. Play or pause a video |
| Back | Close Settings | Go back a page. If there's nothing to go back to, the hidden menu opens |
| Home | Close Settings | Back to the couch. The app keeps running |
| Menu | Settings | The hidden menu, where you can close the app |

Using the mouse (or the remote's pointer) hides the highlight; the next arrow brings it back. If it gets in the way of an app, turn off **Remote arrows move a highlight in apps** in Settings. Apple Music handles the arrows itself.

### Inside an app or game

Opening a tile brings the app up borderless and full screen, covering the taskbar (turn this off with **Full screen for apps** in Settings). When a video starts in an app that runs inside Edge (Netflix, Disney+, Prime Video, YouTube, Fubo), the couch presses **F** once to put the player itself in full screen, which hides the page's scroll bar (turn this off with **Hide the scroll bar while a video plays**). Games use their emulator's own full screen setting. If it's already running, its existing window comes to the front instead of a second copy. That goes for games too: you can leave one, watch something, and carry on where you were. Opening a *different* game closes the one that's running. Andy's Couch minimizes itself.

Apps that are already running have a **Still open** note on their tile. They're muted while they're not in front, and get their sound back when you return (turn this off with **Mute apps that aren't in front** in Settings). Netflix, Disney+, Prime Video, YouTube and Fubo all run inside Edge, which Windows can only mute as a whole. So while one of them is open in the background and no Edge window is in front, your normal Edge windows are silent too. When another Edge window is in front, the hidden app's video is paused instead.

There's a hidden menu over whatever you opened:

- **Push the mouse all the way to the top of the screen** and it slides down (it hides again a few seconds after you move away), or
- **press PS / Home**, **hold View + Start** (Share/Create + Options, - and +), or press **Ctrl+Alt+Home** to open it until you choose. While a game or emulator is in front, the controller works only there: use a remote's Home button, **Ctrl+Alt+Home** or the mouse to leave a game.

| Menu option | Does |
|---|---|
| Back to Andy's Couch | Minimizes the app (it keeps running) and shows the couch. Opening its tile again brings it right back. |
| Close *app* | Closes the app or game the way its own X button would, then shows the couch. |
| Keep watching / Keep playing | Hides the menu. |

When you quit an app or game yourself, the couch comes back on its own.

Other controllers use the usual DirectInput button order: button 2 = open, 3 = back, 5 and 6 = previous and next letter, 9 = select, 10 = start, 13 = home.

The mouse works too: hover to select, click to open, scroll wheel to change rows. The cursor hides itself after a few seconds.

When you quit an app or game normally, Andy's Couch comes back to the front by itself.

## Emulator notes

- **Dolphin** starts with `-b -C Dolphin.Interface.ConfirmStop=False -C Dolphin.Display.Fullscreen=True -C Graphics.Settings.BorderlessFullscreen=True -e "<game>"`. It opens straight into the game in borderless full screen and closes when the game stops. (Dolphin's normal full screen can lock up when a game is minimized, and hides the in-app menu.)
- **Redream** starts with `--mode="borderless fullscreen" "<game>"`. The couch makes its window one pixel taller than the screen, because at the exact size Windows stutters whenever something shows over it.
- **RetroArch** starts with `-f -L "<core>" "<game>"`. A core is the part of RetroArch that runs one console, and RetroArch comes without any. The first time you open a game, the couch downloads the one it needs (1 to 3 MB) from `buildbot.libretro.com`, the same place RetroArch's own Core Downloader uses, into RetroArch's `cores` folder. It uses `nestopia` for NES, `snes9x` for SNES, `genesis_plus_gx` for Genesis, `mupen64plus_next` for Nintendo 64, `gambatte` for Game Boy and Game Boy Color, and `mgba` for Game Boy Advance. Genesis's core also runs Master System and Game Gear. To use another one, change `core` in the settings file.
- Each has a tile in the **Emulators** row that opens them without a game, to set up controllers and graphics.
- File types: `.iso` `.gcm` `.rvz` `.wia` `.ciso` `.gcz` `.tgc` `.wbfs` `.wad` for Dolphin; `.gdi` `.cue` `.cdi` `.chd` for Redream; `.nes` `.unf` `.unif` `.sfc` `.smc` `.md` `.gen` `.smd` `.bin` `.z64` `.n64` `.v64` `.gb` `.gbc` `.gba` `.sms` `.gg` for RetroArch, also inside a `.zip`. Other games in a `.zip`, and anything in a `.7z` or `.rar`, need to be unpacked first; the couch says so when it finds one.
- When you have several versions of a game, the line under its title says which one is selected, such as "USA, Beta". The finished American version comes first.
- A `.chd` doesn't show which console its CD is for, so every CD `.chd` in the ROMs folder counts as Dreamcast. An added system with its own `romFolder` keeps its files to itself.
- Dreamcast `.gdi` games use the name of the folder they're in, since the file is usually called `disc.gdi`.
- You can drop your own cover next to a game: `Mario Kart Wii.png` beside `Mario Kart Wii.rvz`.

## Updates

Settings → **Check for updates** looks for a newer build on this repo's [Releases](https://github.com/agoeee/Andy-s-Couch/releases). If there is one, select it again to download it. Andy's Couch swaps it in and restarts itself. Updates installed this way don't trigger the SmartScreen warning, because the file never passes through a browser. The download is only used if it matches the checksum GitHub lists for it. The couch also checks quietly each time it starts (you can turn that off). The repo must stay public for this to work.


## Settings file

Everything is saved in `%AppData%\AndysCouch\config.json`. It's safe to edit by hand while the couch is closed. For example, you can:

- reorder or change the pinned apps (`match` lists Start menu names to look for, `exclude` skips names like "Plex Media Server")
- pin a website: give it a `url` (https), and it opens in its own full screen Edge window when no installed app matches
- change an emulator's `arguments` (`{rom}` becomes the game path, `{core}` the RetroArch core)
- give a system a `romFolder` of its own, on top of the shared one
- add another system to RetroArch: `"emulator": "retroarch"`, its `extensions`, and the `core` to use, e.g. `"pcsx_rearmed"` for PlayStation
- add another emulator and system, e.g. PCSX2 for PS2:

```json
"emulators": [ { "id": "pcsx2", "name": "PCSX2", "exePath": "C:\\Emulators\\PCSX2\\pcsx2-qt.exe", "arguments": "-batch -fullscreen -- \"{rom}\"" } ],
"systems":   [ { "id": "ps2", "name": "PlayStation 2", "emulator": "pcsx2", "romFolder": "D:\\ROMs\\PS2",
                 "extensions": [".iso", ".chd", ".bin"], "libretroRepo": "Sony_-_PlayStation_2", "artAspect": 0.7, "color": "#1F3A93" } ]
```

For PCSX2:

- In PCSX2, turn off **Settings → Interface → Confirm Shutdown**. Otherwise it asks before closing, the couch gets no answer and ends it after a few seconds, and a save that was still being written can be lost.
- PCSX2 can't open `.cue` files. Games that came on a CD start from their `.bin`, so keep `.bin` in `extensions`. The couch only lists the ones that really are PlayStation 2 discs, not BIOS files or music tracks.
- Keep the `id` as `ps2`. The couch looks inside disc images to recognise PlayStation 2 and Xbox (`xbox`) games, so they don't end up with each other or with another system. Other systems you add get every `.iso` in the shared folder that isn't recognised, unless they have a `romFolder` of their own.

Box art is cached in `%AppData%\AndysCouch\art`. If something goes wrong, details are written to `%AppData%\AndysCouch\error.log` (the one before it is `error.log.old`).

## More documentation

- [How it works](docs/HOW-IT-WORKS.md): what happens when you open an app or game, and where to change things
- [Building and releasing](docs/DEVELOPMENT.md): tests, automatic releases, and how updates reach the mini PC
- [Settings file](docs/SETTINGS-FILE.md): every setting in `config.json`

## How it's put together

```
src/AndysCouch.Core       Settings, game scanning, box art matching, selection and controller logic (no Windows code; unit tested)
src/AndysCouch.Platform   Windows APIs: Start menu app list and icons, Store app launching, Xbox controller input, hotkey, startup, taskbar
src/AndysCouch            The WPF window: home screen, tiles, Settings
tests/AndysCouch.Tests    Tests for Core
```

- Apps come from `shell:AppsFolder` (the same list `Get-StartApps` shows), so nothing needs looking up by hand.
- App tiles use each app's own artwork. Store apps (Netflix, Disney+, Plex from the Store) show the wide tile banner and tile color from their package's `AppxManifest.xml`, picking the sharpest image the package has. Desktop apps show their full-size Windows icon.
- A running app is recognised by the app ID on its window first, then by its process. Netflix from the Store is a web app whose window belongs to `msedge.exe`, so the process alone can't identify it.
- Store apps are started with `IApplicationActivationManager`. That returns the process ID, so the couch knows when the app closes.
- Xbox controllers are read with XInput. PlayStation, Switch Pro and other controllers are read through Windows Raw Input with `RIDEV_INPUTSINK`, decoding their USB and Bluetooth report formats (including the extended ones emulators switch them to). Both keep working while another app is in front, which is what makes "back to the couch" work from inside an app. While an emulator is in front, the couch ignores them. (Windows.Gaming.Input would stop at the edge of the window.)
