using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AndysCouch.Core;

/// <summary>Tile images a Store app declares in its AppxManifest.xml (paths relative to the package folder).</summary>
public sealed record StoreTileInfo(string? WideLogo, string? SquareLogo, string? BackgroundColor);

/// <summary>Reads tile logos and colours from Store app packages, so tiles can show the app's own banner.</summary>
public static partial class StoreManifest
{
    /// <summary>"4DF9E0F8.Netflix_mcm4njqhnhss8!Netflix.App" -> ("4DF9E0F8.Netflix_mcm4njqhnhss8", "Netflix.App").</summary>
    public static (string Family, string AppId)? SplitAumid(string aumid)
    {
        int bang = aumid.IndexOf('!');
        if (bang <= 0 || bang == aumid.Length - 1) return null;
        return (aumid[..bang], aumid[(bang + 1)..]);
    }

    /// <summary>Finds the tile logos for one app in a manifest. Namespaces vary between manifest versions, so names are matched locally.</summary>
    public static StoreTileInfo? ParseTile(string manifestXml, string appId)
    {
        XDocument doc;
        try { doc = XDocument.Parse(manifestXml); }
        catch (System.Xml.XmlException) { return null; }

        var app = doc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Application" &&
                                 string.Equals((string?)e.Attribute("Id"), appId, StringComparison.OrdinalIgnoreCase));
        var visuals = app?.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
        if (visuals is null) return null;

        var tile = visuals.Elements().FirstOrDefault(e => e.Name.LocalName == "DefaultTile");
        string? wide = Attr(tile, "Wide310x150Logo");
        string? square = Attr(visuals, "Square150x150Logo") ?? Attr(tile, "Square310x310Logo") ?? Attr(visuals, "Square44x44Logo");
        return new StoreTileInfo(wide, square, NormalizeColor(Attr(visuals, "BackgroundColor")));

        static string? Attr(XElement? e, string name)
        {
            var v = (string?)e?.Attributes().FirstOrDefault(a => a.Name.LocalName == name);
            return string.IsNullOrWhiteSpace(v) || v.StartsWith("ms-", StringComparison.OrdinalIgnoreCase) ? null : v;
        }
    }

    /// <summary>"#E50914" or "#fff" -> "#E50914" / "#FFFFFF"; "transparent" or named colours -> null.</summary>
    public static string? NormalizeColor(string? c)
    {
        if (c is null) return null;
        c = c.Trim();
        if (HexColor6().IsMatch(c)) return c.ToUpperInvariant();
        if (HexColor3().IsMatch(c))
            return ("#" + string.Concat(c.Skip(1).Select(ch => $"{ch}{ch}"))).ToUpperInvariant();
        return null;
    }

    /// <summary>
    /// Manifests name a logo like "Assets\Wide310x150Logo.png", but the files on disk carry qualifiers:
    /// "Wide310x150Logo.scale-200.png", or sit in "scale-200\" folders, sometimes in a separate resource package.
    /// Returns the sharpest normal (non high-contrast) version found in any of the package folders.
    /// </summary>
    public static string? ResolveAsset(IEnumerable<string> packageRoots, string relativePath)
    {
        var rel = relativePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        var relDir = Path.GetDirectoryName(rel) ?? "";
        var baseName = Path.GetFileNameWithoutExtension(rel);
        var ext = Path.GetExtension(rel);

        string? best = null;
        int bestScore = int.MinValue;
        foreach (var root in packageRoots)
        {
            var dir = Path.Combine(root, relDir);
            if (!Directory.Exists(dir)) continue;

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, baseName + "*" + ext,
                    new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive });
            }
            catch (IOException) { continue; }

            foreach (var file in files)
            {
                var name = Path.GetFileNameWithoutExtension(file);
                // Must be exactly the base name, optionally followed by ".qualifier" parts.
                if (!name.Equals(baseName, StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith(baseName + ".", StringComparison.OrdinalIgnoreCase))
                    continue;

                var qualifiers = (Path.GetRelativePath(dir, file)).ToLowerInvariant();
                var score = Score(qualifiers);
                if (score > bestScore) { best = file; bestScore = score; }
            }
        }
        return bestScore == int.MinValue || bestScore < -1000 ? null : best;
    }

    static int Score(string q)
    {
        if (q.Contains("contrast-")) return -2000;      // high-contrast versions look wrong
        int score = 100;                                // unqualified file = scale 100
        var m = ScaleRegex().Match(q);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var scale))
            score = scale <= 400 ? scale : 400 - (scale - 400);
        if (q.Contains("targetsize-")) score -= 50;     // taskbar-size icons, not tile art
        if (q.Contains("theme-light")) score -= 5;      // prefer the dark-theme version on a dark screen
        return score;
    }

    [GeneratedRegex("scale-(\\d+)")]
    private static partial Regex ScaleRegex();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor6();

    [GeneratedRegex("^#[0-9A-Fa-f]{3}$")]
    private static partial Regex HexColor3();
}
