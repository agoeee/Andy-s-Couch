using System.Text;
using System.Text.RegularExpressions;

namespace AndysCouch.Core;

public static partial class TitleCleaner
{
    static readonly HashSet<string> GenericStems = new(StringComparer.OrdinalIgnoreCase)
    {
        "disc", "disk", "game", "track01", "track 01", "image",
    };

    /// <summary>
    /// The name a game file is known by. Dreamcast .gdi dumps are usually "disc.gdi" inside a
    /// folder named after the game, so the folder name is used for those.
    /// </summary>
    public static string SourceName(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        if (ext.Equals(".gdi", StringComparison.OrdinalIgnoreCase) || GenericStems.Contains(stem))
        {
            var folder = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
            if (!string.IsNullOrWhiteSpace(folder)) return folder;
        }
        // A CD is named after its first track, when that's the file that starts it.
        return ext.Equals(".bin", StringComparison.OrdinalIgnoreCase) ? FirstTrackRegex().Replace(stem, "") : stem;
    }

    /// <summary>"Legend of Zelda, The - The Wind Waker (USA) [!]" -> "The Legend of Zelda - The Wind Waker".</summary>
    public static string Display(string name)
    {
        // "Bare Knuckle ~ Streets of Rage (World)": one name per region. The Japanese one comes first, if there is one.
        var names = TagRegex().Replace(name, " ").Split(" ~ ");
        var regions = Tags(name).FirstOrDefault() ?? "";
        var s = names.Length > 1 && (regions.StartsWith("Japan") || regions.StartsWith("World")) ? names[^1] : names[0];
        s = s.Replace('_', ' ');
        s = SpacesRegex().Replace(s, " ").Trim(' ', '-', '.');
        var m = ArticleRegex().Match(s);
        if (m.Success)
            s = $"{m.Groups[2].Value} {m.Groups[1].Value}{m.Groups[3].Value}";
        return s.Length == 0 ? name : s;
    }

    /// <summary>Loose key for matching names from different sources: lower case, letters and digits only.</summary>
    public static string MatchKey(string name)
    {
        var s = Display(name).ToLowerInvariant().Replace("&", " and ");
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        return sb.ToString();
    }

    /// <summary>The (...) tags of a No-Intro / Redump name, e.g. ["USA", "En,Ja", "Rev 2"].</summary>
    public static IReadOnlyList<string> Tags(string name) =>
        ParenTagRegex().Matches(name).Select(m => m.Groups[1].Value.Trim()).ToList();

    /// <summary>What sets one version of a game apart: "Zelda (U) (V1.2) [a1]" -> "USA, V1.2, a1".</summary>
    public static string Version(string name) => string.Join(", ", AnyTagRegex().Matches(name)
        .Select(m => m.Groups[1].Value.Trim())
        .Where(t => t.Length > 0 && t != "!") // [!] marks a good copy
        .Select(t => t switch { "U" => "USA", "E" => "Europe", "J" => "Japan", "W" => "World", _ => t }));

    /// <summary>Lower for the versions most people want: finished ones before betas and changed copies, then American ones.</summary>
    public static int VersionRank(string name)
    {
        var tags = AnyTagRegex().Matches(name).Select(m => m.Groups[1].Value.Trim()).ToList();
        bool Has(params string[] words) => tags.Any(t => words.Any(w => t.Contains(w, StringComparison.OrdinalIgnoreCase)));
        int rank = tags.Count(t => t != "!");
        if (Has("Beta", "Proto", "Demo", "Sample", "Kiosk", "Pirate", "Competition") || AltCopyRegex().IsMatch(name)) rank += 100;
        if (!Has("USA", "World") && !tags.Contains("U") && !tags.Contains("W")) rank += 50;
        return rank;
    }

    [GeneratedRegex(@"[\(\[]([^\)\]]*)[\)\]]")]
    private static partial Regex AnyTagRegex();

    /// <summary>The marks for copies that are changed or bad, such as [a1], [b2] or [h1C].</summary>
    [GeneratedRegex(@"\[[abhopft]\d*\w?\]", RegexOptions.IgnoreCase)]
    private static partial Regex AltCopyRegex();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\(([^\)]*)\)")]
    private static partial Regex ParenTagRegex();

    [GeneratedRegex(@"\s*\(Track 0*1\)$", RegexOptions.IgnoreCase)]
    private static partial Regex FirstTrackRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRegex();

    [GeneratedRegex(@"^(.+?), (The|A|An)((?:\s*[-:].*)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex ArticleRegex();
}
