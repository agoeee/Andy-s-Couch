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
        return stem;
    }

    /// <summary>"Legend of Zelda, The - The Wind Waker (USA) [!]" -> "The Legend of Zelda - The Wind Waker".</summary>
    public static string Display(string name)
    {
        var s = TagRegex().Replace(name, " ");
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

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\(([^\)]*)\)")]
    private static partial Regex ParenTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRegex();

    [GeneratedRegex(@"^(.+?), (The|A|An)((?:\s*[-:].*)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex ArticleRegex();
}
