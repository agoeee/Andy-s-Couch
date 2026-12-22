namespace AndysCouch.Core;

/// <summary>Everything Andy's Couch remembers between runs. Saved as JSON in %AppData%\AndysCouch\config.json.</summary>
public sealed class AppConfig
{
    public List<PinnedApp> PinnedApps { get; set; } = new();
    /// <summary>Which default pins this config has been offered, so new ones are added once and stay gone if removed.</summary>
    public int PinnedAppsVersion { get; set; }
    /// <summary>One folder with the games for every system, in any subfolders.</summary>
    public string RomFolder { get; set; } = "";
    /// <summary>Which changes to the default game settings this config already has.</summary>
    public int GamesVersion { get; set; }
    public List<EmulatorConfig> Emulators { get; set; } = new();
    public List<GameSystem> Systems { get; set; } = new();
    public bool ShowAllApps { get; set; } = true;
    public bool LaunchAtLogin { get; set; }
    public bool AutoHideTaskbar { get; set; }
    /// <summary>Open every app borderless and full screen, not just maximized. (The name is from when it covered only Store apps.)</summary>
    public bool FullScreenStoreApps { get; set; } = true;
    /// <summary>GitHub "owner/repo" whose Releases hold new versions of AndysCouch.exe.</summary>
    public string UpdateRepo { get; set; } = "agoeee/Andy-s-Couch";
    /// <summary>Look for a new version each time the couch starts, and say so if there is one.</summary>
    public bool CheckForUpdatesOnStart { get; set; } = true;
    /// <summary>Silence apps and games that are open but not in front.</summary>
    public bool MuteHiddenApps { get; set; } = true;
    /// <summary>Let a TV remote's arrow keys move a highlight in the pinned apps, which are made for a mouse.</summary>
    public bool ArrowsInApps { get; set; } = true;
    /// <summary>Switch a web app's video player to its own full screen, which hides the page's scroll bar.</summary>
    public bool FillScreenWithVideo { get; set; } = true;

    const int CurrentPinnedAppsVersion = 3;
    const int CurrentGamesVersion = 2;

    /// <summary>Pins that joined the defaults after the first release: since which version, and which pin they go after.</summary>
    static readonly (int version, string name, string after)[] LaterPins =
    {
        (1, "Prime Video", "Disney+"),
        (2, "YouTube", "Plex"),
        (2, "Apple Music", "YouTube"),
        (3, "Fubo", "YouTube"),
    };

    public static AppConfig CreateDefault() => new()
    {
        PinnedAppsVersion = CurrentPinnedAppsVersion,
        GamesVersion = CurrentGamesVersion,
        PinnedApps =
        {
            new PinnedApp { Name = "Netflix", Match = { "Netflix" }, Color = "#E50914" },
            new PinnedApp { Name = "Disney+", Match = { "Disney+", "Disney Plus" }, Color = "#0E2C8E" },
            new PinnedApp { Name = "Prime Video", Match = { "Prime Video", "Amazon Prime Video" }, Color = "#1A98FF" },
            new PinnedApp { Name = "Plex", Match = { "Plex", "Plex HTPC" }, Exclude = { "Media Server", "Plexamp" }, Color = "#E5A00D" },
            new PinnedApp { Name = "YouTube", Match = { "YouTube" }, Exclude = { "Music", "Kids" }, Url = "https://www.youtube.com/", Color = "#FF0033" },
            new PinnedApp { Name = "Fubo", Match = { "Fubo", "fuboTV" }, Url = "https://www.fubo.tv/", Color = "#E64A19" },
            new PinnedApp { Name = "Apple Music", Match = { "Apple Music" }, Color = "#FA2D48" },
        },
        Emulators =
        {
            new EmulatorConfig { Id = "dolphin", Name = "Dolphin", Arguments = "-b -C Dolphin.Interface.ConfirmStop=False -C Dolphin.Display.Fullscreen=True -C Graphics.Settings.BorderlessFullscreen=True -e \"{rom}\"" },
            new EmulatorConfig { Id = "redream", Name = "Redream", Arguments = "--mode=\"borderless fullscreen\" \"{rom}\"" },
            new EmulatorConfig { Id = "retroarch", Name = "RetroArch", Arguments = "-f -L \"{core}\" \"{rom}\"" },
        },
        Systems =
        {
            new GameSystem
            {
                Id = "gamecube", Name = "GameCube", Emulator = "dolphin",
                Extensions = { ".iso", ".gcm", ".rvz", ".wia", ".ciso", ".gcz", ".tgc" },
                LibretroRepo = "Nintendo_-_GameCube", ArtAspect = 0.71, Color = "#5A4FCF",
            },
            new GameSystem
            {
                Id = "wii", Name = "Wii", Emulator = "dolphin",
                Extensions = { ".iso", ".rvz", ".wbfs", ".wia", ".gcz", ".ciso", ".wad" },
                LibretroRepo = "Nintendo_-_Wii", ArtAspect = 0.71, Color = "#2B9BD6",
            },
            new GameSystem
            {
                Id = "dreamcast", Name = "Dreamcast", Emulator = "redream",
                Extensions = { ".gdi", ".cdi", ".chd", ".cue" },
                LibretroRepo = "Sega_-_Dreamcast", ArtAspect = 1.0, Color = "#E2631C",
            },
            new GameSystem
            {
                Id = "nes", Name = "NES", Emulator = "retroarch", Core = "nestopia",
                Extensions = { ".nes", ".unf", ".unif" },
                LibretroRepo = "Nintendo_-_Nintendo_Entertainment_System", ArtAspect = 0.72, Color = "#C4302B",
            },
            new GameSystem
            {
                Id = "snes", Name = "SNES", Emulator = "retroarch", Core = "snes9x",
                Extensions = { ".sfc", ".smc" },
                LibretroRepo = "Nintendo_-_Super_Nintendo_Entertainment_System", ArtAspect = 1.37, Color = "#7B68C8",
            },
            new GameSystem
            {
                Id = "genesis", Name = "Genesis", Emulator = "retroarch", Core = "genesis_plus_gx",
                Extensions = { ".md", ".gen", ".smd", ".bin" },
                LibretroRepo = "Sega_-_Mega_Drive_-_Genesis", ArtAspect = 0.71, Color = "#3C5A8C",
            },
            new GameSystem
            {
                Id = "n64", Name = "Nintendo 64", Emulator = "retroarch", Core = "mupen64plus_next",
                Extensions = { ".z64", ".n64", ".v64" },
                LibretroRepo = "Nintendo_-_Nintendo_64", ArtAspect = 1.37, Color = "#2E8B57",
            },
            new GameSystem
            {
                Id = "gb", Name = "Game Boy", Emulator = "retroarch", Core = "gambatte",
                Extensions = { ".gb" },
                LibretroRepo = "Nintendo_-_Game_Boy", ArtAspect = 1.0, Color = "#8A9A3B",
            },
            new GameSystem
            {
                Id = "gbc", Name = "Game Boy Color", Emulator = "retroarch", Core = "gambatte",
                Extensions = { ".gbc" },
                LibretroRepo = "Nintendo_-_Game_Boy_Color", ArtAspect = 1.0, Color = "#B0388F",
            },
            new GameSystem
            {
                Id = "gba", Name = "Game Boy Advance", Emulator = "retroarch", Core = "mgba",
                Extensions = { ".gba" },
                LibretroRepo = "Nintendo_-_Game_Boy_Advance", ArtAspect = 1.0, Color = "#4B3F9E",
            },
            new GameSystem
            {
                Id = "mastersystem", Name = "Master System", Emulator = "retroarch", Core = "genesis_plus_gx",
                Extensions = { ".sms" },
                LibretroRepo = "Sega_-_Master_System_-_Mark_III", ArtAspect = 0.71, Color = "#B23A48",
            },
            new GameSystem
            {
                Id = "gamegear", Name = "Game Gear", Emulator = "retroarch", Core = "genesis_plus_gx",
                Extensions = { ".gg" },
                LibretroRepo = "Sega_-_Game_Gear", ArtAspect = 0.71, Color = "#2F7F8F",
            },
        },
    };

    /// <summary>Fills anything missing from an older or hand-edited config with the defaults.</summary>
    public void FillMissingFromDefaults()
    {
        var d = CreateDefault();
        PinnedApps ??= new();
        Emulators ??= new();
        Systems ??= new();
        PinnedApps.RemoveAll(p => p is null);
        Emulators.RemoveAll(e => e is null);
        Systems.RemoveAll(s => s is null);
        FillMissingText();
        GiveSystemsTheirOwnIds();
        if (PinnedApps.Count == 0) PinnedApps.AddRange(d.PinnedApps);
        else
            foreach (var (version, name, after) in LaterPins)
            {
                if (PinnedAppsVersion >= version || PinnedApps.Any(p => p.Name.Contains(name, StringComparison.OrdinalIgnoreCase))) continue;
                int i = PinnedApps.FindIndex(p => p.Name == after);
                PinnedApps.Insert(i < 0 ? PinnedApps.Count : i + 1, d.PinnedApps.Single(p => p.Name == name));
            }
        PinnedAppsVersion = CurrentPinnedAppsVersion;
        foreach (var e in d.Emulators)
            if (!Emulators.Any(x => string.Equals(x.Id, e.Id, StringComparison.OrdinalIgnoreCase)))
                Emulators.Add(e);
        foreach (var s in d.Systems)
            if (!Systems.Any(x => string.Equals(x.Id, s.Id, StringComparison.OrdinalIgnoreCase)))
                Systems.Add(s);
        foreach (var p in PinnedApps) if (p.Match.Count == 0) p.Match.Add(p.Name);
        if (GamesVersion < 1) ShareOneRomFolder(d);
        if (GamesVersion < 2)
        {
            var genesis = Systems.First(s => string.Equals(s.Id, "genesis", StringComparison.OrdinalIgnoreCase));
            if (!genesis.Extensions.Contains(".bin", StringComparer.OrdinalIgnoreCase)) genesis.Extensions.Add(".bin");
        }
        GamesVersion = CurrentGamesVersion;
    }

    /// <summary>A hand-edited file can say null where text or a list belongs, which would stop the couch from starting.</summary>
    void FillMissingText()
    {
        RomFolder ??= "";
        UpdateRepo ??= "";
        foreach (var p in PinnedApps)
        {
            (p.Name, p.Url, p.Color) = (p.Name ?? "", p.Url ?? "", p.Color ?? "");
            (p.Match, p.Exclude) = (WithoutNulls(p.Match), WithoutNulls(p.Exclude));
        }
        foreach (var e in Emulators)
            (e.Id, e.Name, e.ExePath, e.Arguments) = (e.Id ?? "", e.Name ?? "", e.ExePath ?? "", e.Arguments ?? "");
        foreach (var s in Systems)
        {
            (s.Id, s.Name, s.Emulator, s.Core) = (s.Id ?? "", s.Name ?? "", s.Emulator ?? "", s.Core ?? "");
            (s.RomFolder, s.LibretroRepo, s.Color) = (s.RomFolder ?? "", s.LibretroRepo ?? "", s.Color ?? "");
            s.Extensions = WithoutNulls(s.Extensions);
        }

        static List<string> WithoutNulls(List<string>? list) => list?.Where(x => x is not null).ToList() ?? new();
    }

    /// <summary>
    /// Older versions had a folder for each system. If those sit side by side, the folder they're in becomes the
    /// shared one; otherwise they stay as they are.
    /// </summary>
    void ShareOneRomFolder(AppConfig defaults)
    {
        var builtIn = new List<GameSystem>();
        foreach (var d in defaults.Systems)
        {
            var mine = Systems.First(s => string.Equals(s.Id, d.Id, StringComparison.OrdinalIgnoreCase));
            builtIn.Add(mine);
            mine.Extensions.AddRange(d.Extensions.Except(mine.Extensions, StringComparer.OrdinalIgnoreCase).ToList());
        }
        foreach (var d in defaults.Emulators)
        {
            var mine = FindEmulator(d.Id)!;
            // Only if they're still the old defaults.
            if (mine.Arguments is "\"{rom}\"" or "-b -C Dolphin.Interface.ConfirmStop=False -C Dolphin.Display.Fullscreen=True -e \"{rom}\"")
                mine.Arguments = d.Arguments;
        }

        if (RomFolder.Length > 0) return;
        var folders = builtIn.Select(s => Path.TrimEndingDirectorySeparator(s.RomFolder)).Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (folders.Count == 0) return;
        var shared = folders[0];
        if (folders.Count > 1)
        {
            var parents = folders.Select(f => Path.GetDirectoryName(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // Not a whole drive: that would mean searching everything on it.
            if (parents.Count != 1 || parents[0] is not { } parent || Path.GetDirectoryName(parent) is null) return;
            shared = parent;
        }
        RomFolder = shared;
        foreach (var s in builtIn) s.RomFolder = "";
    }

    /// <summary>Games are kept by system ID, so a second system with the same one (easily made by copying a block by hand) gets a number.</summary>
    void GiveSystemsTheirOwnIds()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Systems)
        {
            var id = string.IsNullOrWhiteSpace(s.Id) ? "system" : s.Id;
            s.Id = id;
            for (int n = 2; !used.Add(s.Id); n++) s.Id = $"{id}-{n}";
        }
    }

    public EmulatorConfig? FindEmulator(string id) =>
        Emulators.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
}

public sealed class PinnedApp
{
    public string Name { get; set; } = "";
    /// <summary>Installed app names to look for, best first.</summary>
    public List<string> Match { get; set; } = new();
    /// <summary>Skip installed apps whose name contains any of these.</summary>
    public List<string> Exclude { get; set; } = new();
    /// <summary>Optional website to open in its own Edge window when no installed app matches.</summary>
    public string Url { get; set; } = "";
    public string Color { get; set; } = "#2A2D36";
}

public sealed class EmulatorConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ExePath { get; set; } = "";
    /// <summary>Command-line arguments. {rom} is replaced with the full game path, {core} with the RetroArch core.</summary>
    public string Arguments { get; set; } = "\"{rom}\"";
}

public sealed class GameSystem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Emulator { get; set; } = "";
    /// <summary>For RetroArch: the core that runs this system, such as "snes9x".</summary>
    public string Core { get; set; } = "";
    /// <summary>Optional folder just for this system, on top of the shared one.</summary>
    public string RomFolder { get; set; } = "";
    public List<string> Extensions { get; set; } = new();
    /// <summary>libretro-thumbnails repository used for box art downloads.</summary>
    public string LibretroRepo { get; set; } = "";
    /// <summary>Box art width / height.</summary>
    public double ArtAspect { get; set; } = 0.71;
    public string Color { get; set; } = "#2A2D36";
}
