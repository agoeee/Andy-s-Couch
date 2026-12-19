namespace AndysCouch.Core;

public sealed record RomEntry(string Path, string SourceName, string DisplayTitle);

public static class RomScanner
{
    /// <summary>
    /// Finds the games for every system, by system ID, sorted by title. Everything in the shared ROMs folder goes to
    /// the system it's for, judged by what's in the file. A system can also have a folder of its own.
    /// </summary>
    public static Dictionary<string, List<RomEntry>> ScanAll(AppConfig config)
    {
        var ownFolders = config.Systems.Select(s => s.RomFolder).Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => Path.TrimEndingDirectorySeparator(f) + Path.DirectorySeparatorChar).ToList();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DiscIdentifier.GameCube, DiscIdentifier.Wii, DiscIdentifier.Dreamcast };

        // Only these need a look inside. Cartridge games have file types of their own.
        var discs = config.Systems.Where(s => known.Contains(s.Id)).SelectMany(s => s.Extensions).Select(NormalizeExt).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extensions = config.Systems.SelectMany(s => s.Extensions).Select(NormalizeExt).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shared = Files(config.RomFolder)
            .Where(f => extensions.Contains(Path.GetExtension(f)))
            .Where(f => !ownFolders.Any(o => f.StartsWith(o, StringComparison.OrdinalIgnoreCase)))
            .Select(f => (file: f, console: discs.Contains(Path.GetExtension(f)) ? DiscIdentifier.Identify(f) : null))
            .ToList();

        return config.Systems.ToDictionary(s => s.Id, s =>
        {
            var exts = s.Extensions.Select(NormalizeExt).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool IsFor(string? console) => console is null ? !known.Contains(s.Id) : console.Equals(s.Id, StringComparison.OrdinalIgnoreCase);

            // The user chose a system's own folder for that system, so only games clearly for another one are left out.
            var own = Files(s.RomFolder).Where(f => exts.Contains(Path.GetExtension(f)))
                .Where(f => !known.Contains(s.Id) || (DiscIdentifier.Identify(f) ?? s.Id).Equals(s.Id, StringComparison.OrdinalIgnoreCase));
            return ToEntries(own.Concat(shared.Where(x => exts.Contains(Path.GetExtension(x.file)) && IsFor(x.console)).Select(x => x.file)));
        });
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
            }).Where(f => !IsMarkdown(f));

    /// <summary>".md" is a Genesis game (Mega Drive) or a text file such as README.md. Text has no zero bytes; games do.</summary>
    static bool IsMarkdown(string path)
    {
        if (!Path.GetExtension(path).Equals(".md", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var f = File.OpenRead(path);
            var head = new byte[4096];
            int n = f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return head.AsSpan(0, n).IndexOf((byte)0) < 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    static List<RomEntry> ToEntries(IEnumerable<string> files)
    {
        // A folder may hold both a .gdi and a .chd of the same game; keep one per name.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<RomEntry>();
        foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var source = TitleCleaner.SourceName(file);
            if (seen.Add(source)) results.Add(new RomEntry(file, source, TitleCleaner.Display(source)));
        }
        results.Sort((a, b) => string.Compare(a.DisplayTitle, b.DisplayTitle, StringComparison.CurrentCultureIgnoreCase));
        return results;
    }

    static string NormalizeExt(string e) => e.StartsWith('.') ? e : "." + e;
}

public static class LaunchArgs
{
    /// <summary>Fills {rom} and {core} in an emulator's argument template.</summary>
    public static string Build(string template, string romPath, string corePath = "") =>
        (string.IsNullOrWhiteSpace(template) ? "\"{rom}\"" : template).Replace("{core}", corePath).Replace("{rom}", romPath);
}
