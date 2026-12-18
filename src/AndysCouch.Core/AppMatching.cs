namespace AndysCouch.Core;

/// <summary>An app from the Windows Start menu list. Id is a Store app ID ("Pkg_hash!App") or a desktop app path.</summary>
public sealed record AppEntry(string Name, string Id)
{
    public bool IsStoreApp => Id.Contains('!') && !Id.Contains('\\');
}

public static class AppMatcher
{
    /// <summary>Finds the installed app for a pinned tile. Exact names beat partial ones; Store apps win ties.</summary>
    public static AppEntry? FindBest(PinnedApp pin, IEnumerable<AppEntry> installed)
    {
        AppEntry? best = null;
        int bestScore = 0;
        foreach (var app in installed)
        {
            if (pin.Exclude.Any(x => app.Name.Contains(x, StringComparison.OrdinalIgnoreCase))) continue;
            for (int i = 0; i < pin.Match.Count; i++)
            {
                var m = pin.Match[i];
                int score =
                    app.Name.Equals(m, StringComparison.OrdinalIgnoreCase) ? 300 :
                    app.Name.StartsWith(m, StringComparison.OrdinalIgnoreCase) ? 200 :
                    app.Name.Contains(m, StringComparison.OrdinalIgnoreCase) ? 100 : 0;
                if (score == 0) continue;
                score -= i * 10;
                if (app.IsStoreApp) score += 5;
                if (score > bestScore) { best = app; bestScore = score; }
            }
        }
        return best;
    }
}

public static class AppFilter
{
    static readonly string[] JunkWords =
    {
        "uninstall", "help", "read me", "readme", "documentation", "release notes", "website",
        "manual", "license", "changelog", "what's new", "support", "feedback hub",
    };

    static readonly string[] JunkExtensions = { ".url", ".txt", ".html", ".htm", ".chm", ".pdf", ".lnk", ".ini" };

    /// <summary>Start menu entries that aren't apps you'd launch from a couch.</summary>
    public static bool IsJunk(AppEntry app)
    {
        if (string.IsNullOrWhiteSpace(app.Name)) return true;
        if (app.Id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return true;
        if (JunkExtensions.Any(e => app.Id.EndsWith(e, StringComparison.OrdinalIgnoreCase))) return true;
        if (app.Name.Contains("Andy's Couch", StringComparison.OrdinalIgnoreCase)) return true;
        return JunkWords.Any(w => app.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}
