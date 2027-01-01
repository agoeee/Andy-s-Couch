# How Andy's Couch works

A WPF program for Windows 11 in C# and .NET 8, with no outside packages. The README has the overview; this page is for changing the code.

## The three parts

| Project | What belongs there |
| --- | --- |
| `AndysCouch.Core` | Decisions: settings, finding games, matching box art, which tile is next, when to press F. No Windows calls, so it can be tested anywhere |
| `AndysCouch.Platform` | Talking to Windows: other apps' windows, controllers, sound, the Start menu |
| `AndysCouch` | What you see: home screen, Settings, hidden menu, highlight box |

When adding something, put the decision in Core with a test, and keep the Windows part thin.

### Core

| File | What it does |
| --- | --- |
| `AppConfig.cs`, `ConfigStore.cs` | Settings, their defaults, and upgrading older files |
| `RomScanner.cs`, `DiscIdentifier.cs` | Finds games, and looks inside disc images to see which console they are for |
| `FolderWatcher.cs` | Notices new games, once copying has gone quiet |
| `TitleCleaner.cs`, `BoxArt.cs` | Turns file names into titles and finds their covers |
| `AppMatching.cs`, `StoreManifest.cs` | Matches pinned tiles to installed apps, and finds their artwork |
| `NavModel.cs` | Which tile is selected on the home screen |
| `SpatialNav.cs`, `PageLayout.cs`, `PlayerFullScreen.cs` | The remote's highlight inside other apps |
| `HidPadParser.cs`, `InputRepeater.cs` | Turns controller data into actions |
| `RetroCores.cs`, `Updater.cs` | Downloads RetroArch cores and new versions of the couch |

### Platform

| File | What it does |
| --- | --- |
| `AppWindows.cs` | Finds, shows, resizes and closes other apps' windows |
| `Launcher.cs`, `AppsFolder.cs`, `StoreTiles.cs` | Starts apps and games, lists installed apps, finds tile art |
| `GamepadPoller.cs`, `RawInputGamepads.cs` | Xbox controllers, and all the others |
| `RemoteKeys.cs` | Catches a TV remote's keys before the app in front sees them |
| `AppAudio.cs` | Mutes or pauses apps that are not in front |
| `WindowsHelpers.cs`, `Native.cs` | Hotkeys, start with Windows, taskbar, and the raw Windows calls |

## What happens when you open a tile

1. `ActivateAsync` in `MainWindow.xaml.cs` decides what the tile is.
2. **Apps:** the couch pins itself on top, like a curtain, so the app's small first window and its jump to full screen stay out of sight. It starts the app, or finds its open window, makes it full screen, then minimizes itself.
3. **Games:** any other game is closed first, then the emulator starts with the game. Emulators handle their own full screen. Coming back to an open emulator skips the curtain, because Redream also keeps itself on top, and the two together stall Windows.
4. A `LaunchSession` remembers what was opened.
5. `Watch_Tick` runs every 150 ms. It notices when the app closes and brings the couch back, follows apps that swap their first window for another, and watches for the mouse at the top of the screen.

### Recognising an app's window

Netflix, Disney+ and other web apps run inside Edge, so the process alone says nothing. Windows are matched by the app ID on the window first, then by program. `MayEnd` also uses this: a Store app that will not close is only ended when it is certain that it is not the user's own Edge.

## The remote's highlight

`AppNavigator.cs` asks Windows' accessibility interface where an app's buttons and posters are, the way a screen reader does. `PageLayout` throws out everything a remote should not stop at, and `SpatialNav` picks the nearest item in the direction pressed. Details that are easy to break:

- **Scaling:** at 150%, Plex reports positions half as big again. `PageLayout.ScaleOf` corrects that using the page's own size.
- **Menus down the left side:** posters scroll underneath them without the app saying so. `BesideMenu` handles that.
- **Videos:** while one plays, the arrows go to the player instead.
- **Full screen video:** `PlayerFullScreen` presses F once per video, and never when the player already offers "Exit full screen".

## Threads

- The window runs on the UI thread. Controllers, the key hook, folder watching and most Windows calls run on others and come back with `Dispatcher.InvokeAsync`.
- All of Windows waits while the key hook decides about a key. `TakeRemoteKey` must return at once: it only reads simple fields and leaves a note.
- Never wait on another app's window from the UI thread. An app that hangs would freeze the couch.

## Lessons already learned

These look odd in the code but are there for a reason:

| What | Why |
| --- | --- |
| Redream's window is one pixel taller than the screen | At the exact size Windows stalls for up to half a second whenever something shows over it |
| Dolphin uses borderless full screen | Its normal full screen can lock up when minimized and hides the menu |
| `AttachThreadInput` is never used to come to the front | It freezes both programs when the one in front is busy |
| Windows.Gaming.Input is not used | It stops working when another app is in front |
| Mutes are also written to a file | Windows remembers a mute after a program closes, so a crash would leave it silent for good |
| `AppAudio` calls one Windows interface by position | The official wrapper would add about 25 MB |
| A muted app gets its sound back before it is closed or shown | Otherwise it opens silent next time |

## Changing things

| To change | Edit |
| --- | --- |
| The default pinned apps | `CreateDefault` in `AppConfig.cs`. To give a new one to people who already have a settings file, also raise `CurrentPinnedAppsVersion` and add it to `LaterPins` |
| A new console | `CreateDefault` again. Existing settings files get missing systems by themselves |
| Consoles that share a file type | `DiscIdentifier.cs`, with a test |
| Support for a controller | `HidPadParser.cs`, with a test made from a real report |
| The look | `MainWindow.xaml`, `OverlayWindow.xaml` and the colors in `App.xaml` |
| The logo | `HotDogLogo` in `App.xaml`, then run `tools/make-icon.ps1` |
