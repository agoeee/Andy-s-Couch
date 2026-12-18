namespace AndysCouch.Core;

public sealed record RomEntry(string Path, string SourceName, string DisplayTitle);

public static class RomScanner
{
    /// <summary>Finds every game for a system in its folder (and subfolders), sorted by title.</summary>
    public static List<RomEntry> Scan(GameSystem system)
    {
        var results = new List<RomEntry>();
        if (string.IsNullOrWhiteSpace(system.RomFolder) || !Directory.Exists(system.RomFolder))
            return results;

        var exts = new HashSet<string>(system.Extensions.Select(NormalizeExt), StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MaxRecursionDepth = 6,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        // A Dreamcast folder may hold both a .gdi and a .chd of the same game; keep one per name.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(system.RomFolder, "*", options)
                     .Where(f => exts.Contains(Path.GetExtension(f)))
                     .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var source = TitleCleaner.SourceName(file);
            if (!seen.Add(source)) continue;
            results.Add(new RomEntry(file, source, TitleCleaner.Display(source)));
        }

        results.Sort((a, b) => string.Compare(a.DisplayTitle, b.DisplayTitle, StringComparison.CurrentCultureIgnoreCase));
        return results;
    }

    static string NormalizeExt(string e) => e.StartsWith('.') ? e : "." + e;
}

public static class LaunchArgs
{
    /// <summary>Fills {rom} in an emulator's argument template.</summary>
    public static string Build(string template, string romPath) =>
        (string.IsNullOrWhiteSpace(template) ? "\"{rom}\"" : template).Replace("{rom}", romPath);
}
