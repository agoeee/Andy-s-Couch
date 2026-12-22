using System.Collections.Concurrent;
using System.IO.Compression;

namespace AndysCouch.Core;

/// <param name="Version">What tells it apart from other versions of the same game, such as "USA, Beta". Empty if it's the only one.</param>
public sealed record RomEntry(string Path, string SourceName, string DisplayTitle, string Version = "");

/// <param name="Games">The games for every system, by system ID, sorted by title.</param>
/// <param name="Packed">Archives that have to be unpacked before their game can be played.</param>
/// <param name="Unfinished">Some files are still being copied or downloaded, so it's worth looking again soon.</param>
public sealed record ScanResult(Dictionary<string, List<RomEntry>> Games, List<string> Packed, bool Unfinished);

/// <summary>
/// Remembers what was found inside files, so looking again only opens the ones that are new or have changed.
/// Belongs to one configuration, because the answers depend on its file types.
/// </summary>
public sealed class ScanCache
{
    readonly ConcurrentDictionary<(string path, string question), (long size, DateTime written, object answer)> _answers = new();

    /// <summary>The answer from last time, or a new one. A null answer isn't kept: the file may only have been unreadable for a moment.</summary>
    internal T Get<T>(string path, string question, Func<string, T> look)
    {
        var info = new FileInfo(path);
        var (size, written) = (info.Length, info.LastWriteTimeUtc);
        if (_answers.TryGetValue((path, question), out var known) && known.size == size && known.written == written) return (T)known.answer;
        var answer = look(path);
        if (answer is not null) _answers[(path, question)] = (size, written, answer);
        return answer;
    }
}

public static class RomScanner
{
    /// <summary>
    /// Finds the games for every system. Everything in the shared ROMs folder goes to the system it's for, judged
    /// by what's in the file. A system can also have a folder of its own.
    /// </summary>
    /// <param name="cache">Pass the same one each time to make later scans quick.</param>
    public static ScanResult Scan(AppConfig config, ScanCache? cache = null)
    {
        cache ??= new();
        var ownFolders = config.Systems.Select(s => s.RomFolder).Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => Path.TrimEndingDirectorySeparator(f) + Path.DirectorySeparatorChar).ToList();
        var types = config.Systems.ToDictionary(s => s.Id, s => s.Extensions.Select(NormalizeExt).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DiscIdentifier.GameCube, DiscIdentifier.Wii, DiscIdentifier.Dreamcast };
        // Added systems whose discs can be recognised as well.
        var alsoKnown = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DiscIdentifier.PlayStation2, DiscIdentifier.Xbox };
        bool hasPs2 = config.Systems.Any(s => s.Id.Equals(DiscIdentifier.PlayStation2, StringComparison.OrdinalIgnoreCase));
        // Only these need a look inside. Cartridge games have file types of their own.
        var discs = config.Systems.Where(s => known.Contains(s.Id) || alsoKnown.Contains(s.Id)).SelectMany(s => types[s.Id]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // RetroArch opens zipped games by itself; Dolphin and Redream don't.
        var zippable = config.Systems.Where(s => s.Core.Length > 0).SelectMany(s => types[s.Id]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = types.Values.SelectMany(t => t).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var found = config.Systems.ToDictionary(s => s.Id, _ => new List<string>());
        var packed = new List<string>();
        bool unfinished = false;

        foreach (var file in Files(config.RomFolder))
            if (!ownFolders.Any(o => file.StartsWith(o, StringComparison.OrdinalIgnoreCase))) Sort(file, null);
        foreach (var system in config.Systems)
            foreach (var file in Files(system.RomFolder)) Sort(file, system);

        return new ScanResult(config.Systems.ToDictionary(s => s.Id, s => ToEntries(found[s.Id])), packed, unfinished);

        // Puts a file with the systems it's for. The owner is the system whose own folder it's in, if any.
        void Sort(string file, GameSystem? owner)
        {
            var type = Path.GetExtension(file);
            bool archive = !all.Contains(type) && type.ToLowerInvariant() is (".zip" or ".7z" or ".rar");
            if (!archive && !all.Contains(type)) return;
            try
            {
                if (archive)
                {
                    bool zip = type.Equals(".zip", StringComparison.OrdinalIgnoreCase);
                    var inside = zip ? cache.Get(file, "zip", f => TypesInZip(f, all)) : null;
                    if (inside is { Count: 0 }) return; // no game
                    if (inside is null || !zippable.Contains(inside[0])) { packed.Add(file); return; }
                    type = inside[0];
                }
                else if (type.Equals(".md", StringComparison.OrdinalIgnoreCase) && cache.Get(file, "text", IsText)) return;

                var console = !archive && discs.Contains(type) ? cache.Get(file, "console", DiscIdentifier.Identify) : null;
                // Without a system called "ps2", the games may be for one that was added under another name.
                if (console == DiscIdentifier.PlayStation2 && !hasPs2 && owner is null) console = null;
                foreach (var system in owner is null ? config.Systems : [owner])
                {
                    if (!types[system.Id].Contains(type)) continue;
                    if (known.Contains(system.Id))
                    {
                        // The user chose a system's own folder for that system, so only games clearly for another one are left out.
                        if (!(console ?? owner?.Id ?? "").Equals(system.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    else if (owner is null && console is not null && !console.Equals(system.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    else if (console is null && alsoKnown.Contains(system.Id))
                    {
                        // A plain disc image would have been recognised. Other types, such as .chd, don't show what they're for.
                        // A .bin has to be recognised even in the system's own folder: BIOS files and CD tracks end in it too.
                        bool bin = type.Equals(".bin", StringComparison.OrdinalIgnoreCase);
                        if (bin || (owner is null && type.ToLowerInvariant() is (".iso" or ".img" or ".mdf"))) continue;
                    }
                    if (!archive && system.Id.Equals("genesis", StringComparison.OrdinalIgnoreCase) &&
                        type.Equals(".bin", StringComparison.OrdinalIgnoreCase) && !cache.Get(file, "cartridge", DiscIdentifier.IsGenesisCartridge)) continue;
                    found[system.Id].Add(file);
                }
            }
            catch (Exception ex) when (DiscIdentifier.IsInUse(ex)) { unfinished = true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { /* unreadable: not a game */ }
        }
    }

    static IEnumerable<string> Files(string? folder) =>
        string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)
            ? []
            : Directory.EnumerateFiles(folder, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MaxRecursionDepth = 20, // only a stop for folders that link back to themselves
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            });

    /// <summary>The file types of the games in a zip, biggest file first, so the game comes before a README.md.</summary>
    static List<string> TypesInZip(string path, HashSet<string> types)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.Where(e => e.Length >= 8 << 10 && types.Contains(Path.GetExtension(e.Name)))
            .OrderByDescending(e => e.Length)
            // The only .bin files bigger than a cartridge are tracks of a CD.
            .Select(e => Path.GetExtension(e.Name).ToLowerInvariant() is ".bin" && e.Length > 16 << 20 ? ".cue" : Path.GetExtension(e.Name)).ToList();
    }

    /// <summary>".md" is a Genesis game (Mega Drive) or a text file such as README.md. Text has no zero bytes; games do.</summary>
    static bool IsText(string path)
    {
        using var f = File.OpenRead(path);
        var head = new byte[4096];
        int n = f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return head.AsSpan(0, n).IndexOf((byte)0) < 0;
    }

    static List<RomEntry> ToEntries(List<string> files)
    {
        // A folder may hold both a .gdi and a .chd of the same game; keep one per name.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<RomEntry>();
        foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var source = TitleCleaner.SourceName(file);
            if (names.Add(source)) results.Add(new RomEntry(file, source, TitleCleaner.Display(source)));
        }

        // Versions of one game get a note that tells them apart, with the one most people want first.
        return results.GroupBy(r => r.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .SelectMany(g => g.Count() == 1 ? g.AsEnumerable() : g
                .Select(r => r with { Version = TitleCleaner.Version(r.SourceName) })
                .OrderBy(r => TitleCleaner.VersionRank(r.SourceName)).ThenBy(r => r.SourceName, StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    static string NormalizeExt(string e) => e.StartsWith('.') ? e : "." + e;
}

public static class LaunchArgs
{
    /// <summary>Fills {rom} and {core} in an emulator's argument template.</summary>
    public static string Build(string template, string romPath, string corePath = "") =>
        (string.IsNullOrWhiteSpace(template) ? "\"{rom}\"" : template).Replace("{core}", corePath).Replace("{rom}", romPath);
}
