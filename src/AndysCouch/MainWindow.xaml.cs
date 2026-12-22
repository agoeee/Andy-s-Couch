using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AndysCouch.Core;
using AndysCouch.Platform;
using Microsoft.Win32;

namespace AndysCouch;

public partial class MainWindow : Window
{
    const int HomeHotkeyId = 0xC0C, RemoteHomeHotkeyId = 0xC0D;
    const int WM_SYSCOMMAND = 0x0112, SC_KEYMENU = 0xF100;

    readonly ConfigStore _store = new(System.IO.Path.Combine(ConfigStore.DefaultDataFolder, "config.json"));
    readonly AppConfig _config;
    readonly BoxArtService _boxArt = new(System.IO.Path.Combine(ConfigStore.DefaultDataFolder, "art"));
    readonly NavModel _nav = new();
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer _cursorTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    GamepadPoller? _gamepad;
    RawInputGamepads? _rawPads;
    AppNavigator? _navigator;
    RemoteKeys? _remoteKeys;
    /// <summary>The hidden menu is open over an app, so the remote's keys go to the menu. Read by the key hook.</summary>
    volatile bool _menuHasKeys;
    /// <summary>The window of the app (not game) the couch opened, or 0. Read by the key hook.</summary>
    long _appInFront;
    IntPtr _hwnd;
    List<RowVm> _rows = new();
    TileVm? _focused;
    LaunchSession? _session;
    readonly Updater _updater = new();
    ReleaseInfo? _pendingUpdate;
    /// <summary>The last game started, which may still be open behind other apps.</summary>
    LaunchSession? _game;
    OverlayWindow? _overlay;
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly DispatcherTimer _openApps = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _checkingOpenApps;
    bool _launching;
    /// <summary>The couch is pinned on top, hiding an app while it opens and goes full screen.</summary>
    bool _curtain;
    /// <summary>A window is being put in front and made full screen right now.</summary>
    bool _presenting;
    static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(25);
    /// <summary>How long a full screen app gets to redraw behind the couch before it's shown.</summary>
    static readonly TimeSpan NewAppSettle = TimeSpan.FromSeconds(1), RunningAppSettle = TimeSpan.FromMilliseconds(250);
    /// <summary>Longer than any splash screen takes to hand over to the real window.</summary>
    static readonly TimeSpan HiddenTooLong = TimeSpan.FromSeconds(5);
    ScanResult _scan = new(new(), new(), false);
    readonly ScanCache _scanCache = new();
    List<AppEntry> _installed = new();
    int _loadGeneration;
    /// <summary>The first app list, started before the window exists because it's the slowest part of starting up.</summary>
    Task<List<AppEntry>>? _firstApps;
    DateTime? _hiddenSince;
    IntPtr _overlayHwnd;
    readonly AppAudio _audio = new(System.IO.Path.Combine(ConfigStore.DefaultDataFolder, "muted.txt"));
    readonly RetroCores _cores = new();
    /// <summary>Games whose box art is in memory.</summary>
    readonly HashSet<TileVm> _withArt = new();
    readonly SemaphoreSlim _artLoads = new(4);
    const int MaxArtInMemory = 150;
    /// <summary>Notices games being added to or removed from the ROMs folder.</summary>
    readonly FolderWatcher _gameFolders = new();
    Task _audioUpdate = Task.CompletedTask;
    IntPtr _audioFront;
    DateTime _audioAt;
    /// <summary>An app whose window just closed by itself, in case it's only being replaced by a new one.</summary>
    LaunchSession? _justClosed;
    DateTime _justClosedAt;
    DateTime _nextLateLook;

    readonly List<SettingsItem> _settings = new();
    int _settingsIndex;
    bool _dialogOpen;
    bool _busy;

    public MainWindow()
    {
        _firstApps = SafeGetAppsAsync();
        InitializeComponent();
        _config = _store.Load();
        _clock.Tick += (_, _) => UpdateClock();
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); FadeToast(0); };
        _cursorTimer.Tick += (_, _) => { _cursorTimer.Stop(); Mouse.OverrideCursor = Cursors.None; };
    }

    // ---------------------------------------------------------------- startup / shutdown

    async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        if (!GlobalHotkey.RegisterHome(_hwnd, HomeHotkeyId))
            Debug.WriteLine("Ctrl+Alt+Home is already used by another app.");
        if (!GlobalHotkey.RegisterRemoteHome(_hwnd, RemoteHomeHotkeyId))
            Debug.WriteLine("A remote's Home button is already used by another app.");

        SystemSettings.RepairLaunchAtLogin(Environment.ProcessPath ?? "");
        // Both can also be changed in Windows itself.
        _config.LaunchAtLogin = SystemSettings.IsLaunchAtLogin();
        _config.AutoHideTaskbar = SystemSettings.IsTaskbarAutoHide();

        // PlayStation, Switch Pro and other non-Xbox controllers (Bluetooth or USB).
        _rawPads = new RawInputGamepads();
        if (!_rawPads.Register(_hwnd))
            Debug.WriteLine("Raw Input registration failed; only Xbox controllers will work.");

        var rawPads = _rawPads;
        _gamepad = new GamepadPoller(() => rawPads.Current, () => rawPads.AnyConnected);
        _gamepad.Action += a => Dispatcher.InvokeAsync(() => OnPadAction(a));

        _overlay = new OverlayWindow();
        _overlay.BackToCouch += BackToCouch;
        _overlayHwnd = new System.Windows.Interop.WindowInteropHelper(_overlay).EnsureHandle();
        _overlay.CloseApp += () => { if (_session is { } s) _ = CloseSessionAsync(s); };
        _overlay.IsVisibleChanged += (_, _) => _menuHasKeys = _overlay is { IsOpen: true, Sticky: true };
        _navigator = new AppNavigator();
        _navigator.NowhereBack += () => { if (!IsCouchInFront()) OpenMenu(); };
        _remoteKeys = new RemoteKeys(TakeRemoteKey);
        _watch.Tick += Watch_Tick;
        _watch.Start();
        _openApps.Tick += (_, _) => _ = UpdateOpenNotesAsync();
        _openApps.Start();

        UpdateClock();
        _clock.Start();
        _cursorTimer.Start();

        await LoadContentAsync();
        _gameFolders.Changed += () => Dispatcher.InvokeAsync(RefreshQuietlyAsync);
        // On the way back from an app or game, in case something was installed, or a drive can't be watched.
        StateChanged += async (_, _) =>
        {
            if (WindowState == WindowState.Minimized) return;
            await Task.Delay(2000); // let the window come up smoothly first
            await RefreshQuietlyAsync();
        };
        _ = CheckForUpdatesQuietlyAsync();
    }

    async Task RefreshQuietlyAsync()
    {
        if (WindowState == WindowState.Minimized) return; // it's done when the couch is back
        try { await LoadContentAsync(quiet: true); }
        catch (Exception ex) { App.Log(ex); }
    }

    void Window_Closed(object? sender, EventArgs e)
    {
        GlobalHotkey.Unregister(_hwnd, HomeHotkeyId);
        GlobalHotkey.Unregister(_hwnd, RemoteHomeHotkeyId);
        _remoteKeys?.Dispose();
        _navigator?.Dispose();
        _watch.Stop();
        try { if (_audioUpdate.Wait(3000)) Task.Run(_audio.Release).Wait(3000); }
        catch (AggregateException ex) { App.Log(ex); }
        _openApps.Stop();
        _overlay?.Close();
        _gamepad?.Dispose();
        _rawPads?.Dispose();
        _boxArt.Dispose();
        _cores.Dispose();
        _gameFolders.Dispose();
        _updater.Dispose();
        Mouse.OverrideCursor = null;
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Controller reports arrive here even while a game is in front. Left unhandled so Windows cleans up.
        if (msg is RawInputGamepads.WM_INPUT or RawInputGamepads.WM_INPUT_DEVICE_CHANGE)
            _rawPads?.Handle(msg, wParam, lParam);

        if (msg == GlobalHotkey.WM_HOTKEY && wParam.ToInt32() == HomeHotkeyId)
        {
            handled = true;
            HomePressed();
        }
        if (msg == GlobalHotkey.WM_HOTKEY && wParam.ToInt32() == RemoteHomeHotkeyId)
        {
            handled = true;
            RemoteHomePressed();
        }
        // Coming to the front can take a tap on Alt, and the next OK press would then open the window's own menu.
        if (msg == WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == SC_KEYMENU) handled = true;
        return IntPtr.Zero;
    }

    void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString("h:mm");
        DateText.Text = now.ToString("dddd, MMMM d");
    }

    // ---------------------------------------------------------------- building the home screen

    /// <summary>Looks up the apps and games and shows them. Quiet: only if something has changed, without starting over.</summary>
    async Task LoadContentAsync(bool quiet = false)
    {
        if (quiet && LoadingText.Visibility == Visibility.Visible) return; // already busy with that
        int generation = ++_loadGeneration;
        if (!quiet) LoadingText.Visibility = Visibility.Visible;

        if (_config.FindEmulator("retroarch") is { ExePath: "" } retroArch && Launcher.FindRetroArch() is { } found)
        {
            retroArch.ExePath = found;
            _store.Save(_config);
        }

        var appsTask = _firstApps ?? SafeGetAppsAsync();
        _firstApps = null;
        bool scanFailed = false;
        var gamesTask = Task.Run(() =>
        {
            try
            {
                _gameFolders.Watch(_config.Systems.Select(s => s.RomFolder).Append(_config.RomFolder).Where(f => f.Length > 0));
                return RomScanner.Scan(_config, _scanCache);
            }
            catch (Exception ex)
            {
                // The apps still work, and so do the games found before.
                App.Log(ex);
                scanFailed = true;
                var games = new Dictionary<string, List<RomEntry>>();
                foreach (var s in _config.Systems) games[s.Id] = _scan.Games.GetValueOrDefault(s.Id) ?? new();
                return new ScanResult(games, _scan.Packed, false);
            }
        });
        await Task.WhenAll(appsTask, gamesTask);
        if (generation != _loadGeneration) return;

        var scan = gamesTask.Result;
        if (scan.Unfinished) _gameFolders.LookAgainIn(TimeSpan.FromSeconds(5));
        var installed = appsTask.Result.Where(a => !AppFilter.IsJunk(a)).ToList();
        if (quiet && installed.Count == 0) installed = _installed; // Windows couldn't say
        var before = _scan;
        bool same = installed.ToHashSet().SetEquals(_installed) &&
                    _config.Systems.All(s => before.Games.TryGetValue(s.Id, out var old) && old.SequenceEqual(scan.Games[s.Id]));
        (_scan, _installed) = (scan, installed);
        try { if (!same || !quiet) await ShowRowsAsync(BuildRows()); }
        finally { LoadingText.Visibility = Visibility.Collapsed; }
        if (scanFailed && !quiet) ShowToast("Couldn't look through your games. The details are in error.log.");
        if (quiet) MentionNewGames(before, scan);
    }

    /// <summary>A short message when games were added while the couch is running.</summary>
    void MentionNewGames(ScanResult before, ScanResult now)
    {
        var old = before.Games.Values.SelectMany(g => g).Select(g => g.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = _config.Systems.SelectMany(s => now.Games[s.Id].Select(g => (game: g, system: s.Name))).Where(x => !old.Contains(x.game.Path)).ToList();
        var packed = now.Packed.Except(before.Packed, StringComparer.OrdinalIgnoreCase).ToList();
        if (added.Count == 1) ShowToast($"Added {added[0].game.DisplayTitle} to {added[0].system}.");
        else if (added.Count > 1) ShowToast($"Added {added.Count} games: {string.Join(", ", added.GroupBy(a => a.system).Select(g => $"{g.Count()} {g.Key}"))}.");
        else if (packed.Count > 0) ShowToast(DescribePacked(packed));
    }

    static string DescribePacked(List<string> packed) => packed.Count == 1
        ? $"{System.IO.Path.GetFileName(packed[0])} has to be unpacked before it can be played."
        : $"{packed.Count} files have to be unpacked before they can be played, such as {System.IO.Path.GetFileName(packed[0])}.";

    List<RowVm> BuildRows()
    {
        var rows = new List<RowVm>();

        // Apps row: the pinned streaming apps.
        var appsRow = new RowVm { Title = "Apps" };
        var pinnedIds = new HashSet<string>();
        foreach (var pin in _config.PinnedApps)
        {
            var match = AppMatcher.Resolve(pin, _installed);
            if (match is not null) pinnedIds.Add(match.Id);
            appsRow.Tiles.Add(new TileVm
            {
                Kind = TileKind.PinnedApp,
                Title = pin.Name,
                Subtitle = match is null ? "Not installed. Select it to get it from the Microsoft Store." : "Streaming",
                Width = 288, Height = 162,
                Accent = ParseColor(pin.Color),
                App = match,
                // Websites have no Windows icon, so App.xaml can hold a drawing for them.
                Icon = match is { IsWebsite: true } ? TryFindResource("Icon:" + pin.Name) as ImageSource : null,
                PicturesNeeded = LoadAppPictures,
            });
        }
        rows.Add(appsRow);

        // One row per game system that has games.
        foreach (var system in _config.Systems)
        {
            if (!_scan.Games.TryGetValue(system.Id, out var roms) || roms.Count == 0) continue;
            var subtitle = $"{system.Name}  ·  {_config.FindEmulator(system.Emulator)?.Name ?? system.Emulator}";
            double height = system.ArtAspect > 1.2 ? 210 : 250, width = Math.Round(height * system.ArtAspect); // wide boxes as wide as the app tiles
            var accent = ParseColor(system.Color);
            var row = new RowVm { Title = system.Name };
            foreach (var rom in roms)
                row.Tiles.Add(new TileVm
                {
                    Kind = TileKind.Game,
                    Title = rom.DisplayTitle,
                    Subtitle = rom.Version.Length > 0 ? $"{subtitle}  ·  {rom.Version}" : subtitle,
                    Width = width, Height = height,
                    Accent = accent,
                    Rom = rom, System = system,
                    PicturesNeeded = LoadBoxArt,
                });
            rows.Add(row);
        }

        // The emulators themselves, for their own settings and controller setup. While there are no games, also why.
        var emulators = new RowVm { Title = "Emulators" };
        if (_scan.Games.Values.All(g => g.Count == 0))
            emulators.Tiles.Add(new TileVm
            {
                Kind = TileKind.Setup,
                Title = HasRomFolder ? "No games found" : "Set up your games",
                Subtitle = HasRomFolder
                    ? "There are no games for your emulators in your ROMs folder. Select this to change it."
                    : "Choose where your emulators and games are",
                Width = 288, Height = 162,
                Accent = Color.FromRgb(0x3A, 0x3F, 0x4F),
            });
        foreach (var emu in _config.Emulators.Where(e => File.Exists(e.ExePath)))
            emulators.Tiles.Add(new TileVm
            {
                Kind = TileKind.Emulator,
                Title = emu.Name,
                Subtitle = "Open it to change its settings and controllers",
                Width = 220, Height = 124,
                Accent = Color.FromRgb(0x5A, 0x60, 0x70),
                App = new AppEntry(emu.Name, emu.ExePath),
                PicturesNeeded = LoadAppPictures,
            });
        if (emulators.Tiles.Count > 0) rows.Add(emulators);

        // Everything else installed.
        if (_config.ShowAllApps)
        {
            var all = new RowVm { Title = "All apps" };
            foreach (var app in _installed.Where(a => !pinnedIds.Contains(a.Id))
                                          .GroupBy(a => a.Id).Select(g => g.First())
                                          .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
                all.Tiles.Add(new TileVm
                {
                    Kind = TileKind.App,
                    Title = app.Name,
                    Subtitle = "App",
                    Width = 220, Height = 124,
                    Accent = Color.FromRgb(0x5A, 0x60, 0x70),
                    App = app,
                    PicturesNeeded = LoadAppPictures,
                });
            if (all.Tiles.Count > 0) rows.Add(all);
        }
        return rows;
    }

    /// <summary>
    /// Puts new rows on screen. Tiles that were there before are kept, with their pictures, and the selection and
    /// the place in every row stay with the tile they were on.
    /// </summary>
    async Task ShowRowsAsync(List<RowVm> rows)
    {
        var old = new Dictionary<string, TileVm>();
        foreach (var t in _rows.SelectMany(r => r.Tiles)) old.TryAdd(t.Key, t);
        var places = new HashSet<TileVm>();
        for (int r = 0; r < _rows.Count; r++)
            if (_nav.ColumnIn(r) < _rows[r].Tiles.Count) places.Add(_rows[r].Tiles[_nav.ColumnIn(r)]);
        var selectedRow = _focused is null ? null : _rows[_focused.Row].Title;

        var columns = new int[rows.Count];
        for (int r = 0; r < rows.Count; r++)
        {
            // If its tile is gone, a row stays at the same number.
            int before = _rows.FindIndex(x => x.Title == rows[r].Title);
            columns[r] = before < 0 ? 0 : _nav.ColumnIn(before);
            for (int c = 0; c < rows[r].Tiles.Count; c++)
            {
                if (old.Remove(rows[r].Tiles[c].Key, out var kept)) rows[r].Tiles[c] = kept;
                var tile = rows[r].Tiles[c];
                (tile.Row, tile.Col) = (r, c);
                if (places.Contains(tile)) columns[r] = c;
            }
        }
        foreach (var gone in old.Values) _withArt.Remove(gone);
        if (_focused is not null) _focused.IsFocused = false;

        _rows = rows;
        _focused = null;
        RowsList.ItemsSource = rows;
        _nav.SetRows(rows.Select(r => r.Tiles.Count).ToList(), columns, Math.Max(0, rows.FindIndex(r => r.Title == selectedRow)));
        await Dispatcher.InvokeAsync(ApplyFocus, DispatcherPriority.Loaded);
        _ = UpdateOpenNotesAsync();
    }

    bool HasRomFolder => _config.RomFolder.Length > 0 || _config.Systems.Any(s => s.RomFolder.Length > 0);

    /// <summary>Puts the "Still open" note on the tiles of apps that have a window open. Does nothing while the couch is hidden.</summary>
    async Task UpdateOpenNotesAsync()
    {
        if (_checkingOpenApps || WindowState == WindowState.Minimized) return;
        _checkingOpenApps = true;
        try
        {
            var tiles = _rows.SelectMany(r => r.Tiles).Where(t => t.App is not null).ToList();
            var open = await Task.Run(() =>
            {
                var apps = AppWindows.OpenApps();
                return tiles.Where(t => t.Target is { } target && AppWindows.IsIn(apps, target)).ToHashSet();
            });
            foreach (var t in tiles) t.IsOpen = open.Contains(t);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally { _checkingOpenApps = false; }
    }

    async Task<List<AppEntry>> SafeGetAppsAsync()
    {
        try { return await AppsFolder.GetAppsAsync(); }
        catch (Exception ex)
        {
            App.Log(ex);
            return new List<AppEntry>();
        }
    }

    /// <summary>The tile's app icon, or for Store apps their own wide banner and tile colour, like Android TV banners.</summary>
    async void LoadAppPictures(TileVm tile)
    {
        if (tile.App is not { } app) return;
        try
        {
            var (color, banner, square) = await Task.Run(() => LoadStoreArt(app));
            if (color is not null) tile.SetFill(ParseColor(color));
            if (banner is not null) tile.Banner = banner;
            else if (!app.IsWebsite)
            {
                // Tiles in the All apps row are smaller, so they need far fewer pixels.
                var px = await AppsFolder.GetIconAsync(app.Id, tile.Kind == TileKind.PinnedApp ? 256 : 128);
                var icon = px is null ? square : BitmapSource.Create(px.Width, px.Height, 96, 96, PixelFormats.Pbgra32, null, px.Pixels, px.Stride);
                if (icon is { CanFreeze: true }) icon.Freeze();
                if (icon is not null) tile.Icon = icon;
            }
            if (tile == _focused) UpdateHero(tile);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    static (string? color, BitmapSource? banner, BitmapSource? square) LoadStoreArt(AppEntry app)
    {
        if (!app.IsStoreApp || StoreTiles.TryGet(app.Id) is not { } art) return default;
        var banner = art.WideLogoPath is null ? null : LoadImageFile(art.WideLogoPath, 300);
        return (art.BackgroundColor, banner, banner is not null || art.SquareLogoPath is null ? null : LoadImageFile(art.SquareLogoPath, 256));
    }

    /// <summary>Loads a game's box art once its tile comes on screen, and lets go of the art farthest off screen.</summary>
    async void LoadBoxArt(TileVm tile)
    {
        try
        {
            int height = (int)Math.Min(500, 330 * VisualTreeHelper.GetDpi(this).DpiScaleY);
            BitmapSource? art;
            await _artLoads.WaitAsync();
            try
            {
                // Scrolling fast passes many tiles that are gone again before their turn comes.
                if (!IsNear(tile)) { tile.SkipPictures(); return; }
                art = await Task.Run(() => _boxArt.FindLocalArt(tile.System!, tile.Rom!) is { } path ? LoadImageFile(path, height) : null);
            }
            finally { _artLoads.Release(); }
            if (art is null || !IsCurrent(tile)) return;

            tile.Art = art;
            if (tile == _focused) UpdateHero(tile);
            _withArt.Add(tile);
            if (_withArt.Count <= MaxArtInMemory) return;
            var farthest = _withArt.MaxBy(Distance)!;
            if (IsNear(farthest)) return; // it may still be on a very wide screen, and would come straight back
            _withArt.Remove(farthest);
            farthest.ResetArt();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    bool IsCurrent(TileVm t) => t.Row < _rows.Count && t.Col < _rows[t.Row].Tiles.Count && _rows[t.Row].Tiles[t.Col] == t;
    /// <summary>How far a tile is from where its row is scrolled to, in tiles.</summary>
    int Distance(TileVm t) => Math.Abs(t.Col - _nav.ColumnIn(t.Row));
    bool IsNear(TileVm t) => Distance(t) < 40;

    static BitmapSource? LoadImageFile(string path, int decodeHeight)
    {
        try
        {
            // Read through a stream: file paths with '#' or '%' break when turned into a Uri.
            using var stream = File.OpenRead(path);
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.DecodePixelHeight = decodeHeight;
            bi.StreamSource = stream;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch
        {
            return null;
        }
    }

    static Color ParseColor(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Color.FromRgb(0x2A, 0x2D, 0x36); }
    }

    // ---------------------------------------------------------------- selection

    void ApplyFocus()
    {
        if (_focused is not null) _focused.IsFocused = false;
        _focused = _nav.HasSelection ? _rows[_nav.Row].Tiles[_nav.Col] : null;
        if (_focused is null) return;
        _focused.IsFocused = true;
        UpdateHero(_focused);
        ScrollToFocused();
    }

    void UpdateHero(TileVm tile)
    {
        HeroTitle.Text = tile.Title;
        HeroSubtitle.Text = tile.Subtitle;
        HeroHint.Text = "A  Open      Start  Settings      " + (CanJump && _rows[tile.Row].Tiles.Count > 30
            ? "L1 / R1  Jump to another letter"
            : "In an app: mouse to the top, press PS / Home, or hold View + Start for the menu");
        HeroArt.Source = tile.Art;
        HeroBackdrop.Source = Blurred(tile.Art ?? tile.Banner ?? tile.Icon);
        var c = tile.Accent;
        GlowStop.Color = Color.FromArgb(0x60, c.R, c.G, c.B);
    }

    /// <summary>
    /// A tiny, blurred copy for behind everything. Stretched over the screen it looks the same as blurring the real
    /// picture, which the graphics chip would have to do again for every frame of every animation.
    /// </summary>
    static BitmapSource? Blurred(ImageSource? picture)
    {
        if (picture is not BitmapSource { PixelWidth: > 0 } full) return null;
        const int size = 48;
        double scale = (double)size / full.PixelWidth;
        var small = new FormatConvertedBitmap(new TransformedBitmap(full, new ScaleTransform(scale, scale)), PixelFormats.Pbgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        for (int pass = 0; pass < 3; pass++) // three passes look like a soft lens blur
            px = BoxBlur(BoxBlur(px, w, h, 1, w), h, w, w, 1);
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        result.Freeze();
        return result;

        // Averages every pixel with two on each side along a line. The steps are from pixel to pixel and from line to line.
        static byte[] BoxBlur(byte[] from, int length, int lines, int step, int lineStep)
        {
            var to = new byte[from.Length];
            for (int line = 0; line < lines; line++)
                for (int i = 0; i < length; i++)
                    for (int c = 0; c < 4; c++)
                    {
                        int sum = 0;
                        for (int k = -2; k <= 2; k++) sum += from[(line * lineStep + Math.Clamp(i + k, 0, length - 1) * step) * 4 + c];
                        to[(line * lineStep + i * step) * 4 + c] = (byte)(sum / 5);
                    }
            return to;
        }
    }

    /// <summary>Keeps the selected row at the top of the list and the selected tile on screen.</summary>
    void ScrollToFocused() => ScrollToFocused(retry: true);

    void ScrollToFocused(bool retry)
    {
        if (!_nav.HasSelection) return;
        if (RowsList.ItemContainerGenerator.ContainerFromIndex(_nav.Row) is not FrameworkElement rowContainer)
        {
            // The row hasn't been drawn yet; try once more after layout.
            if (retry) Dispatcher.InvokeAsync(() => ScrollToFocused(retry: false), DispatcherPriority.Loaded);
            return;
        }

        // Tiles off screen don't exist until scrolled to, so work out the position instead of asking the tile.
        if (FindChild<ScrollViewer>(rowContainer, "TileScroller") is { } scroller)
        {
            const double margin = 18, peek = 60; // the template's side margin, and how much of the neighbours to show
            var tile = _rows[_nav.Row].Tiles[_nav.Col];
            double left = _nav.Col * (tile.Width + 2 * margin) + margin - peek, right = left + tile.Width + 2 * peek;
            if (left < scroller.HorizontalOffset) scroller.ScrollToHorizontalOffset(Math.Max(0, left));
            else if (right > scroller.HorizontalOffset + scroller.ViewportWidth) scroller.ScrollToHorizontalOffset(right - scroller.ViewportWidth);
        }

        var top = rowContainer.TransformToAncestor(RowsList).Transform(new Point(0, 0)).Y;
        RowsScroller.ScrollToVerticalOffset(Math.Max(0, top));
    }

    static T? FindChild<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T fe && fe.Name == name) return fe;
            var deeper = FindChild<T>(child, name);
            if (deeper is not null) return deeper;
        }
        return null;
    }

    // ---------------------------------------------------------------- input

    void OnPadAction(PadAction action)
    {
        // The emulator reads the same controller, so every press would do something in both.
        if (IsEmulatorInFront()) return;

        // While the hidden menu is open over an app, the controller drives the menu.
        if (_overlay is { IsOpen: true, Sticky: true } && action != PadAction.Home)
        {
            _overlay.HandlePad(action);
            return;
        }

        // PS / Home button, or holding View + Start: works from anywhere.
        if (action == PadAction.Home)
        {
            HomePressed();
            return;
        }
        if (!IsActive) return;
        HideCursor();
        HandleAction(action);
    }

    /// <summary>
    /// Home (controller or Ctrl+Alt+Home): over an app or game it opens the hidden menu (or hides it again);
    /// anywhere else it just brings the couch back.
    /// </summary>
    void HomePressed()
    {
        if (_curtain || IsCouchInFront()) return;
        var s = _session;
        if (s is not null && _overlay is not null)
        {
            if (_overlay.IsOpen && _overlay.Sticky) _overlay.HideMenu();
            else OpenMenu();
            return;
        }
        ShowCouch();
    }

    /// <summary>Home on a TV remote goes straight to the couch, like on a TV. Without this, Windows opens a browser.</summary>
    void RemoteHomePressed()
    {
        if (_curtain || _presenting) return;
        if (!IsCouchInFront()) BackToCouch();
        else if (!_dialogOpen && !_busy) CloseSettings();
    }

    /// <summary>Opens the hidden menu over the app in front, until something is chosen.</summary>
    void OpenMenu()
    {
        if (_session is not { } s || _overlay is null) return;
        _overlay.ShowFor(s.Title, s.IsGame, sticky: true);
        _menuHasKeys = true; // it may have been open already, for the mouse
    }

    /// <summary>Whether a key should go to the couch instead of the app in front. Runs on the key hook's thread.</summary>
    bool TakeRemoteKey(int key)
    {
        if (_menuHasKeys)
        {
            PadAction? action = key switch
            {
                RemoteKeys.Up => PadAction.Up,
                RemoteKeys.Down => PadAction.Down,
                RemoteKeys.Enter => PadAction.Select,
                RemoteKeys.Back or RemoteKeys.Escape => PadAction.Back,
                RemoteKeys.Menu => PadAction.Menu,
                _ => null,
            };
            if (action is { } a) Dispatcher.InvokeAsync(() => { if (_overlay is { IsOpen: true }) _overlay.HandlePad(a); });
            return true;
        }
        if (key == RemoteKeys.Menu && _appInFront != 0 && AppWindows.Foreground() == (IntPtr)_appInFront)
        {
            Dispatcher.InvokeAsync(OpenMenu);
            return true;
        }
        return _navigator?.Take(key) ?? false;
    }

    void HandleAction(PadAction action)
    {
        if (_dialogOpen || _busy) return;

        if (SettingsOverlay.Visibility == Visibility.Visible)
        {
            HandleSettingsAction(action);
            return;
        }

        switch (action)
        {
            case PadAction.Up: Move(NavDirection.Up); break;
            case PadAction.Down: Move(NavDirection.Down); break;
            case PadAction.Left: Move(NavDirection.Left); break;
            case PadAction.Right: Move(NavDirection.Right); break;
            case PadAction.PreviousLetter: JumpLetter(forward: false); break;
            case PadAction.NextLetter: JumpLetter(forward: true); break;
            case PadAction.Select: if (_focused is not null) _ = ActivateAsync(_focused); break;
            case PadAction.Menu: OpenSettings(); break;
        }
    }

    void Move(NavDirection dir)
    {
        if (_nav.Move(dir)) ApplyFocus();
    }

    /// <summary>Games and the All apps row are in alphabetical order. The other rows aren't.</summary>
    bool CanJump => _focused?.Kind is TileKind.Game or TileKind.App;

    void JumpLetter(bool forward)
    {
        if (!CanJump) return;
        var titles = _rows[_nav.Row].Tiles.Select(t => t.Title).ToList();
        if (_nav.SetPosition(_nav.Row, NavModel.JumpLetter(titles, _nav.Col, forward))) ApplyFocus();
    }

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        PadAction? action = e.Key switch
        {
            Key.Up => PadAction.Up,
            Key.Down => PadAction.Down,
            Key.Left => PadAction.Left,
            Key.Right => PadAction.Right,
            Key.PageUp => PadAction.PreviousLetter,
            Key.PageDown => PadAction.NextLetter,
            Key.Enter or Key.Space => PadAction.Select,
            Key.Escape or Key.Back or Key.BrowserBack => PadAction.Back,
            Key.Apps or Key.F10 or Key.S => PadAction.Menu,
            _ => null,
        };
        if (action is null) return;
        e.Handled = true;
        HideCursor();
        HandleAction(action.Value);
    }

    void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        var dir = e.Delta > 0 ? PadAction.Up : PadAction.Down;
        if (SettingsOverlay.Visibility == Visibility.Visible) HandleSettingsAction(dir);
        else HandleAction(dir);
    }

    void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dialogOpen) return;
        if (Mouse.OverrideCursor is not null) Mouse.OverrideCursor = null;
        _cursorTimer.Stop();
        _cursorTimer.Start();
    }

    void HideCursor()
    {
        _cursorTimer.Stop();
        Mouse.OverrideCursor = Cursors.None;
    }

    void Tile_MouseEnter(object sender, MouseEventArgs e)
    {
        if (Mouse.OverrideCursor is not null) return; // ignore tiles sliding under a hidden cursor
        if ((sender as FrameworkElement)?.DataContext is TileVm t && _nav.SetPosition(t.Row, t.Col))
        {
            if (_focused is not null) _focused.IsFocused = false;
            _focused = t;
            t.IsFocused = true;
            UpdateHero(t);
        }
    }

    void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TileVm t && !_busy)
            _ = ActivateAsync(t);
    }

    void Gear_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => OpenSettings();

    // ---------------------------------------------------------------- launching

    async Task ActivateAsync(TileVm tile)
    {
        if (_launching) return;
        _launching = true;
        try
        {
            switch (tile.Kind)
            {
                case TileKind.Setup:
                    OpenSettings();
                    return;

                case TileKind.PinnedApp when tile.App is null:
                    ShowToast($"{tile.Title} isn't installed. Opening the Microsoft Store…");
                    Launcher.OpenStoreSearch(tile.Title);
                    return;

                case TileKind.Emulator when AppWindows.Find(tile.Target!) is var open && open != IntPtr.Zero:
                    await ReturnToEmulatorAsync(tile, open);
                    return;

                case TileKind.PinnedApp:
                case TileKind.App:
                case TileKind.Emulator:
                    await OpenAppAsync(tile.Title, tile.App!, forTv: tile.Kind == TileKind.PinnedApp);
                    return;

                case TileKind.Game:
                    var emulator = _config.FindEmulator(tile.System!.Emulator);
                    if (emulator is null || !File.Exists(emulator.ExePath))
                    {
                        ShowToast($"Choose where {emulator?.Name ?? tile.System.Emulator} is installed first.");
                        OpenSettings();
                        return;
                    }
                    if (!File.Exists(tile.Rom!.Path))
                    {
                        ShowToast("That game file is gone. Rescanning…");
                        await LoadContentAsync();
                        return;
                    }
                    await OpenGameAsync(emulator, tile.System, tile.Rom);
                    return;
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
            ShowToast($"Couldn't open {tile.Title}: {ex.Message}");
        }
        finally
        {
            _launching = false;
        }
    }

    /// <summary>
    /// Opens an app with the couch pinned on top, so its small first window and the jump to full screen
    /// happen out of sight. The app still has focus back there, which its full screen shortcut needs.
    /// </summary>
    async Task OpenAppAsync(string title, AppEntry app, bool forTv)
    {
        SetCurtain(true);
        try { await OpenAppBehindCouchAsync(title, app, forTv); }
        finally { SetCurtain(false); }
    }

    void SetCurtain(bool on)
    {
        _curtain = Topmost = on;
        AppWindows.SetSeeThrough(_hwnd, on);
    }

    /// <summary>Brings up the app if it's already running; otherwise starts it and waits for its window.</summary>
    async Task OpenAppBehindCouchAsync(string title, AppEntry app, bool forTv)
    {
        var target = Launcher.TargetFor(app);
        if (target is not null)
        {
            var existing = AppWindows.Find(target);
            if (existing != IntPtr.Zero)
            {
                var found = new LaunchSession
                {
                    Title = title, IsGame = false, ForTv = forTv, Target = target, Window = existing,
                    Process = AppWindows.TryGetProcess(AppWindows.GetAppProcessId(existing)),
                };
                _session = found;
                await PresentSessionAsync(found, RunningAppSettle);
                return;
            }
        }

        ShowToast($"Opening {title}…");
        var session = Launcher.LaunchApp(app);
        session.ForTv = forTv;
        _session = session;

        // The app may ask something or report a problem before it opens (Plex does when an update fails).
        bool steppedAside = false;
        void StepAside()
        {
            steppedAside = true;
            SetCurtain(false);
            WindowState = WindowState.Minimized;
        }

        var window = session.Target is not null
            ? await AppWindows.WaitForAsync(session.Target, LaunchTimeout, onMessageBox: () => Dispatcher.Invoke(StepAside))
            : await AppWindows.WaitForNewForegroundAsync(_hwnd, LaunchTimeout);
        if (!ReferenceEquals(_session, session)) return;
        if (window == IntPtr.Zero)
        {
            ShowToast($"{title} is taking a long time to open.");
            // Something else may be waiting for an answer behind the couch, such as a sign-in or update window.
            if (steppedAside && !AppWindows.IsMessageBoxInFront()) ShowCouch();
            else if (!IsCouchInFront()) WindowState = WindowState.Minimized;
            return;
        }

        session.Window = window;
        session.Process ??= AppWindows.TryGetProcess(AppWindows.GetAppProcessId(window));
        await PresentSessionAsync(session, NewAppSettle);
    }

    /// <summary>Brings up the game if it's already running; otherwise closes any other game and starts this one.</summary>
    async Task OpenGameAsync(EmulatorConfig emulator, GameSystem system, RomEntry rom)
    {
        if (_game is { } running && IsSessionAlive(running))
        {
            if (string.Equals(running.RomPath, rom.Path, StringComparison.OrdinalIgnoreCase))
            {
                _session = running;
                await PresentSessionAsync(running);
                return;
            }
        }

        // RetroArch needs the right core for the console. Get it the first time, before closing anything.
        var core = emulator.Arguments.Contains("{core}") ? RetroCores.PathFor(emulator.ExePath, system.Core) : "";
        if (core.Length > 0 && !File.Exists(core))
        {
            ShowToast($"Getting what {emulator.Name} needs for {system.Name} games. This happens once…");
            try { await _cores.DownloadAsync(system.Core, core); }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
            {
                App.Log(ex);
                ShowToast($"Couldn't download the {system.Name} core for {emulator.Name}. Check the internet connection and try again.");
                return;
            }
        }

        // One game at a time: close the other one first.
        if (_game is { } other && IsSessionAlive(other)) await CloseSessionAsync(other, showCouch: false);
        await CloseEmulatorAsync(emulator);

        ShowToast($"Starting {rom.DisplayTitle}…");
        var session = Launcher.LaunchGame(emulator, rom, core);
        _session = _game = session;

        var window = await AppWindows.WaitForAsync(session.Target!, LaunchTimeout, process: session.Process);
        if (!ReferenceEquals(_session, session)) return;
        if (window == IntPtr.Zero)
        {
            if (session.Process is { HasExited: true })
            {
                _session = null;
                ShowToast($"{emulator.Name} closed right away. Check its settings, or try {rom.DisplayTitle} in {emulator.Name} directly.");
            }
            return;
        }
        session.Window = window;
        await PresentSessionAsync(session);
    }

    /// <summary>
    /// Goes back to an emulator that's open, with or without a game. Not with the couch pinned on top like for
    /// other apps: Redream keeps its full screen window on top too, and the two together stall all of Windows.
    /// </summary>
    async Task ReturnToEmulatorAsync(TileVm tile, IntPtr window)
    {
        _session = _game is { } game && game.Window == window ? game : new LaunchSession
        {
            Title = tile.Title, IsGame = true, Target = tile.Target, Window = window,
            Process = AppWindows.TryGetProcess(AppWindows.GetAppProcessId(window)),
        };
        await PresentSessionAsync(_session);
    }

    /// <summary>Closes an emulator that's open without a game from here, or its window would be mistaken for the new game's.</summary>
    async Task CloseEmulatorAsync(EmulatorConfig emulator)
    {
        var target = new WindowTarget(null, emulator.ExePath);
        for (var open = AppWindows.Find(target); open != IntPtr.Zero; open = AppWindows.Find(target))
        {
            await CloseSessionAsync(new LaunchSession
            {
                Title = emulator.Name, IsGame = true, Target = target, Window = open,
                Process = AppWindows.TryGetProcess(AppWindows.GetAppProcessId(open)),
            }, showCouch: false);
            if (AppWindows.Exists(open)) return; // it wouldn't go
        }
    }

    /// <summary>Puts the app's window in front, full screen, and gets the couch out of the way.</summary>
    async Task PresentSessionAsync(LaunchSession session, TimeSpan settle = default)
    {
        _overlay?.HideMenu();
        _presenting = true;
        try
        {
            // Not left to the regular check: Redream can hold up Windows for seconds while it comes back.
            await UnmuteAsync(session.Target);
            await AppWindows.PresentAsync(session.Window,
                maximize: !session.IsGame,
                fullScreen: !session.IsGame && _config.FullScreenStoreApps);
            await Task.Delay(settle);
            if (ReferenceEquals(_session, session)) await AppWindows.LeaveInFrontAsync(session.Window, _hwnd);
        }
        finally { _presenting = false; }
    }

    /// <summary>Hidden menu: "Back to Andy's Couch". The app keeps running, minimized.</summary>
    void BackToCouch()
    {
        var s = _session;
        ShowCouch(); // first, so the desktop doesn't flash by in between
        if (s is not null && AppWindows.Exists(s.Window)) AppWindows.Minimize(s.Window);
    }

    /// <summary>Asks the app to close like its own X button would, and ends it if it doesn't.</summary>
    async Task CloseSessionAsync(LaunchSession session, bool showCouch = true)
    {
        _overlay?.HideMenu();
        if (ReferenceEquals(_session, session)) _session = null;

        if (showCouch) ShowCouch(); // first, so the desktop doesn't flash by while the app closes
        await UnmuteAsync(session.Target);
        if (AppWindows.Exists(session.Window)) AppWindows.RequestClose(session.Window);
        var deadline = DateTime.UtcNow + (session.IsGame ? TimeSpan.FromSeconds(4) : TimeSpan.FromSeconds(3));
        while (DateTime.UtcNow < deadline && IsSessionAlive(session))
            await Task.Delay(150);

        if (IsSessionAlive(session) && session.Process is { } p && MayEnd(session))
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        _ = UpdateOpenNotesAsync();
    }

    /// <summary>
    /// Whether an app that won't close can be ended. Web apps like Netflix live inside the user's Edge
    /// process, so without a window that proves otherwise, a Store app is left alone.
    /// </summary>
    static bool MayEnd(LaunchSession s) =>
        s.Target is null ||
        (AppWindows.Exists(s.Window) ? AppWindows.OwnsProcess(s.Window, s.Target) : s.Target.ExePath is not null);

    static bool IsSessionAlive(LaunchSession s)
    {
        if (s.Window != IntPtr.Zero) return AppWindows.Exists(s.Window);
        try { return s.Process is { HasExited: false }; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>An emulator is being played, also while the hidden menu shows over it (that never takes focus).</summary>
    bool IsEmulatorInFront()
    {
        var front = AppWindows.Foreground();
        if (front == _hwnd) return false;
        if (front == _overlayHwnd && _session is { } s) front = s.Window;
        return _config.Emulators.Any(e => e.ExePath.Length > 0 && AppWindows.Belongs(front, new WindowTarget(null, e.ExePath)));
    }

    bool IsRedream(LaunchSession session) => session.Target?.ExePath is { } exe &&
        string.Equals(_config.FindEmulator("redream")?.ExePath, exe, StringComparison.OrdinalIgnoreCase);

    bool IsCouchInFront()
    {
        if (WindowState == WindowState.Minimized) return false;
        var fg = AppWindows.Foreground();
        return fg == _hwnd || IsActive;
    }

    /// <summary>Restores the couch to full screen and puts it in front.</summary>
    void ShowCouch()
    {
        _overlay?.HideMenu();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Maximized;
        WindowFocus.Bring(_hwnd);
        Activate();
        _ = UpdateOpenNotesAsync();
    }

    /// <summary>
    /// Runs every 150 ms: notices when the app or game has closed (then shows the couch),
    /// follows apps that swap their splash window for a main window, and shows the hidden
    /// menu when the mouse is pushed to the top of the screen over a running app.
    /// </summary>
    void Watch_Tick(object? sender, EventArgs e)
    {
        var s = _session;
        bool atTop = AppWindows.CursorAtTopEdge();
        UpdateSound(s);
        var app = s is { IsGame: false } && !_presenting && !_curtain ? s.Window : IntPtr.Zero;
        Interlocked.Exchange(ref _appInFront, app);
        _navigator?.SetTarget(app != IntPtr.Zero && s!.ForTv && _config.ArrowsInApps && AppWindows.Foreground() == app && !AppWindows.HandlesArrows(app) ? app : IntPtr.Zero);
        _navigator?.SetVideoTarget(app != IntPtr.Zero && s!.ForTv && _config.FullScreenStoreApps && _config.FillScreenWithVideo &&
            AppWindows.Foreground() == app && AppWindows.IsWebApp(app) ? app : IntPtr.Zero);
        // Checked all the time because Redream goes back to the exact size whenever it's restored.
        if (s is not null && (s.IsGame || !_presenting) && IsRedream(s)) AppWindows.AvoidExactFullScreen(s.Window);
        // Wait until a window has finished going full screen: a second try would toggle it back.
        if (_presenting) return;
        if (s is null && TryPickUpNewWindow()) return;
        if (s is null || s.Window == IntPtr.Zero)
        {
            if (s is null && _overlay is { IsOpen: true }) _overlay.HideMenu();
            if (s is not null) LookForLateWindow(s);
            return;
        }

        if (!AppWindows.IsShown(s.Window))
        {
            // The window closed or hid itself. Apps often swap a splash window for the real one, so look again.
            var replacement = s.Target is null ? IntPtr.Zero : AppWindows.Find(s.Target);
            if (replacement != IntPtr.Zero)
            {
                s.Window = replacement;
                if (!IsCouchInFront()) _ = PresentSessionAsync(s);
            }
            else if (!AppWindows.Exists(s.Window))
            {
                _session = null;
                (_justClosed, _justClosedAt) = (s, DateTime.UtcNow);
                if (!IsCouchInFront()) ShowCouch();
                return;
            }
            else if (!s.IsGame && DateTime.UtcNow - (_hiddenSince ??= DateTime.UtcNow) > HiddenTooLong)
            {
                // It went to the notification area instead of closing. That's closed as far as the couch goes.
                _hiddenSince = null;
                _session = null;
                if (!IsCouchInFront()) ShowCouch();
                return;
            }
        }
        else _hiddenSince = null;

        if (IsCouchInFront() || _overlay is null)
        {
            if (_overlay is { IsOpen: true }) _overlay.HideMenu();
            return;
        }

        // Only pushing the mouse all the way to the top of the screen brings the menu down.
        if (atTop)
        {
            if (_overlay.IsOpen) _overlay.NoteMouseActivity();
            else _overlay.ShowFor(s.Title, s.IsGame, sticky: false);
        }
    }

    /// <summary>An app can take longer to open than the couch waits for it. Once its window is there, carry on as usual.</summary>
    void LookForLateWindow(LaunchSession s)
    {
        if (_launching || s.Target is null || DateTime.UtcNow < _nextLateLook) return;
        _nextLateLook = DateTime.UtcNow.AddSeconds(1);
        var window = AppWindows.Find(s.Target);
        if (window == IntPtr.Zero) return;
        s.Window = window;
        s.Process ??= AppWindows.TryGetProcess(AppWindows.GetAppProcessId(window));
        if (!IsCouchInFront()) _ = PresentSessionAsync(s);
    }

    /// <summary>
    /// Some apps (Apple Music on its first run) close their window and open a new one a moment later.
    /// The couch is already back by then, so when the new window comes to the front, carry on with it.
    /// </summary>
    bool TryPickUpNewWindow()
    {
        if (_justClosed is not { IsGame: false, Target: { } target } closed) return false;
        if (_launching || DateTime.UtcNow - _justClosedAt > TimeSpan.FromSeconds(10)) { _justClosed = null; return false; }

        var window = AppWindows.Foreground();
        if (window == _hwnd || !AppWindows.Belongs(window, target)) return false;
        _justClosed = null;
        closed.Window = window;
        _session = closed;
        _ = PresentSessionAsync(closed);
        return true;
    }

    /// <summary>
    /// Mutes the apps that aren't in front: right away when another window comes to the front, and once a
    /// second in case an app has only just started playing.
    /// </summary>
    void UpdateSound(LaunchSession? current)
    {
        if (!_audioUpdate.IsCompleted) return;
        var front = AppWindows.Foreground();
        if (front == _overlayHwnd && current is not null) front = current.Window; // the hidden menu sits on top of the app
        if (front == _audioFront && DateTime.UtcNow - _audioAt < TimeSpan.FromSeconds(1)) return;
        (_audioFront, _audioAt) = (front, DateTime.UtcNow);

        bool on = _config.MuteHiddenApps;
        var target = current?.Target;
        // Pinned apps count even if the couch didn't open them, or did before it was restarted.
        var pinned = _rows.SelectMany(row => row.Tiles).Where(t => t.Kind is TileKind.PinnedApp or TileKind.Emulator && t.Target is not null).Select(t => t.Target!).ToList();
        _audioUpdate = Task.Run(() =>
        {
            try
            {
                if (!on) { _audio.Release(); return; }
                if (target is not null) _audio.Track(target);
                var open = AppWindows.OpenApps();
                foreach (var p in pinned) if (AppWindows.IsIn(open, p)) _audio.Track(p);
                _audio.Update(front);
            }
            catch (Exception ex) { App.Log(ex); }
        });
    }

    /// <summary>Gives an app its sound back before it's closed or brought to the front.</summary>
    async Task UnmuteAsync(WindowTarget? target)
    {
        if (target is null || !_config.MuteHiddenApps) return;
        _audio.KeepAudible(target);
        while (!_audioUpdate.IsCompleted) await _audioUpdate;
        var front = AppWindows.Foreground();
        await (_audioUpdate = Task.Run(() =>
        {
            try { _audio.Update(front); }
            catch (Exception ex) { App.Log(ex); }
        }));
    }

    // ---------------------------------------------------------------- settings

    void OpenSettings()
    {
        BuildSettings();
        SettingsList.ItemsSource = null;
        SettingsList.ItemsSource = _settings;
        _settingsIndex = 0;
        SelectSetting(0);
        SettingsOverlay.Visibility = Visibility.Visible;
    }

    void CloseSettings() => SettingsOverlay.Visibility = Visibility.Collapsed;

    void BuildSettings()
    {
        _settings.Clear();

        foreach (var emu in _config.Emulators)
        {
            var item = new SettingsItem { Label = $"{emu.Name} program", Invoke = () => PickExeAsync(emu) };
            item.Value = DescribePath(emu.ExePath, $"Not set. Choose {emu.Name}.exe");
            _settings.Add(item);
        }

        _settings.Add(new SettingsItem
        {
            Label = "ROMs folder",
            Value = DescribePath(_config.RomFolder, "Not set. One folder for every system, with any subfolders"),
            Invoke = () => PickFolderAsync("Choose the folder your games are in", _config.RomFolder, f => _config.RomFolder = f),
        });
        // Systems that were given a folder of their own, by an older version or in the settings file.
        foreach (var system in _config.Systems.Where(s => s.RomFolder.Length > 0))
            _settings.Add(new SettingsItem
            {
                Label = $"{system.Name} games folder",
                Value = system.RomFolder,
                Invoke = () => PickFolderAsync($"Choose your {system.Name} games folder", system.RomFolder, f => system.RomFolder = f),
            });

        SettingsItem? artItem = null;
        artItem = new SettingsItem { Label = "Download missing box art", Invoke = () => DownloadArtAsync(artItem!) };
        artItem.Value = "From the libretro thumbnail collection";
        _settings.Add(artItem);

        _settings.Add(new SettingsItem
        {
            Label = "Rescan games and apps",
            Invoke = async () =>
            {
                CloseSettings();
                var found = await RescanAsync();
                LookForArtAgain(); // a cover may have been put next to a game
                ShowToast(found);
            },
        });

        _settings.Add(Toggle("Show the All apps row", () => _config.ShowAllApps, v => _config.ShowAllApps = v, reload: true));
        _settings.Add(Toggle("Start Andy's Couch with Windows", () => _config.LaunchAtLogin, v =>
        {
            SystemSettings.SetLaunchAtLogin(v, Environment.ProcessPath ?? "");
            _config.LaunchAtLogin = v;
        }));
        _settings.Add(Toggle("Full screen for apps", () => _config.FullScreenStoreApps, v => _config.FullScreenStoreApps = v));
        _settings.Add(Toggle("Hide the scroll bar while a video plays", () => _config.FillScreenWithVideo, v => _config.FillScreenWithVideo = v));
        _settings.Add(Toggle("Remote arrows move a highlight in apps", () => _config.ArrowsInApps, v => _config.ArrowsInApps = v));
        _settings.Add(Toggle("Mute apps that aren't in front", () => _config.MuteHiddenApps, v => _config.MuteHiddenApps = v));
        _settings.Add(Toggle("Auto-hide the taskbar", () => _config.AutoHideTaskbar, v =>
        {
            SystemSettings.SetTaskbarAutoHide(v);
            _config.AutoHideTaskbar = v;
        }));

        SettingsItem? updateItem = null;
        updateItem = new SettingsItem { Label = "Check for updates", Invoke = () => CheckForUpdatesAsync(updateItem!) };
        updateItem.Value = _pendingUpdate is { } pending && pending.Build > CurrentBuild
            ? $"Build {pending.Build} is ready. Select to install"
            : CurrentBuild > 0 ? $"You have build {CurrentBuild}" : "Development build";
        _settings.Add(updateItem);
        _settings.Add(Toggle("Check for updates when the couch starts", () => _config.CheckForUpdatesOnStart, v => _config.CheckForUpdatesOnStart = v));

        _settings.Add(new SettingsItem { Label = "Exit Andy's Couch", Invoke = () => { Close(); return Task.CompletedTask; } });
        _settings.Add(new SettingsItem { Label = "Close settings", Invoke = () => { CloseSettings(); return Task.CompletedTask; } });
    }

    // ---------------------------------------------------------------- updates

    /// <summary>The build number GitHub stamped on this exe (1.0.N), or 0 for a copy built by hand.</summary>
    static int CurrentBuild => Math.Max(0, System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.Build ?? 0);

    /// <summary>On start: look for a newer version quietly, and mention it if there is one.</summary>
    async Task CheckForUpdatesQuietlyAsync()
    {
        _ = Updater.CleanupAsync(Environment.ProcessPath ?? "");
        if (!_config.CheckForUpdatesOnStart) return;
        try
        {
            var latest = await _updater.GetLatestAsync(_config.UpdateRepo);
            if (latest is not null && latest.Build > CurrentBuild)
            {
                _pendingUpdate = latest;
                ShowToast($"A new version (build {latest.Build}) is ready. Open Settings → Check for updates to install it.");
            }
        }
        catch (Exception ex) { App.Log(ex); } // offline: try again next start
    }

    /// <summary>
    /// First select: check GitHub. If there's a newer build, the next select downloads it,
    /// swaps it in for this exe and restarts the couch.
    /// </summary>
    async Task CheckForUpdatesAsync(SettingsItem item)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_pendingUpdate is not { } release || release.Build <= CurrentBuild)
            {
                item.Value = "Checking GitHub…";
                var latest = await _updater.GetLatestAsync(_config.UpdateRepo);
                if (latest is null)
                {
                    item.Value = "No releases found. Is the GitHub repo public?";
                    return;
                }
                if (latest.Build <= CurrentBuild)
                {
                    item.Value = $"You're up to date (build {CurrentBuild})";
                    return;
                }
                _pendingUpdate = latest;
                item.Value = CurrentBuild > 0
                    ? $"Build {latest.Build} is ready (you have {CurrentBuild}). Select to install"
                    : $"Build {latest.Build} is ready. Select to install";
                return;
            }

            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                item.Value = "Can't update this copy. Download the exe from GitHub instead.";
                return;
            }

            item.Value = $"Downloading build {release.Build}…";
            var progress = new Progress<int>(p => item.Value = $"Downloading build {release.Build}… {p}%");
            var downloaded = await _updater.DownloadAsync(release, exe, progress);
            Updater.Swap(exe, downloaded);

            item.Value = "Restarting…";
            _store.Save(_config);
            // The new copy waits for this one to close before it takes over.
            Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) ?? "" });
            Application.Current.Shutdown();
        }
        catch (UnauthorizedAccessException)
        {
            item.Value = "Windows won't let the couch replace itself here. Move AndysCouch.exe to a folder like Documents.";
        }
        catch (System.Net.Http.HttpRequestException)
        {
            item.Value = "Couldn't reach GitHub. Check the internet connection.";
        }
        catch (Exception ex)
        {
            App.Log(ex);
            item.Value = $"Update failed: {ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    SettingsItem Toggle(string label, Func<bool> get, Action<bool> set, bool reload = false)
    {
        SettingsItem? item = null;
        item = new SettingsItem
        {
            Label = label,
            Invoke = async () =>
            {
                set(!get());
                _store.Save(_config);
                item!.Value = get() ? "On" : "Off";
                if (reload) await LoadContentAsync();
            },
        };
        item.Value = get() ? "On" : "Off";
        return item;
    }

    static string DescribePath(string path, string whenEmpty) =>
        string.IsNullOrWhiteSpace(path) ? whenEmpty : path;

    void HandleSettingsAction(PadAction action)
    {
        if (_dialogOpen || _busy) return;
        switch (action)
        {
            case PadAction.Up: SelectSetting(_settingsIndex - 1); break;
            case PadAction.Down: SelectSetting(_settingsIndex + 1); break;
            case PadAction.Select: _ = InvokeSettingAsync(_settings[_settingsIndex]); break;
            case PadAction.Back:
            case PadAction.Menu: CloseSettings(); break;
        }
    }

    void SelectSetting(int index)
    {
        if (_settings.Count == 0) return;
        index = Math.Clamp(index, 0, _settings.Count - 1);
        for (int i = 0; i < _settings.Count; i++) _settings[i].IsSelected = i == index;
        _settingsIndex = index;
        Dispatcher.InvokeAsync(() =>
        {
            if (SettingsList.ItemContainerGenerator.ContainerFromIndex(_settingsIndex) is FrameworkElement fe)
                fe.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    void SettingsItem_MouseEnter(object sender, MouseEventArgs e)
    {
        if (Mouse.OverrideCursor is not null) return; // ignore items sliding under a hidden cursor
        if ((sender as FrameworkElement)?.DataContext is SettingsItem item)
            SelectSetting(_settings.IndexOf(item));
    }

    void SettingsItem_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SettingsItem item && !_dialogOpen && !_busy)
            _ = InvokeSettingAsync(item);
    }

    async Task InvokeSettingAsync(SettingsItem item)
    {
        try { await item.Invoke(); }
        catch (Exception ex)
        {
            App.Log(ex);
            ShowToast($"That didn't work: {ex.Message}");
        }
    }

    async Task PickExeAsync(EmulatorConfig emu)
    {
        var dlg = new OpenFileDialog
        {
            Title = $"Where is {emu.Name}? Choose its .exe file",
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
        };
        var dir = System.IO.Path.GetDirectoryName(emu.ExePath);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;

        if (ShowDialogSafely(() => dlg.ShowDialog(this)) == true)
        {
            emu.ExePath = dlg.FileName;
            _store.Save(_config);
            RefreshSettingsValues();
            ShowToast($"{emu.Name} is set.");
            await ShowRowsAsync(BuildRows()); // it has a tile now
        }
    }

    async Task PickFolderAsync(string title, string current, Action<string> set)
    {
        var dlg = new OpenFolderDialog { Title = title };
        if (Directory.Exists(current)) dlg.InitialDirectory = current;

        if (ShowDialogSafely(() => dlg.ShowDialog(this)) == true)
        {
            set(dlg.FolderName);
            _store.Save(_config);
            RefreshSettingsValues();
            ShowToast("Looking for games…");
            ShowToast(await RescanAsync());
        }
    }

    /// <summary>Reloads the home screen and says how many games there are for each system.</summary>
    async Task<string> RescanAsync()
    {
        await LoadContentAsync();
        var found = _config.Systems.Select(s => (s.Name, _scan.Games.GetValueOrDefault(s.Id)?.Count ?? 0)).Where(x => x.Item2 > 0)
            .Select(x => $"{x.Item2} {x.Name}").ToList();
        var message = found.Count == 0 ? "No games found in your ROMs folder." : $"Games found: {string.Join(", ", found)}.";
        return _scan.Packed.Count == 0 ? message : $"{message} {DescribePacked(_scan.Packed)}";
    }

    bool? ShowDialogSafely(Func<bool?> show)
    {
        _dialogOpen = true;
        _cursorTimer.Stop();
        Mouse.OverrideCursor = null;
        try { return show(); }
        finally
        {
            _dialogOpen = false;
            _cursorTimer.Start();
        }
    }

    void RefreshSettingsValues()
    {
        int keep = _settingsIndex;
        BuildSettings();
        SettingsList.ItemsSource = null;
        SettingsList.ItemsSource = _settings;
        SelectSetting(keep);
    }

    async Task DownloadArtAsync(SettingsItem item)
    {
        if (_busy) return;
        _busy = true;
        int total = 0;
        var failed = new List<string>();
        try
        {
            foreach (var system in _config.Systems)
            {
                if (!_scan.Games.TryGetValue(system.Id, out var roms) || roms.Count == 0) continue;
                item.Value = $"{system.Name}: looking up names…";
                var progress = new Progress<(int done, int total)>(p => item.Value = $"{system.Name}: {p.done} of {p.total}");
                try { total += await _boxArt.DownloadMissingAsync(system, roms, progress, CancellationToken.None); }
                catch (Exception ex) when (ex is TaskCanceledException or System.Net.Http.HttpRequestException { StatusCode: null })
                {
                    App.Log(ex);
                    item.Value = "Couldn't reach GitHub. Check the internet connection.";
                    return;
                }
                catch (Exception ex)
                {
                    // One system's collection being unavailable says nothing about the others.
                    App.Log(ex);
                    failed.Add(system.Name);
                }
            }
            var added = total == 0 ? "No new box art found" : $"Added box art for {total} games";
            item.Value = failed.Count == 0 ? added : $"{added}. Couldn't get it for {string.Join(", ", failed)}";
        }
        finally
        {
            _busy = false;
            if (total > 0) LookForArtAgain();
        }
    }

    /// <summary>Looks once more for the box art of every game that has none.</summary>
    void LookForArtAgain()
    {
        foreach (var t in _rows.SelectMany(r => r.Tiles).Where(t => t.Kind == TileKind.Game && !_withArt.Contains(t))) t.ResetArt();
        if (_focused is not null) UpdateHero(_focused);
    }

    // ---------------------------------------------------------------- toast

    void ShowToast(string text)
    {
        ToastText.Text = text;
        FadeToast(1);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    void FadeToast(double to) =>
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(180)));
}
