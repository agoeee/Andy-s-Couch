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
nav.SetRows(new[] { 3, 0, 5, 2 });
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
nav.SetRows(new[] { 3, 0, 5, 1 });
Eq((3, 0), (nav.Row, nav.Col), "rows changed, keeps position");
nav.SetRows(new[] { 0, 0 });
Eq(false, nav.HasSelection, "empty screen");
nav.SetRows(new[] { 0, 4 });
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
Eq("CAF9E577.Plex_aam28m9va5cke!App", AppMatcher.FindBest(cfg.PinnedApps[2], apps)?.Id, "plex skips media server");
Eq(true, apps[0].IsStoreApp, "store app id");
Eq(false, apps[2].IsStoreApp, "desktop app id");
SeqEq(new[] { "Netflix", "Disney+", "Plex Media Server", "Plex", "Plexamp", "Calculator" },
    apps.Where(a => !AppFilter.IsJunk(a)).Select(a => a.Name), "junk filter");

// ---------- LaunchArgs ----------
Eq("-b -e \"D:\\Games\\Melee.rvz\"", LaunchArgs.Build("-b -e \"{rom}\"", @"D:\Games\Melee.rvz"), "dolphin args");
Eq("\"x.gdi\"", LaunchArgs.Build("", "x.gdi"), "empty template");

// ---------- RomScanner + ConfigStore (real files) ----------
var tmp = Path.Combine(Path.GetTempPath(), "couchtest_" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(tmp, "dc", "Shenmue (USA) (Disc 1)"));
File.WriteAllText(Path.Combine(tmp, "dc", "Shenmue (USA) (Disc 1)", "disc.gdi"), "");
File.WriteAllText(Path.Combine(tmp, "dc", "Shenmue (USA) (Disc 1)", "track01.bin"), "");
File.WriteAllText(Path.Combine(tmp, "dc", "Crazy Taxi (USA).CHD"), "");
File.WriteAllText(Path.Combine(tmp, "dc", "notes.txt"), "");
var dc = cfg.Systems.Single(s => s.Id == "dreamcast");
dc.RomFolder = Path.Combine(tmp, "dc");
var roms = RomScanner.Scan(dc);
SeqEq(new[] { "Crazy Taxi", "Shenmue" }, roms.Select(r => r.DisplayTitle), "scan dreamcast");
Eq(0, RomScanner.Scan(new GameSystem { RomFolder = Path.Combine(tmp, "missing") }).Count, "missing folder");

var store = new ConfigStore(Path.Combine(tmp, "cfg", "config.json"));
var loaded = store.Load();
Eq(3, loaded.PinnedApps.Count, "defaults written");
loaded.Systems[0].RomFolder = @"D:\ROMs\GameCube";
store.Save(loaded);
Eq(@"D:\ROMs\GameCube", store.Load().Systems[0].RomFolder, "round trip");
File.WriteAllText(store.Path, "{ \"showAllApps\": false, \"systems\": [] }");
var partial = store.Load();
Eq(false, partial.ShowAllApps, "keeps user value");
Eq(3, partial.Systems.Count, "fills missing systems");
File.WriteAllText(store.Path, "{ not json");
Eq(3, store.Load().PinnedApps.Count, "broken file -> defaults");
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

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
