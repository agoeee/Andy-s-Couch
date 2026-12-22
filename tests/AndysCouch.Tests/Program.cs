using AndysCouch.Core;

// Small self-contained test runner: `dotnet run --project tests/AndysCouch.Tests`
int passed = 0, failed = 0;

void Eq<T>(T expected, T actual, string name)
{
    if (EqualityComparer<T>.Default.Equals(expected, actual)) { passed++; return; }
    failed++;
    Console.WriteLine($"FAIL {name}: expected <{expected}> got <{actual}>");
}

void SeqEq<T>(IEnumerable<T> expected, IEnumerable<T> actual, string name) =>
    Eq(string.Join(",", expected), string.Join(",", actual), name);

// ---------- TitleCleaner ----------
Eq("The Legend of Zelda - The Wind Waker", TitleCleaner.Display("Legend of Zelda, The - The Wind Waker (USA) [!]"), "article + tags");
Eq("Super Smash Bros. Melee", TitleCleaner.Display("Super Smash Bros. Melee (USA) (En,Ja) (Rev 2)"), "multi tags");
Eq("Sonic Adventure 2", TitleCleaner.Display("Sonic_Adventure_2"), "underscores");
Eq("Mario Kart Wii", TitleCleaner.Display("Mario Kart Wii"), "plain");
Eq("supersmashbrosmelee", TitleCleaner.MatchKey("Super Smash Bros. Melee (USA)"), "match key");
Eq(TitleCleaner.MatchKey("Ratchet & Clank"), TitleCleaner.MatchKey("Ratchet and Clank"), "ampersand");
SeqEq(new[] { "USA", "En,Ja", "Rev 2" }, TitleCleaner.Tags("Super Smash Bros. Melee (USA) (En,Ja) (Rev 2)"), "tags");
Eq("Shenmue (USA) (Disc 1)", TitleCleaner.SourceName(Path.Combine("roms", "Shenmue (USA) (Disc 1)", "disc.gdi")), "gdi uses folder");
Eq("Crazy Taxi (USA)", TitleCleaner.SourceName(Path.Combine("roms", "Crazy Taxi (USA).chd")), "chd uses file");

// ---------- BoxArtMatcher ----------
var art = new HashSet<string>
{
    "Super Smash Bros. Melee (USA) (En,Ja) (Rev 2)",
    "Super Smash Bros. Melee (Europe) (En,Fr,De,Es,It)",
    "Super Smash Bros. Melee (Japan)",
    "Legend of Zelda, The - The Wind Waker (USA, Canada)",
    "Legend of Zelda, The - The Wind Waker (Japan)",
    "Ratchet _ Clank (USA)",
    "Metroid Prime (USA) (Demo)",
    "Metroid Prime (USA)",
};
Eq("Super Smash Bros. Melee (USA) (En,Ja) (Rev 2)", BoxArtMatcher.FindBest("Super Smash Bros. Melee (USA) (En,Ja) (Rev 2)", art), "exact");
Eq("Super Smash Bros. Melee (USA) (En,Ja) (Rev 2)", BoxArtMatcher.FindBest("Super Smash Bros Melee", art), "fuzzy prefers USA");
Eq("Super Smash Bros. Melee (Europe) (En,Fr,De,Es,It)", BoxArtMatcher.FindBest("Super Smash Bros. Melee (Europe)", art), "keeps user's region");
Eq("Legend of Zelda, The - The Wind Waker (USA, Canada)", BoxArtMatcher.FindBest("The Legend of Zelda - The Wind Waker", art), "article swap");
Eq("Ratchet _ Clank (USA)", BoxArtMatcher.FindBest("Ratchet & Clank (USA)", art), "libretro & -> _");
Eq("Metroid Prime (USA)", BoxArtMatcher.FindBest("Metroid Prime", art), "avoid demo");
Eq<string?>(null, BoxArtMatcher.FindBest("Wave Race - Blue Storm", art), "no match");

// ---------- NavModel ----------
var nav = new NavModel();
nav.SetRows(new[] { 3, 0, 5, 2 }, new int[4], 0);
Eq((0, 0), (nav.Row, nav.Col), "start");
nav.Move(NavDirection.Right); nav.Move(NavDirection.Right);
Eq(false, nav.Move(NavDirection.Right), "right edge stops");
Eq((0, 2), (nav.Row, nav.Col), "at end of row 0");
nav.Move(NavDirection.Down);
Eq((2, 0), (nav.Row, nav.Col), "skips empty row, uses remembered col");
nav.Move(NavDirection.Right); nav.Move(NavDirection.Right); nav.Move(NavDirection.Right);
nav.Move(NavDirection.Up);
Eq((0, 2), (nav.Row, nav.Col), "up returns to remembered col");
nav.Move(NavDirection.Down);
Eq((2, 3), (nav.Row, nav.Col), "down returns to remembered col");
nav.Move(NavDirection.Down);
Eq((3, 0), (nav.Row, nav.Col), "last row");
Eq(false, nav.Move(NavDirection.Down), "bottom stops");
nav.SetRows(new[] { 3, 0, 5, 1 }, new[] { 2, 0, 3, 0 }, 3);
Eq((3, 0), (nav.Row, nav.Col), "rows changed, keeps position");
nav.SetRows(new[] { 0, 0 }, new int[2], 0);
Eq(false, nav.HasSelection, "empty screen");
nav.SetRows(new[] { 0, 4 }, new int[2], 0);
Eq((1, 0), (nav.Row, nav.Col), "first non-empty row");
Eq(true, nav.SetPosition(1, 3), "mouse hover sets position");
Eq(false, nav.SetPosition(0, 0), "can't select empty row");

// ---------- InputRepeater ----------
var rep = new InputRepeater();
var none = new PadState();
TimeSpan T(int ms) => TimeSpan.FromMilliseconds(ms);
SeqEq(new[] { PadAction.Right }, rep.Update(none with { Right = true }, T(0)), "first press");
SeqEq(Array.Empty<PadAction>(), rep.Update(none with { Right = true }, T(300)), "no repeat before delay");
SeqEq(new[] { PadAction.Right }, rep.Update(none with { Right = true }, T(400)), "repeat after delay");
SeqEq(Array.Empty<PadAction>(), rep.Update(none with { Right = true }, T(450)), "wait for interval");
SeqEq(new[] { PadAction.Right }, rep.Update(none with { Right = true }, T(510)), "repeat interval");
rep.Update(none, T(520));
SeqEq(new[] { PadAction.Select }, rep.Update(none with { A = true }, T(600)), "A press");
SeqEq(Array.Empty<PadAction>(), rep.Update(none with { A = true }, T(700)), "A held no repeat");
rep.Update(none, T(710));
SeqEq(Array.Empty<PadAction>(), rep.Update(none with { Start = true }, T(800)), "start down nothing yet");
SeqEq(new[] { PadAction.Menu }, rep.Update(none, T(900)), "start alone -> menu on release");
// Home combo: View then Start, held one second.
rep.Update(none with { View = true }, T(1000));
SeqEq(Array.Empty<PadAction>(), rep.Update(none with { View = true, Start = true }, T(1100)), "combo starts");
SeqEq(Array.Empty<PadAction>(), rep.Update(none with { View = true, Start = true }, T(1900)), "combo not long enough");
SeqEq(new[] { PadAction.Home }, rep.Update(none with { View = true, Start = true }, T(2100)), "combo fires");
SeqEq(Array.Empty<PadAction>(), rep.Update(none with { View = true, Start = true }, T(3500)), "combo fires once");
SeqEq(Array.Empty<PadAction>(), rep.Update(none with { View = true }, T(3600)), "start release after combo is not menu");
rep.Update(none, T(3700));

// ---------- AppMatcher / AppFilter ----------
var apps = new List<AppEntry>
{
    new("Netflix", "4DF9E0F8.Netflix_mcm4njqhnhss8!Netflix.App"),
    new("Disney+", "Disney.37853FC22B2CE_6rarf9sa4v8jt!App"),
    new("Amazon Prime Video for Windows", "AmazonVideo.PrimeVideo_pwbj9vvecjh7j!PWA"),
    new("Plex Media Server", @"{6D809377-6AF0-444B-8957-A3773F02200E}\Plex\Plex Media Server\Plex Media Server.exe"),
    new("Plex", "CAF9E577.Plex_aam28m9va5cke!App"),
    new("Plexamp", "plexamp.desktop"),
    new("Uninstall Dolphin", @"C:\Dolphin\uninst.exe"),
    new("Dolphin Website", "https://dolphin-emu.org"),
    new("Calculator", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
};
var cfg = AppConfig.CreateDefault();
Eq("Netflix", AppMatcher.FindBest(cfg.PinnedApps[0], apps)?.Name, "match netflix");
Eq("Disney+", AppMatcher.FindBest(cfg.PinnedApps[1], apps)?.Name, "match disney");
Eq("AmazonVideo.PrimeVideo_pwbj9vvecjh7j!PWA", AppMatcher.FindBest(cfg.PinnedApps[2], apps)?.Id, "match prime video");
Eq("CAF9E577.Plex_aam28m9va5cke!App", AppMatcher.FindBest(cfg.PinnedApps[3], apps)?.Id, "plex skips media server");
var tube = AppMatcher.Resolve(cfg.PinnedApps[4], apps)!;
Eq("https://www.youtube.com/", tube.Id, "youtube falls back to the website");
Eq("MSEdge.www.youtube.com_/", tube.EdgeWindowId, "website window id");
Eq(false, tube.IsStoreApp, "website is not a store app");
Eq("yt!App", AppMatcher.Resolve(cfg.PinnedApps[4], apps.Append(new("YouTube", "yt!App")).Append(new("YouTube Music", "ytm!App")))?.Id, "installed youtube wins");
Eq("MSEdge.www.soundhelix.Helix-Song-1.mp3", new AppEntry("Song", "https://www.soundhelix.com/examples/mp3/SoundHelix-Song-1.mp3").EdgeWindowId, "long website window id");
Eq("MSEdge.www.fubo.tv_/", AppMatcher.Resolve(cfg.PinnedApps[5], apps)?.EdgeWindowId, "fubo window id");
Eq<AppEntry?>(null, AppMatcher.Resolve(cfg.PinnedApps[6], apps), "no app and no website");
Eq(true, apps[0].IsStoreApp, "store app id");
Eq(false, apps[3].IsStoreApp, "desktop app id");
SeqEq(new[] { "Netflix", "Disney+", "Amazon Prime Video for Windows", "Plex Media Server", "Plex", "Plexamp", "Calculator" },
    apps.Where(a => !AppFilter.IsJunk(a)).Select(a => a.Name), "junk filter");

// ---------- LaunchArgs ----------
Eq("-b -e \"D:\\Games\\Melee.rvz\"", LaunchArgs.Build("-b -e \"{rom}\"", @"D:\Games\Melee.rvz"), "dolphin args");
Eq("-f -L \"C:\\RA\\cores\\snes9x_libretro.dll\" \"D:\\Zelda.sfc\"", LaunchArgs.Build(AppConfig.CreateDefault().FindEmulator("retroarch")!.Arguments, @"D:\Zelda.sfc", RetroCores.PathFor(@"C:\RA\retroarch.exe", "snes9x")), "retroarch args");
Eq("\"x.gdi\"", LaunchArgs.Build("", "x.gdi"), "empty template");

// ---------- RomScanner + ConfigStore (real files) ----------
var tmp = Path.Combine(Path.GetTempPath(), "couchtest_" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(tmp, "dc", "Shenmue (USA) (Disc 1)"));
File.WriteAllText(Path.Combine(tmp, "dc", "Shenmue (USA) (Disc 1)", "disc.gdi"), "");
File.WriteAllText(Path.Combine(tmp, "dc", "Shenmue (USA) (Disc 1)", "track01.bin"), "");
File.WriteAllText(Path.Combine(tmp, "dc", "Crazy Taxi (USA).CHD"), "");
File.WriteAllText(Path.Combine(tmp, "dc", "notes.txt"), "");
void Rom(string name, params (int at, byte[] data)[] parts)
{
    var file = Path.Combine(tmp, "roms", name.Replace('\\', Path.DirectorySeparatorChar));
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    using var f = File.Create(file);
    f.SetLength(0x9000);
    foreach (var (at, data) in parts) { f.Position = at; f.Write(data); }
}
string[] Titles(AppConfig c, string id) => RomScanner.Scan(c).Games[id].Select(r => r.DisplayTitle).ToArray();
byte[] gcDisc = [0xC2, 0x33, 0x9F, 0x3D], wiiDisc = [0x5D, 0x1C, 0x9E, 0xA3];
byte[] Text(string t) => System.Text.Encoding.Latin1.GetBytes(t);

// A system's own folder: everything in it counts, even files that can't be recognised.
var ownCfg = AppConfig.CreateDefault();
ownCfg.Systems.Single(x => x.Id == "dreamcast").RomFolder = Path.Combine(tmp, "dc");
SeqEq(new[] { "Crazy Taxi", "Shenmue" }, Titles(ownCfg, "dreamcast"), "scan dreamcast");
ownCfg.RomFolder = Path.Combine(tmp, "missing");
SeqEq(new[] { "Crazy Taxi", "Shenmue" }, Titles(ownCfg, "dreamcast"), "missing shared folder");

// One shared folder: every file goes to the right system, whatever folder it's in.
Rom("Melee (USA).iso", (0x1C, gcDisc));
Rom(@"a\b\c\d\e\f\g\h\Deep (USA).iso", (0x18, wiiDisc));
Rom(@"N64\Sunshine.rvz", (0, Text("RVZ\x01")), (0x48, [0, 0, 0, 1]));
Rom("Galaxy.rvz", (0, Text("RVZ\x01")), (0x48, [0, 0, 0, 2]));
Rom("Kart.wbfs", (0, Text("WBFS")), (8, [9]), (0x218, wiiDisc));
Rom("Pikmin.ciso", (0, Text("CISO")), (0x801C, gcDisc));
Rom("Zelda.gcz", (0, [0x01, 0xC0, 0x0B, 0xB1, 0, 0, 0, 0]));
Rom("Sports.gcz", (0, [0x01, 0xC0, 0x0B, 0xB1, 1, 0, 0, 0]));
Rom("Channel.wad", (0, [0, 0, 0, 0x20, (byte)'I', (byte)'s']));
Rom("Doom.wad", (0, Text("IWAD")));
Rom("Windows 11.iso");
Rom("Jet.chd", (0, Text("MComprHD")), (12, [0, 0, 0, 5]), (0x36, [0x01, 0x00]), (0x100, Text("CHGD")));
Rom("Movie.chd", (0, Text("MComprHD")), (12, [0, 0, 0, 5]), (0x36, [0x01, 0x00]), (0x100, Text("DVD ")));
Rom(@"dc\Sonic (USA)\Sonic (USA).cue");
File.WriteAllText(Path.Combine(tmp, "roms", "dc", "Sonic (USA)", "Sonic (USA).cue"), "REM SINGLE-DENSITY AREA\nFILE \"t1.bin\" BINARY\nREM HIGH-DENSITY AREA\nFILE \"t3.bin\" BINARY\n");
Rom("homebrew track.bin", (0x10, Text("SEGA SEGAKATANA ")));
File.WriteAllText(Path.Combine(tmp, "roms", "Homebrew.cue"), "FILE \"homebrew track.bin\" BINARY\n  TRACK 01 MODE1/2352\n");
Rom("crash.bin", (0x9000 - 8, Text("PLAYSTAT")));
File.WriteAllText(Path.Combine(tmp, "roms", "Crash.cue"), "FILE \"crash.bin\" BINARY\n  TRACK 01 MODE2/2352\n");
Rom("Mario (U).nes");
var sharedCfg = AppConfig.CreateDefault();
sharedCfg.RomFolder = Path.Combine(tmp, "roms");
SeqEq(new[] { "Melee", "Pikmin", "Sunshine", "Zelda" }, Titles(sharedCfg, "gamecube"), "shared folder: gamecube");
SeqEq(new[] { "Channel", "Deep", "Galaxy", "Kart", "Sports" }, Titles(sharedCfg, "wii"), "shared folder: wii");
SeqEq(new[] { "Homebrew", "Jet", "Sonic" }, Titles(sharedCfg, "dreamcast"), "shared folder: dreamcast");
SeqEq(new[] { "Mario" }, Titles(sharedCfg, "nes"), "shared folder: nes");
sharedCfg.Systems.Add(new GameSystem { Id = "psp", Name = "PSP", Extensions = { "psp", ".iso" } });
SeqEq(new[] { "Windows 11" }, Titles(sharedCfg, "psp"), "an added system gets only what the others can't use");

// PlayStation 2 and Xbox discs are recognised, so an added system doesn't get everything that ends in .iso.
(int, byte[])[] SonyDisc(string boot, int sector, int skip)
{
    int At(int number) => number * sector + skip;
    var entry = new byte[46];
    (entry[0], entry[2], entry[32]) = (46, 21, 12);
    Text("SYSTEM.CNF;1").CopyTo(entry, 33);
    return [(At(16), Text("\x01" + "CD001")), (At(16) + 158, [20]), (At(16) + 166, [0x84, 3]), // a folder of 900 bytes, like a real one
            (At(20), [34]), (At(20) + 34, entry), (At(21), Text(boot + @" = cdrom0:\SLUS_200.00;1")), (At(23), [0])];
}
Rom(@"PS2\Onimusha (USA).iso", SonyDisc("BOOT2", 2048, 0));
Rom(@"PS2\Crash (USA) (Track 1).bin", SonyDisc("BOOT2", 2352, 24));
Rom(@"PS2\Crash (USA) (Track 2).bin");
Rom(@"PS2\SCPH-10000.bin");
Rom(@"PS2\Old (USA).iso", SonyDisc("BOOT", 2048, 0));
Rom(@"XBOX\Halo 2 (USA).iso", (0x10000, Text("MICROSOFT*XBOX*MEDIA")));
SeqEq(new[] { "Old", "Onimusha", "Windows 11" }, Titles(sharedCfg, "psp"), "ps2 discs are for anyone while there's no ps2 system, xbox ones aren't");
sharedCfg.Systems.Add(new GameSystem { Id = "ps2", Name = "PS2", Extensions = { ".iso", ".bin" } });
SeqEq(new[] { "Crash", "Onimusha" }, Titles(sharedCfg, "ps2"), "ps2 gets its own discs, also from CDs");
SeqEq(new[] { "Old", "Windows 11" }, Titles(sharedCfg, "psp"), "and other systems don't");
sharedCfg.Systems.Single(x => x.Id == "ps2").RomFolder = Path.Combine(tmp, "roms", "PS2");
SeqEq(new[] { "Crash", "Old", "Onimusha" }, Titles(sharedCfg, "ps2"), "own folder: unknown images count, but no BIOS files or tracks");
sharedCfg.Systems.Single(x => x.Id == "ps2").RomFolder = "";
sharedCfg.Systems.Add(new GameSystem { Id = "xbox", Name = "Xbox", Extensions = { ".iso" } });
SeqEq(new[] { "Halo 2" }, Titles(sharedCfg, "xbox"), "xbox gets its own discs");
Eq("Crash (USA)", TitleCleaner.SourceName("Crash (USA) (Track 1).bin"), "a CD is named without its track");
Rom(@"SNES\Metroid (U).smc");
Rom(@"SNES\F-Zero (U).sfc");
Rom(@"N64\Super Mario 64 (USA).z64");
Rom(@"Sega\Ristar (USA, Europe).md", (0x100, Text("SEGA GENESIS")));
File.WriteAllText(Path.Combine(tmp, "roms", "Sega", "README.md"), "# SEGA games\n\nNotes about them.\n");
SeqEq(new[] { "F-Zero", "Metroid" }, Titles(sharedCfg, "snes"), "shared folder: snes");
SeqEq(new[] { "Super Mario 64" }, Titles(sharedCfg, "n64"), "shared folder: n64");
SeqEq(new[] { "Ristar" }, Titles(sharedCfg, "genesis"), "shared folder: genesis, without text files");

// Games arriving in other shapes: .bin cartridges, zips, and files that are still being copied.
Rom(@"Sega\Columns (World).bin", (0x100, Text("SEGA MEGA DRIVE")));
Rom(@"Sega\Some CD (Track 1).bin", (0, Text("SEGA SEGAKATANA ")), (0x100, Text("SEGA")));
Rom(@"GB\Tetris (World).gb");
Rom(@"GB\Wario Land 3 (World).gbc");
Rom(@"GB\Metroid Fusion (USA).gba");
Rom(@"Sega\Alex Kidd (USA).sms");
Rom(@"Sega\Shinobi (USA).gg");
void ZipRom(string name, params (string name, int size)[] files)
{
    using var z = System.IO.Compression.ZipFile.Open(Path.Combine(tmp, "roms", name), System.IO.Compression.ZipArchiveMode.Create);
    foreach (var f in files) { using var e = z.CreateEntry(f.name).Open(); e.Write(new byte[f.size]); }
}
ZipRom("Kirby (USA).zip", ("README.md", 9000), ("Kirby (USA).sfc", 100_000));
ZipRom("Photos.zip", ("cat.jpg", 100_000));
ZipRom("Luigi (USA).zip", ("Luigi (USA).rvz", 100_000));
ZipRom("Broken.zip"); File.WriteAllText(Path.Combine(tmp, "roms", "Broken.zip"), "not a zip");
Rom("Wii Game.7z");
var shapes = RomScanner.Scan(sharedCfg);
string[] In(string id) => shapes.Games[id].Select(g => g.DisplayTitle).ToArray();
SeqEq(new[] { "Columns", "Ristar" }, In("genesis"), ".bin cartridge, but no CD track");
SeqEq(new[] { "F-Zero", "Kirby", "Metroid" }, In("snes"), "zipped game");
Eq(("Tetris", "Wario Land 3", "Metroid Fusion", "Alex Kidd", "Shinobi"), (In("gb").Single(), In("gbc").Single(), In("gba").Single(), In("mastersystem").Single(), In("gamegear").Single()), "handhelds and master system");
SeqEq(new[] { "Luigi (USA).zip", "Wii Game.7z" }, shapes.Packed.Select(f => Path.GetFileName(f)).Order(), "games that need unpacking");
Eq(false, shapes.Unfinished, "nothing in progress");
using (var copying = new FileStream(Path.Combine(tmp, "roms", "Melee (USA).iso"), FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
{
    var during = RomScanner.Scan(sharedCfg);
    Eq((true, false), (during.Unfinished, during.Games["gamecube"].Any(g => g.DisplayTitle == "Melee")), "a file being written waits");
}
Eq(true, Titles(sharedCfg, "gamecube").Contains("Melee"), "and shows up when it's done");

// Later scans reuse what they know about files that haven't changed, and notice the ones that have.
var cache = new ScanCache();
string[] Cached(string id) => RomScanner.Scan(sharedCfg, cache).Games[id].Select(g => g.DisplayTitle).ToArray();
Rom("Swap.iso", (0x1C, gcDisc));
foreach (var id in new[] { "gamecube", "wii", "genesis", "snes", "dreamcast" })
{
    var fresh = Titles(sharedCfg, id);
    SeqEq(fresh, Cached(id), $"first cached scan: {id}");
    SeqEq(fresh, Cached(id), $"second cached scan: {id}");
}
Rom("Swap.iso", (0x18, wiiDisc));
File.SetLastWriteTimeUtc(Path.Combine(tmp, "roms", "Swap.iso"), DateTime.UtcNow.AddMinutes(1));
Eq((false, true), (Cached("gamecube").Contains("Swap"), Cached("wii").Contains("Swap")), "a changed file is looked at again");
File.Delete(Path.Combine(tmp, "roms", "Swap.iso"));
Eq(false, Cached("wii").Contains("Swap"), "a removed file is gone");

// Versions of the same game can be told apart, best one first.
Rom(@"v\Contra (J).nes"); Rom(@"v\Contra (U) [a1].nes"); Rom(@"v\Contra (U) [!].nes"); Rom(@"v\Contra (U) (Prototype).nes");
SeqEq(new[] { "USA", "USA, Prototype", "USA, a1", "Japan" }.Order(), RomScanner.Scan(sharedCfg).Games["nes"].Where(g => g.DisplayTitle == "Contra").Select(g => g.Version).Order(), "version notes");
SeqEq(new[] { "USA", "Japan" }, RomScanner.Scan(sharedCfg).Games["nes"].Where(g => g.DisplayTitle == "Contra").Select(g => g.Version).Take(2), "best version first");
Eq("", RomScanner.Scan(sharedCfg).Games["nes"].Single(g => g.DisplayTitle == "Mario").Version, "no note when there's one version");
Eq("Streets of Rage", TitleCleaner.Display("Bare Knuckle - Ikari no Tetsuken ~ Streets of Rage (World) (Rev A)"), "name outside Japan");
Eq("Sonic 3D Blast", TitleCleaner.Display("Sonic 3D Blast ~ Sonic 3D Flickies' Island (USA, Europe)"), "american name");

// The folder is watched while the couch runs.
using (var watcher = new FolderWatcher())
{
    int changes = 0;
    using var signal = new SemaphoreSlim(0);
    watcher.Changed += () => { changes++; signal.Release(); };
    watcher.Watch(new[] { Path.Combine(tmp, "roms"), Path.Combine(tmp, "nowhere") });
    for (int i = 0; i < 30; i++) Rom($@"new\Game {i}.nes");
    Eq(true, signal.Wait(8000), "new games noticed");
    Thread.Sleep(2500);
    Eq(1, changes, "many files, one change");
    File.Delete(Path.Combine(tmp, "roms", "new", "Game 3.nes"));
    Eq(true, signal.Wait(8000), "removed game noticed");
    File.Move(Path.Combine(tmp, "roms", "new", "Game 4.nes"), Path.Combine(tmp, "roms", "new", "Renamed.nes"));
    Eq(true, signal.Wait(8000), "renamed game noticed");
}
Eq(true, sharedCfg.Systems.Where(x => x.Emulator == "retroarch").All(x => x.Core.Length > 0), "every retroarch system has a core");

// RetroArch cores come in a zip with one file.
MemoryStream Zip(string name, byte[] data)
{
    var ms = new MemoryStream();
    using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
    using (var e = z.CreateEntry(name).Open()) e.Write(data);
    ms.Position = 0;
    return ms;
}
bool Unpacks(string name, byte[] data)
{
    try { RetroCores.Unpack(Zip(name, data), "snes9x_libretro.dll", Path.Combine(tmp, "core.dll")); return true; }
    catch (InvalidDataException) { return false; }
}
Eq(true, Unpacks("snes9x_libretro.dll", Text("MZ core")), "core unpacked");
Eq("MZ core", File.ReadAllText(Path.Combine(tmp, "core.dll")), "core contents");
Eq(false, Unpacks("other.dll", Text("MZ core")), "core missing from the zip");
Eq(false, Unpacks("snes9x_libretro.dll", Text("<html>")), "core that isn't a program");
Eq(true, Throws(() => new RetroCores().DownloadAsync(@"..\evil", "x").GetAwaiter().GetResult()), "core name can't be a path");
bool Throws(Action a) { try { a(); return false; } catch (ArgumentException) { return true; } }

var store = new ConfigStore(Path.Combine(tmp, "cfg", "config.json"));
var loaded = store.Load();
Eq(7, loaded.PinnedApps.Count, "defaults written");
loaded.Systems[0].RomFolder = @"D:\ROMs\GameCube";
store.Save(loaded);
Eq(@"D:\ROMs\GameCube", store.Load().Systems[0].RomFolder, "round trip");
File.WriteAllText(store.Path, "{ \"showAllApps\": false, \"systems\": [] }");
var partial = store.Load();
Eq(false, partial.ShowAllApps, "keeps user value");
Eq(12, partial.Systems.Count, "fills missing systems");
File.WriteAllText(store.Path, "{ \"pinnedApps\": [ { \"name\": \"Netflix\" }, { \"name\": \"Disney+\" }, { \"name\": \"Plex\" } ] }");
var older = store.Load();
SeqEq(new[] { "Netflix", "Disney+", "Prime Video", "Plex", "YouTube", "Fubo", "Apple Music" }, older.PinnedApps.Select(p => p.Name), "older config gains prime video");
older.PinnedApps.RemoveAll(p => p.Name == "Prime Video");
store.Save(older);
SeqEq(new[] { "Netflix", "Disney+", "Plex", "YouTube", "Fubo", "Apple Music" }, store.Load().PinnedApps.Select(p => p.Name), "removed pin stays removed");
File.WriteAllText(store.Path, "{ \"pinnedAppsVersion\": 1, \"pinnedApps\": [ { \"name\": \"Plex\" }, { \"name\": \"Netflix\" } ] }");
SeqEq(new[] { "Plex", "YouTube", "Fubo", "Apple Music", "Netflix" }, store.Load().PinnedApps.Select(p => p.Name), "version 1 config gains only the newer pins");

// Folders per system turn into one shared folder.
AppConfig Migrate(string gc, string dcFolder)
{
    var esc = (string x) => x.Replace(@"\", @"\\");
    File.WriteAllText(store.Path, $$"""
        { "emulators": [ { "id": "dolphin", "name": "Dolphin", "arguments": "-b -C Dolphin.Interface.ConfirmStop=False -C Dolphin.Display.Fullscreen=True -e \"{rom}\"" }, { "id": "redream", "name": "Redream", "arguments": "\"{rom}\"" } ],
          "systems": [ { "id": "gamecube", "romFolder": "{{esc(gc)}}", "extensions": [".iso"] },
                       { "id": "dreamcast", "romFolder": "{{esc(dcFolder)}}", "extensions": [".gdi"] },
                       { "id": "ps2", "romFolder": "E:\\PS2", "extensions": [".iso"] } ] }
        """);
    return store.Load();
}
var side = Migrate(@"C:\ROMS\N64", @"C:\ROMS\DreamCast\");
Eq(@"C:\ROMS", side.RomFolder, "side by side folders share their parent");
SeqEq(new[] { @"E:\PS2" }, side.Systems.Select(x => x.RomFolder).Where(f => f != ""), "only added systems keep their own folder");
Eq(true, side.Systems[1].Extensions.Contains(".cue"), "older config gains .cue");
Eq(true, side.FindEmulator("dolphin")!.Arguments.Contains("Borderless"), "dolphin starts borderless");
Eq(true, side.FindEmulator("redream")!.Arguments.Contains("fullscreen"), "redream starts full screen");
side.Systems[1].Extensions.Remove(".cue");
store.Save(side);
Eq(false, store.Load().Systems[1].Extensions.Contains(".cue"), "removed file type stays removed");
Eq(@"D:\GC", Migrate(@"D:\GC", "").RomFolder, "a single folder becomes the shared one");
var apart = Migrate(@"C:\GC", @"C:\DC");
Eq(("", @"C:\GC"), (apart.RomFolder, apart.Systems[0].RomFolder), "a whole drive is never searched");
File.WriteAllText(store.Path, "{ \"emulators\": [ null ], \"systems\": [ { \"id\": \"nes\", \"name\": \"A\" }, null, { \"id\": \"NES\", \"name\": \"B\" }, { \"name\": \"C\" } ] }");
var doubled = store.Load();
SeqEq(new[] { "nes", "NES-2", "system" }, doubled.Systems.Take(3).Select(x => x.Id), "systems with the same ID, or none, stay apart");
Eq(doubled.Systems.Count, RomScanner.Scan(doubled).Games.Count, "and can be scanned");
SeqEq(new[] { "nes", "NES-2", "system" }, store.Load().Systems.Take(3).Select(x => x.Id), "and keep their IDs");
File.WriteAllText(store.Path, "{ \"updateRepo\": null, \"pinnedApps\": [ { \"name\": null, \"match\": [ null, \"Plex\" ], \"url\": null } ], \"emulators\": [ { \"id\": \"dolphin\", \"exePath\": null, \"arguments\": null } ], \"systems\": [ { \"id\": \"nes\", \"name\": null, \"extensions\": [ null, \".nes\" ] } ] }");
var nulls = store.Load();
SeqEq(new[] { "Plex" }, nulls.PinnedApps[0].Match, "nulls in a list are left out");
Eq(("", "", ""), (nulls.PinnedApps[0].Name, nulls.FindEmulator("dolphin")!.ExePath, nulls.Systems[0].Name), "null text becomes empty");
Eq(nulls.Systems.Count, RomScanner.Scan(nulls).Games.Count, "and it can be scanned");
using (File.Open(store.Path, FileMode.Open, FileAccess.Read, FileShare.None))
    Eq(true, Fails<IOException>(() => store.Load()), "settings that stay locked are reported, not replaced");
bool Fails<TError>(Action a) where TError : Exception { try { a(); return false; } catch (TError) { return true; } }
File.WriteAllText(store.Path, "{ not json");
Eq(7, store.Load().PinnedApps.Count, "broken file -> defaults");
Eq(true, File.Exists(store.Path + ".bak"), "broken file backed up");
Directory.Delete(tmp, true);

// ---------- StoreManifest ----------
Eq(("4DF9E0F8.Netflix_mcm4njqhnhss8", "Netflix.App"), StoreManifest.SplitAumid("4DF9E0F8.Netflix_mcm4njqhnhss8!Netflix.App")!.Value, "split aumid");
Eq(true, StoreManifest.SplitAumid(@"C:\x\y.exe") is null, "desktop path is not aumid");
Eq("#E50914", StoreManifest.NormalizeColor("#e50914"), "hex color");
Eq("#FFFFFF", StoreManifest.NormalizeColor("#fff"), "short hex");
Eq<string?>(null, StoreManifest.NormalizeColor("transparent"), "transparent");

const string manifest = """
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
         xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
  <Applications>
    <Application Id="Other"><uap:VisualElements Square150x150Logo="Assets\Other.png" BackgroundColor="#000000" /></Application>
    <Application Id="Netflix.App">
      <uap:VisualElements DisplayName="Netflix" Square150x150Logo="Assets\Square150x150Logo.png"
                          Square44x44Logo="Assets\Square44x44Logo.png" BackgroundColor="#E50914">
        <uap:DefaultTile Wide310x150Logo="Assets\Wide310x150Logo.png" />
      </uap:VisualElements>
    </Application>
  </Applications>
</Package>
""";
var tileInfo = StoreManifest.ParseTile(manifest, "Netflix.App");
Eq(@"Assets\Wide310x150Logo.png", tileInfo?.WideLogo, "wide logo");
Eq(@"Assets\Square150x150Logo.png", tileInfo?.SquareLogo, "square logo");
Eq("#E50914", tileInfo?.BackgroundColor, "tile color");
Eq<string?>(null, StoreManifest.ParseTile(manifest, "Other")?.WideLogo, "app without wide logo");
Eq(true, StoreManifest.ParseTile(manifest, "Missing") is null, "unknown app id");
Eq(true, StoreManifest.ParseTile("not xml", "x") is null, "bad xml");

var pkg = Path.Combine(Path.GetTempPath(), "couchpkg_" + Guid.NewGuid().ToString("N"));
var main = Path.Combine(pkg, "main"); var res = Path.Combine(pkg, "res");
Directory.CreateDirectory(Path.Combine(main, "Assets"));
Directory.CreateDirectory(Path.Combine(res, "Assets", "scale-400"));
foreach (var f in new[] { "Wide310x150Logo.scale-100.png", "Wide310x150Logo.scale-200.png",
                          "Wide310x150Logo.scale-200_contrast-black.png", "Wide310x150LogoOld.png",
                          "Square44x44Logo.targetsize-256.png" })
    File.WriteAllText(Path.Combine(main, "Assets", f), "");
File.WriteAllText(Path.Combine(res, "Assets", "scale-400", "Wide310x150Logo.png"), "");
var roots = new[] { main, res };
Eq(Path.Combine(res, "Assets", "scale-400", "Wide310x150Logo.png"),
   StoreManifest.ResolveAsset(roots, @"Assets\Wide310x150Logo.png"), "picks sharpest across packages");
Eq(Path.Combine(main, "Assets", "Wide310x150Logo.scale-200.png"),
   StoreManifest.ResolveAsset(new[] { main }, @"Assets\Wide310x150Logo.png"), "skips high contrast");
Eq(Path.Combine(main, "Assets", "Square44x44Logo.targetsize-256.png"),
   StoreManifest.ResolveAsset(roots, @"Assets\Square44x44Logo.png"), "targetsize as last resort");
Eq<string?>(null, StoreManifest.ResolveAsset(roots, @"Assets\Nope.png"), "missing asset");
Directory.Delete(pkg, true);

// ---------- HidPadParser ----------
byte[] Report(int length, params (int index, int value)[] set)
{
    var r = new byte[length];
    // sticks centred
    for (int i = 0; i < length; i++) r[i] = 0;
    foreach (var (i, v) in set) r[i] = (byte)v;
    return r;
}
const ushort DS4 = 0x09CC, DS5 = 0x0CE6, ProCon = 0x2009;

// DS4 over USB: report 0x01, sticks at 1-4, buttons at 5. Hat 8 = released.
var ds4Idle = Report(64, (0, 0x01), (1, 128), (2, 128), (3, 128), (4, 128), (5, 0x08));
Eq(new PadState(), HidPadParser.Parse(HidPadParser.SonyVendor, DS4, ds4Idle), "ds4 idle");
var ds4Cross = Report(64, (0, 0x01), (1, 128), (2, 128), (3, 128), (4, 128), (5, 0x28));
Eq(new PadState() with { A = true }, HidPadParser.Parse(HidPadParser.SonyVendor, DS4, ds4Cross), "ds4 cross");
var ds4Up = Report(64, (0, 0x01), (1, 128), (2, 128), (3, 128), (4, 128), (5, 0x00));
Eq(new PadState() with { Up = true }, HidPadParser.Parse(HidPadParser.SonyVendor, DS4, ds4Up), "ds4 dpad up");
// DS4 over Bluetooth, full report 0x11: sticks at 3-6, buttons at 7; Share+Options+PS.
var ds4Bt = Report(78, (0, 0x11), (3, 128), (4, 128), (5, 128), (6, 128), (7, 0x08), (8, 0x30), (9, 0x01));
Eq(new PadState() with { Start = true, View = true, Guide = true }, HidPadParser.Parse(HidPadParser.SonyVendor, DS4, ds4Bt), "ds4 bt full");
// DualSense over USB: buttons at 8; Circle + stick left.
var ds5Usb = Report(64, (0, 0x01), (1, 10), (2, 128), (3, 128), (4, 128), (8, 0x48));
Eq(new PadState() with { B = true, Left = true }, HidPadParser.Parse(HidPadParser.SonyVendor, DS5, ds5Usb), "ds5 usb");
// DualSense over Bluetooth, short default report: like DS4 (buttons at 5); hat 2 = right.
var ds5Short = Report(10, (0, 0x01), (1, 128), (2, 128), (3, 128), (4, 128), (5, 0x02));
Eq(new PadState() with { Right = true }, HidPadParser.Parse(HidPadParser.SonyVendor, DS5, ds5Short), "ds5 bt short");
// Windows pads that one to 78 bytes. The triggers are where USB has the buttons, so idle used to look like Up.
var ds5Padded = Report(78, (0, 0x01), (1, 128), (2, 128), (3, 128), (4, 128), (5, 0x08));
Eq(new PadState(), HidPadParser.Parse(HidPadParser.SonyVendor, DS5, ds5Padded), "ds5 bt short, padded, idle");
// DualSense over Bluetooth, full report 0x31: sticks at 2-5, buttons at 9; hat 5 = down-left; Options.
var ds5Bt = Report(78, (0, 0x31), (2, 128), (3, 128), (4, 128), (5, 128), (9, 0x05), (10, 0x20));
Eq(new PadState() with { Down = true, Left = true, Start = true }, HidPadParser.Parse(HidPadParser.SonyVendor, DS5, ds5Bt), "ds5 bt full");
Eq<PadState?>(null, HidPadParser.Parse(HidPadParser.SonyVendor, DS5, Report(10, (0, 0x05))), "ignore output/feature reports");

// Switch Pro, full report 0x30: buttons at 3-5, left stick packed 12-bit at 6-8 (centre 2048).
byte[] SwitchFull(int right, int shared, int left, int sx = 2048, int sy = 2048) =>
    Report(49, (0, 0x30), (3, right), (4, shared), (5, left),
        (6, sx & 0xFF), (7, ((sx >> 8) & 0x0F) | ((sy & 0x0F) << 4)), (8, sy >> 4));
Eq(new PadState(), HidPadParser.Parse(HidPadParser.NintendoVendor, ProCon, SwitchFull(0, 0, 0)), "procon idle");
Eq(new PadState() with { A = true }, HidPadParser.Parse(HidPadParser.NintendoVendor, ProCon, SwitchFull(0x08, 0, 0)), "procon A");
Eq(new PadState() with { B = true, Up = true }, HidPadParser.Parse(HidPadParser.NintendoVendor, ProCon, SwitchFull(0x04, 0, 0x02)), "procon B + up");
Eq(new PadState() with { Start = true, View = true, Guide = true }, HidPadParser.Parse(HidPadParser.NintendoVendor, ProCon, SwitchFull(0, 0x13, 0)), "procon + - home");
Eq(new PadState() with { Up = true, Right = true }, HidPadParser.Parse(HidPadParser.NintendoVendor, ProCon, SwitchFull(0, 0, 0, 3500, 3500)), "procon stick up-right");
// Switch Pro, simple report 0x3F.
Eq(new PadState() with { A = true, Left = true }, HidPadParser.Parse(HidPadParser.NintendoVendor, ProCon, Report(12, (0, 0x3F), (1, 0x02), (3, 6))), "procon simple");

// Generic HID pad.
Eq(new PadState() with { A = true, Start = true }, HidPadParser.FromGeneric(new[] { 2, 10 }, null, 0, 0), "generic buttons");
Eq(new PadState() with { Up = true, Left = true }, HidPadParser.FromGeneric(Array.Empty<int>(), 7, null, null), "generic hat");
Eq(new PadState() with { Down = true }, HidPadParser.FromGeneric(Array.Empty<int>(), 8, 0.1, 0.9), "generic stick, released hat");
Eq(true, HidPadParser.IsKnown(HidPadParser.SonyVendor, DS5), "sony known");
Eq(false, HidPadParser.IsKnown(0x2DC8, 0x6001), "8bitdo generic");

// Shoulder buttons jump by letter.
var l1 = new PadState() with { L1 = true };
var r1 = new PadState() with { R1 = true };
Eq(l1, HidPadParser.Parse(HidPadParser.SonyVendor, DS4, Report(10, (0, 1), (1, 128), (2, 128), (3, 128), (4, 128), (5, 8), (6, 0x01))), "ds4 L1");
Eq(r1, HidPadParser.Parse(HidPadParser.NintendoVendor, ProCon, SwitchFull(0x40, 0, 0)), "procon R");
Eq(l1, HidPadParser.Parse(HidPadParser.NintendoVendor, ProCon, SwitchFull(0, 0, 0x40)), "procon L");
Eq(r1, HidPadParser.FromGeneric(new[] { 6 }, null, 0, 0), "generic R1");
SeqEq(new[] { PadAction.NextLetter }, new InputRepeater().Update(r1, T(0)), "R1 -> next letter");
string[] az = ["'89 Golf", "1942", "Aladdin", "Alien", "Batman", "Contra", "Cybernator"];
SeqEq(new[] { 2, 2, 4, 4, 5, 5, 6 }, Enumerable.Range(0, 7).Select(i => NavModel.JumpLetter(az, i, true)), "next letter");
SeqEq(new[] { 0, 0, 0, 2, 2, 4, 5 }, Enumerable.Range(0, 7).Select(i => NavModel.JumpLetter(az, i, false)), "previous letter");

// PS / Home button -> Home action; Or() combines controllers.
var rep2 = new InputRepeater();
SeqEq(new[] { PadAction.Home }, rep2.Update(new PadState() with { Guide = true }, T(0)), "guide -> home");
SeqEq(Array.Empty<PadAction>(), rep2.Update(new PadState() with { Guide = true }, T(100)), "guide once");
Eq(new PadState() with { A = true, Up = true }, (new PadState() with { A = true }).Or(new PadState() with { Up = true }), "or");

// Rows built again keep their places.
var nav3 = new NavModel();
nav3.SetRows(new[] { 3, 10 }, new[] { 1, 99 }, 1);
Eq((1, 9, 1), (nav3.Row, nav3.Col, nav3.ColumnIn(0)), "places kept, inside the row");
nav3.SetRows(new[] { 3, 0 }, new[] { 2, 0 }, 1);
Eq((0, 2), (nav3.Row, nav3.Col), "an empty row can't be selected");

// ---------- Updater ----------
Eq<int?>(12, Updater.ParseBuild("build-12"), "parse build tag");
Eq<int?>(null, Updater.ParseBuild("v1.2"), "other tag");
Eq<int?>(null, Updater.ParseBuild(null), "no tag");
const string releaseJson = """
{ "tag_name": "build-7", "assets": [
  { "name": "notes.txt", "browser_download_url": "https://x/notes.txt", "size": 10 },
  { "name": "AndysCouch.exe", "browser_download_url": "https://github.com/agoeee/Andy-s-Couch/releases/download/build-7/AndysCouch.exe", "size": 70000000, "digest": "sha256:abc123" } ] }
""";
var rel = Updater.ParseLatest(releaseJson);
Eq(7, rel?.Build, "release build");
Eq("https://github.com/agoeee/Andy-s-Couch/releases/download/build-7/AndysCouch.exe", rel?.DownloadUrl, "release url");
Eq("abc123", rel?.Sha256, "release checksum");
Eq(true, Updater.ParseLatest("""{ "tag_name": "build-3", "assets": [] }""") is null, "release without exe");

var upd = Path.Combine(Path.GetTempPath(), "couchupd_" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(upd);
var exe = Path.Combine(upd, "AndysCouch.exe");
File.WriteAllText(exe, "old version");
var fake = new byte[1_200_000]; fake[0] = (byte)'M'; fake[1] = (byte)'Z';
File.WriteAllBytes(exe + ".download", fake);
Eq(true, Updater.LooksLikeExe(exe + ".download"), "valid exe");
Eq(false, Updater.LooksLikeExe(exe), "too small / not MZ");
Updater.Swap(exe, exe + ".download");
Eq(1_200_000L, new FileInfo(exe).Length, "new exe in place");
Eq("old version", File.ReadAllText(exe + ".old"), "old kept as .old");
Updater.CleanupAsync(exe).GetAwaiter().GetResult();
Eq(false, File.Exists(exe + ".old"), "cleanup removes .old");
// A download is only kept if it matches the checksum.
bool Downloads(string? sha256)
{
    using var updater = new Updater(new HttpClient(new FakeWeb(_ => fake)));
    try { return File.Exists(updater.DownloadAsync(new ReleaseInfo(9, "https://x/a.exe", fake.Length, sha256), exe, null).GetAwaiter().GetResult()); }
    catch (InvalidDataException) { return false; }
}
Eq(true, Downloads(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fake)).ToLowerInvariant()), "right checksum");
File.Delete(exe + ".download");
Eq((false, false), (Downloads(new string('0', 64)), File.Exists(exe + ".download")), "wrong checksum leaves nothing behind");
Eq(false, Downloads(null), "no checksum");
// A download that stops halfway gives up instead of waiting forever.
using (var stuck = new Updater(new HttpClient(new StuckWeb())) { StallTimeout = TimeSpan.FromMilliseconds(200) })
{
    var attempt = stuck.DownloadAsync(new ReleaseInfo(9, "https://x/a.exe", 10, "00"), exe, null);
    Eq(true, Task.WhenAny(attempt, Task.Delay(5000)).GetAwaiter().GetResult() == attempt && attempt.Exception?.InnerException is HttpRequestException, "stalled download ends");
}
// A failed swap puts the original back.
File.WriteAllText(exe, "current");
try { Updater.Swap(exe, Path.Combine(upd, "missing.download")); } catch (FileNotFoundException) { }
Eq("current", File.ReadAllText(exe), "failed swap restores original");
Directory.Delete(upd, true);

// ---------- SpatialNav ----------
var screen = new ScreenRect(0, 0, 1920, 1080);
ScreenRect At(double x, double y, double w, double h) => new(x, y, x + w, y + h);
// Netflix's "Who's watching?": four profiles side by side, with a small "kids" button in the corner.
var profiles = new[] { At(640, 500, 130, 180), At(808, 500, 130, 180), At(976, 500, 130, 180), At(1144, 500, 130, 180), At(1790, 1015, 70, 35) };
Eq(0, SpatialNav.First(profiles, screen), "starts at the first profile");
Eq(1, SpatialNav.Next(profiles, profiles[0], NavDirection.Right), "right to the next profile");
Eq(3, SpatialNav.Next(profiles, profiles[2], NavDirection.Right), "and the last");
Eq(-1, SpatialNav.Next(profiles, profiles[3], NavDirection.Right), "right doesn't leave the row");
Eq(2, SpatialNav.Next(profiles, profiles[3], NavDirection.Left), "left");
Eq(4, SpatialNav.Next(profiles, profiles[3], NavDirection.Down), "down reaches the corner");
// A home page: menu bar, a big button, then two rows of posters that don't line up.
var page = new[]
{
    At(640, 15, 80, 30), At(740, 15, 80, 30), At(1840, 15, 40, 30), // 0-2 menu
    At(70, 690, 110, 45), At(195, 690, 45, 45),                     // 3-4 buttons
    At(70, 780, 340, 100), At(430, 780, 340, 100), At(790, 780, 340, 100), // 5-7 row
    At(70, 920, 200, 120), At(290, 920, 200, 120), At(510, 920, 200, 120), // 8-10 row
    At(80, 800, 60, 60), // 11, a link inside poster 5
};
Eq(3, SpatialNav.First(page, screen), "starts below the menu bar");
Eq(4, SpatialNav.Next(page, page[3], NavDirection.Right), "next button");
Eq(5, SpatialNav.Next(page, page[3], NavDirection.Down), "down to the posters");
Eq(6, SpatialNav.Next(page, page[5], NavDirection.Right), "past the link inside the poster");
Eq(10, SpatialNav.Next(page, page[6], NavDirection.Down), "the closest poster in the next row");
Eq(4, SpatialNav.Next(page, page[5], NavDirection.Up), "up to the closest button");
Eq(0, SpatialNav.Next(page, page[3], NavDirection.Up), "and to the menu");
Eq(-1, SpatialNav.Next(page, page[8], NavDirection.Down), "nothing below");
Eq(0, SpatialNav.First(page[..3], screen), "only a menu bar");
Eq(-1, SpatialNav.First([], screen), "nothing at all");
// What counts as something to choose.
Eq(true, SpatialNav.IsTarget(page[5], screen), "poster");
Eq(false, SpatialNav.IsTarget(screen, screen), "not the whole page");
Eq(false, SpatialNav.IsTarget(At(10, 10, 1, 1), screen), "not a hidden skip link");
Eq(false, SpatialNav.IsTarget(At(1900, 500, 340, 190), screen), "not mostly off screen");

// A small menu line that falls between two rows of posters still reaches them.
var beside = new[] { At(400, 200, 200, 300), At(620, 200, 200, 300), At(400, 600, 200, 300) };
Eq(-1, SpatialNav.Next(beside, At(20, 530, 200, 40), NavDirection.Right), "nothing level with it");
Eq(0, SpatialNav.Beside(beside, At(20, 530, 200, 40), NavDirection.Right), "so the nearest poster");
Eq(0, SpatialNav.Beside(new[] { At(10, 300, 220, 40), At(10, 80, 220, 40) }, At(260, 800, 180, 270), NavDirection.Left), "left from a row below the menu gets back to it");
Eq(-1, SpatialNav.Beside(profiles, profiles[3], NavDirection.Right), "a poster doesn't leave its row for a corner button");
Eq(At(1800, 500, 120, 190), At(1800, 500, 340, 190).Within(screen), "the box stays inside the app");
Eq<ScreenRect?>(null, At(2000, 500, 340, 190).Within(screen), "or isn't drawn");

// Plex at 150%: a poster partly under the menu, and the one before it, scrolled out of view.
var under = new[] { At(4, 396, 398, 60), At(-291, 264, 540, 302) };
Eq(1, SpatialNav.Next(under, At(294, 264, 540, 302), NavDirection.Left), "left stays in the row");
Eq(At(402, 264, 432, 302), PageLayout.BesideMenu(At(294, 264, 540, 302), under, screen), "and the box stops at the menu");
Eq(At(500, 264, 540, 302), PageLayout.BesideMenu(At(500, 264, 540, 302), under, screen), "a poster beside the menu is whole");
Eq(under[0], PageLayout.BesideMenu(under[0], under, screen), "so is the menu");
// Up and down stay on the page, although a line of the menu beside it is closer.
var withMenu = new[] { At(12, 423, 276, 56), At(12, 479, 276, 56), At(330, 538, 201, 35) };
Eq(2, SpatialNav.Next(withMenu, At(331, 145, 195, 293), NavDirection.Down), "down to the next heading");

// ---------- PageLayout ----------
// Plex's home page: a menu down the side, rows of posters that scroll sideways, titles under the posters.
var link = PageItemKind.Link; var control = PageItemKind.Control; var area = PageItemKind.Area;
var plex = new PageItem[]
{
    new(At(0, 60, 240, 1020), area, Opens: false),       // 0 the menu's scrolling panel
    new(At(10, 80, 220, 40), link),                      // 1 Home
    new(At(10, 130, 220, 40), link),                     // 2 Movies
    new(At(240, 60, 1680, 1020), area, Opens: false),    // 3 the page's scrolling panel
    new(At(260, 150, 3000, 340), area, Opens: false),    // 4 the row itself, far wider than the screen
    new(At(260, 100, 200, 30), link),                    // 5 "Continue watching"
    new(At(260, 150, 180, 270), link),                   // 6 poster
    new(At(330, 260, 40, 40), control),                  // 7 play button on it
    new(At(400, 380, 30, 30), control),                  // 8 more button on it
    new(At(260, 428, 120, 20), link),                    // 9 title under it
    new(At(260, 450, 60, 18), link),                     // 10 second line
    new(At(460, 150, 180, 270), link),                   // 11 next poster
    new(At(1900, 150, 180, 270), link, Visible: false),  // 12 scrolled out of view
    new(At(260, 520, 200, 30), link),                    // 13 the next row's heading
    new(At(260, 570, 180, 270), link),                   // 14 and its poster
};
SeqEq(new[] { 1, 2, 5, 6, 7, 8, 11, 12, 13, 14 }, PageLayout.Pick(plex, screen), "no panels, rows or titles");
var stops = PageLayout.Pick(plex, screen).Where(i => plex[i].Visible).ToList();
int Go(int from, NavDirection d) => SpatialNav.Next(stops.Select(i => plex[i].Rect).ToList(), plex[from].Rect, d) is var n and >= 0 ? stops[n] : -1;
Eq(11, Go(6, NavDirection.Right), "poster to poster");
Eq(13, Go(6, NavDirection.Down), "past the titles");
Eq(14, Go(13, NavDirection.Down), "to the next row");
Eq(6, Go(11, NavDirection.Left), "and back");
// A row that is itself a list item isn't a stop, but a poster in one is. So is a panel that opens something.
SeqEq(new[] { 1, 2 }, PageLayout.Pick(new PageItem[] { new(At(0, 200, 900, 300), control), new(At(10, 210, 180, 280), link), new(At(200, 210, 180, 280), link) }, screen), "a list item that is a row");
SeqEq(new[] { 0 }, PageLayout.Pick(new PageItem[] { new(At(100, 100, 200, 300), area) }, screen), "a panel that opens");
SeqEq(new[] { 1, 2 }, PageLayout.Pick(new PageItem[] { new(At(0, 0, 900, 500), area, Opens: false), new(At(100, 100, 200, 300), area, Opens: false), new(At(400, 100, 200, 300), area, Opens: false) }, screen), "an app that only has panels");
SeqEq(new[] { 0, 1 }, PageLayout.Pick(new PageItem[] { new(At(100, 100, 1200, 400), link), new(At(100, 510, 150, 30), link) }, screen), "a link under a banner stays");
// With display scaling at 150%, Plex reports everything half as big again. These are its own numbers, in a small window.
var plexScale = PageLayout.ScaleOf(At(102, 69, 1228, 837), At(102, 69, 819, 558));
Eq(true, Math.Abs(plexScale.Apply(At(120, 843, 585, 112)).Width - 390) < 1 && Math.Abs(plexScale.Apply(At(120, 843, 585, 112)).Left - 114) < 1, "Plex's More button");
var scale = PageLayout.ScaleOf(At(0, 0, 2880, 1620), screen);
Eq(At(100, 200, 300, 400), scale.Apply(At(150, 300, 450, 600)), "scaled back");
Eq(PageScale.None, PageLayout.ScaleOf(screen, screen), "nothing to correct");
Eq(PageScale.None, PageLayout.ScaleOf(At(0, 0, 1920, 4000), screen), "a long page isn't scaling");
Eq(PageScale.None, PageLayout.ScaleOf(At(0, 40, 1920, 1040), screen), "nor is a title bar");
Eq(PageScale.None, PageLayout.ScaleOf(At(320, 180, 1280, 720), screen), "nor a small page in the middle");
Eq(PageScale.None, PageLayout.ScaleOf(null, screen), "no page");
// Players that only describe the handle of the position bar.
Eq(true, PageLayout.IsPosition("Seek", 0) && PageLayout.IsPosition("", 5400) && !PageLayout.IsPosition("Volume", 100), "position or volume");
Eq(true, PageLayout.IsWatching(new[] { At(20, 20, 40, 40), At(900, 1000, 60, 60), At(1000, 1000, 60, 60) }, screen), "a video with its controls");
Eq(false, PageLayout.IsWatching(stops.Select(i => plex[i].Rect), screen), "browsing with a small player");

// ---------- BoxArtService ----------
// Some covers in the collection are links: the download is the other file's name instead of a picture.
var artDir = Path.Combine(Path.GetTempPath(), "couchart_" + Guid.NewGuid().ToString("N"));
var pikmin = new RomEntry(Path.Combine(artDir, "Pikmin (USA) (Rev 1).ciso"), "Pikmin (USA) (Rev 1)", "Pikmin");
var lost = new RomEntry(Path.Combine(artDir, "Lost (USA).ciso"), "Lost (USA)", "Lost");
var cube = new GameSystem { Id = "gamecube", LibretroRepo = "GC" };
byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3];
using (var service = new BoxArtService(artDir, new HttpClient(new FakeWeb(url =>
    url.EndsWith("/trees/master") ? Text("""{ "tree": [ { "path": "Named_Boxarts", "type": "tree", "sha": "s1" } ] }""") :
    url.EndsWith("/trees/s1") ? Text("""{ "tree": [ { "path": "Pikmin (USA) (Rev 1).png", "type": "blob", "sha": "a" }, { "path": "Lost (USA).png", "type": "blob", "sha": "b" } ] }""") :
    url.Contains("Rev%201") ? Text("Pikmin (USA).png") :
    url.Contains("Pikmin") ? png : Text("not a picture")))))
{
    // What an older version left behind doesn't count as art.
    Directory.CreateDirectory(service.ArtFolder(cube));
    var saved = Path.Combine(service.ArtFolder(cube), "Pikmin (USA) (Rev 1).png");
    File.WriteAllText(saved, "Pikmin (USA).png");
    Eq<string?>(null, service.FindLocalArt(cube, pikmin), "a saved link isn't art");
    Eq(1, service.DownloadMissingAsync(cube, new[] { pikmin, lost }, null, default).GetAwaiter().GetResult(), "linked cover downloaded");
    Eq(saved, service.FindLocalArt(cube, pikmin), "and found");
    SeqEq(png, File.ReadAllBytes(saved), "with the picture in it");
    Eq<string?>(null, service.FindLocalArt(cube, lost), "anything else isn't saved");
    // A list of names that was cut off while it was being saved is fetched again.
    File.Delete(saved);
    File.WriteAllText(Path.Combine(artDir, "GC.names.json"), "[\"Pikmin (U");
    Eq(1, service.DownloadMissingAsync(cube, new[] { pikmin }, null, default).GetAwaiter().GetResult(), "broken list of names replaced");
    Eq(0, Directory.GetFiles(service.ArtFolder(cube), "*.part").Length, "no unfinished files left");
}
Directory.Delete(artDir, true);

// Pressing F when a video starts.
var enter = new[] { "Pause", "Full screen" };
var fs = new PlayerFullScreen();
Eq(false, fs.Look(false, true, false, new[] { "Home" }), "no F while browsing");
Eq(false, fs.Look(true, false, true, enter), "player just appeared");
Eq(false, fs.Look(true, false, false, enter), "no F while typing");
Eq(true, fs.Look(true, false, true, enter), "F once the player is there");
Eq(false, fs.Look(true, false, true, enter), "F only once, so leaving full screen by hand sticks");
Eq(false, fs.Look(false, false, true, Array.Empty<string>()), "controls hidden");
Eq(false, fs.Look(true, false, true, enter), "still the same visit");
fs.Look(false, true, true, new[] { "Home" });
fs.Look(true, false, true, enter);
Eq(true, fs.Look(true, false, true, enter), "F again for the next video");
fs.Reset();
fs.Look(true, false, true, new[] { "Exit full screen (f)" });
Eq(false, fs.Look(true, false, true, enter), "already full screen");
Eq(true, PlayerFullScreen.IsExitButton("Exit Fullscreen"), "exit button, one word");
Eq(false, PlayerFullScreen.IsExitButton("Enter full screen"), "enter button");
Eq(true, new AppConfig().FillScreenWithVideo, "scroll bar hidden by default");

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

/// <summary>Answers web requests from memory.</summary>
sealed class FakeWeb(Func<string, byte[]> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(answer(request.RequestUri!.AbsoluteUri)) });
}

/// <summary>Starts to answer and then goes quiet.</summary>
sealed class StuckWeb : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage { Content = new StreamContent(new Silence()) });

    sealed class Silence : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
    }
}
