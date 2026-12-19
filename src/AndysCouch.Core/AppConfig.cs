namespace AndysCouch.Core;

/// <summary>Everything Andy's Couch remembers between runs. Saved as JSON in %AppData%\AndysCouch\config.json.</summary>
public sealed class AppConfig
{
    public List<PinnedApp> PinnedApps { get; set; } = new();
    /// <summary>Which default pins this config has been offered, so new ones are added once and stay gone if removed.</summary>
    public int PinnedAppsVersion { get; set; }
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

    const int CurrentPinnedAppsVersion = 3;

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
            new EmulatorConfig { Id = "dolphin", Name = "Dolphin", Arguments = "-b -C Dolphin.Interface.ConfirmStop=False -C Dolphin.Display.Fullscreen=True -e \"{rom}\"" },
            new EmulatorConfig { Id = "redream", Name = "Redream", Arguments = "\"{rom}\"" },
        },
        Systems =
        {
            new GameSystem
            {
                Id = "gamecube", Name = "GameCube", Emulator = "dolphin",
                Extensions = { ".iso", ".gcm", ".rvz", ".ciso", ".gcz" },
                LibretroRepo = "Nintendo_-_GameCube", ArtAspect = 0.71, Color = "#5A4FCF",
            },
            new GameSystem
            {
                Id = "wii", Name = "Wii", Emulator = "dolphin",
                Extensions = { ".iso", ".rvz", ".wbfs", ".wia", ".gcz", ".ciso" },
                LibretroRepo = "Nintendo_-_Wii", ArtAspect = 0.71, Color = "#2B9BD6",
            },
            new GameSystem
            {
                Id = "dreamcast", Name = "Dreamcast", Emulator = "redream",
                Extensions = { ".gdi", ".cdi", ".chd" },
                LibretroRepo = "Sega_-_Dreamcast", ArtAspect = 1.0, Color = "#E2631C",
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
        foreach (var p in PinnedApps) { p.Match ??= new(); p.Exclude ??= new(); if (p.Match.Count == 0) p.Match.Add(p.Name); }
        foreach (var s in Systems) s.Extensions ??= new();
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
    /// <summary>Command-line arguments. {rom} is replaced with the full game path.</summary>
    public string Arguments { get; set; } = "\"{rom}\"";
}

public sealed class GameSystem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Emulator { get; set; } = "";
    public string RomFolder { get; set; } = "";
    public List<string> Extensions { get; set; } = new();
    /// <summary>libretro-thumbnails repository used for box art downloads.</summary>
    public string LibretroRepo { get; set; } = "";
    /// <summary>Box art width / height.</summary>
    public double ArtAspect { get; set; } = 0.71;
    public string Color { get; set; } = "#2A2D36";
}
