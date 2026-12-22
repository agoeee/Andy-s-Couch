using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AndysCouch.Core;

/// <summary>Picks the libretro-thumbnails image that belongs to a game.</summary>
public static class BoxArtMatcher
{
    static readonly string[] RegionPreference = { "USA", "World", "Europe", "Japan" };

    /// <summary>libretro-thumbnails replaces these characters with '_' in file names.</summary>
    public static string LibretroFileName(string name)
    {
        var chars = name.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if ("&*/:`<>?\\|\"".Contains(chars[i])) chars[i] = '_';
        return new string(chars);
    }

    /// <summary>
    /// Returns the best thumbnail name (without .png) for a game, or null.
    /// Exact file-name matches win; otherwise the titles must match once tags and punctuation are dropped,
    /// and USA releases are preferred.
    /// </summary>
    public static string? FindBest(string gameName, IReadOnlyCollection<string> available) => new Index(available).FindBest(gameName);

    /// <summary>A list of thumbnail names prepared for many lookups.</summary>
    public sealed class Index
    {
        readonly Dictionary<string, string> _byName = new(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _exact;
        readonly ILookup<string, string> _byTitle;

        public Index(IReadOnlyCollection<string> available)
        {
            _exact = available.ToHashSet();
            foreach (var a in available) _byName.TryAdd(a, a);
            _byTitle = available.ToLookup(TitleCleaner.MatchKey);
        }

        /// <inheritdoc cref="BoxArtMatcher.FindBest"/>
        public string? FindBest(string gameName)
        {
            var exact = LibretroFileName(gameName);
            if (_exact.Contains(exact)) return exact;
            if (_byName.TryGetValue(exact, out var sameName)) return sameName;

            var key = TitleCleaner.MatchKey(gameName);
            if (key.Length == 0) return null;
            var wantedTags = TitleCleaner.Tags(gameName);

            string? best = null;
            int bestScore = int.MinValue;
            foreach (var a in _byTitle[key])
            {
                var score = Score(TitleCleaner.Tags(a), wantedTags);
                if (score > bestScore || (score == bestScore && string.CompareOrdinal(a, best) < 0))
                {
                    best = a;
                    bestScore = score;
                }
            }
            return best;
        }
    }

    static int Score(IReadOnlyList<string> tags, IReadOnlyList<string> wanted)
    {
        int score = 0;
        // Same region as the user's file is the strongest signal.
        foreach (var t in tags)
            if (wanted.Any(w => string.Equals(w, t, StringComparison.OrdinalIgnoreCase))) score += 50;

        var regionTag = tags.FirstOrDefault() ?? "";
        for (int i = 0; i < RegionPreference.Length; i++)
            if (regionTag.Contains(RegionPreference[i], StringComparison.OrdinalIgnoreCase))
            {
                score += 20 - i * 5;
                break;
            }

        // Fewer extra tags (no "Beta", "Demo", "Rev 1") means the plain retail release.
        score -= tags.Count * 2;
        if (tags.Any(t => t.Contains("Beta", StringComparison.OrdinalIgnoreCase) ||
                          t.Contains("Demo", StringComparison.OrdinalIgnoreCase) ||
                          t.Contains("Proto", StringComparison.OrdinalIgnoreCase) ||
                          t.Contains("Kiosk", StringComparison.OrdinalIgnoreCase)))
            score -= 30;
        return score;
    }
}

/// <summary>Downloads box art from the libretro-thumbnails project on GitHub.</summary>
public sealed class BoxArtService : IDisposable
{
    readonly HttpClient _http;
    readonly string _cacheRoot;

    public BoxArtService(string cacheRoot, HttpClient? http = null)
    {
        _cacheRoot = cacheRoot;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AndysCouch", "1.0"));
    }

    public string ArtFolder(GameSystem system) => Path.Combine(_cacheRoot, system.Id);

    /// <summary>Where a game's art lives: next to the game file if the user put one there, otherwise the cache.</summary>
    public string? FindLocalArt(GameSystem system, RomEntry rom)
    {
        var dir = Path.GetDirectoryName(rom.Path) ?? "";
        foreach (var name in new[] { Path.GetFileNameWithoutExtension(rom.Path), rom.SourceName })
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg" })
            {
                var p = Path.Combine(dir, name + ext);
                if (File.Exists(p)) return p;
            }
        var cached = Path.Combine(ArtFolder(system), SafeFileName(rom.SourceName) + ".png");
        return IsPicture(cached) ? cached : null;
    }

    /// <summary>Whether a downloaded file is there and really is a picture. Older versions could save something else.</summary>
    static bool IsPicture(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            var head = new byte[4];
            return f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && IsPicture(head);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>PNG, or JPEG, which some of the collection's ".png" files are.</summary>
    static bool IsPicture(ReadOnlySpan<byte> data) => data.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']) || data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);

    /// <summary>
    /// Downloads one cover, or null if it isn't a picture. Covers shared by several versions of a game are links in
    /// the repo, and GitHub gives the name of the other file instead of its contents.
    /// </summary>
    async Task<byte[]?> GetCoverAsync(string repo, string name, CancellationToken ct)
    {
        for (int hop = 0; hop < 4; hop++)
        {
            var bytes = await _http.GetByteArrayAsync($"https://raw.githubusercontent.com/libretro-thumbnails/{repo}/master/Named_Boxarts/{Uri.EscapeDataString(name)}.png", ct).ConfigureAwait(false);
            if (IsPicture(bytes)) return bytes;
            if (bytes.Length > 1024) return null;
            var link = Encoding.UTF8.GetString(bytes).Trim();
            if (!link.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return null;
            name = link[(link.LastIndexOf('/') + 1)..^4];
        }
        return null;
    }

    /// <summary>Downloads art for every game that has none. Reports (done, total). Returns how many were found.</summary>
    public async Task<int> DownloadMissingAsync(GameSystem system, IReadOnlyList<RomEntry> roms,
        IProgress<(int done, int total)>? progress, CancellationToken ct)
    {
        var missing = roms.Where(r => FindLocalArt(system, r) is null).ToList();
        if (missing.Count == 0 || string.IsNullOrWhiteSpace(system.LibretroRepo)) return 0;

        var names = new BoxArtMatcher.Index(await GetAvailableNamesAsync(system.LibretroRepo, ct).ConfigureAwait(false));
        Directory.CreateDirectory(ArtFolder(system));
        int found = 0, done = 0;
        await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (rom, token) =>
        {
            var match = names.FindBest(rom.SourceName);
            if (match is not null)
            {
                try
                {
                    if (await GetCoverAsync(system.LibretroRepo, match, token).ConfigureAwait(false) is { } bytes)
                    {
                        var dest = Path.Combine(ArtFolder(system), SafeFileName(rom.SourceName) + ".png");
                        // Written under another name first, so a couch closed halfway leaves no broken picture behind.
                        await File.WriteAllBytesAsync(dest + ".part", bytes, token).ConfigureAwait(false);
                        File.Move(dest + ".part", dest, overwrite: true);
                        Interlocked.Increment(ref found);
                    }
                }
                catch (HttpRequestException) { /* skip this one */ }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { /* it took too long: skip this one too */ }
            }
            progress?.Report((Interlocked.Increment(ref done), missing.Count));
        }).ConfigureAwait(false);
        return found;
    }

    /// <summary>Lists the box art names in a libretro-thumbnails repo, cached on disk for a week.</summary>
    async Task<HashSet<string>> GetAvailableNamesAsync(string repo, CancellationToken ct)
    {
        var cacheFile = Path.Combine(_cacheRoot, $"{repo}.names.json");
        if (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < TimeSpan.FromDays(7))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<List<string>>(await File.ReadAllTextAsync(cacheFile, ct).ConfigureAwait(false));
                if (cached is { Count: > 0 }) return new HashSet<string>(cached);
            }
            catch (JsonException) { /* cut off while it was being saved: get it again */ }
        }

        // Read the repo's top folder to find Named_Boxarts, then list only that folder.
        var root = await GetTreeAsync($"https://api.github.com/repos/libretro-thumbnails/{repo}/git/trees/master", ct).ConfigureAwait(false);
        var boxSha = root.FirstOrDefault(e => e.path == "Named_Boxarts" && e.type == "tree").sha
            ?? throw new InvalidOperationException($"No Named_Boxarts folder in {repo}.");
        var entries = await GetTreeAsync($"https://api.github.com/repos/libretro-thumbnails/{repo}/git/trees/{boxSha}", ct).ConfigureAwait(false);

        var names = entries
            .Where(e => e.type == "blob" && e.path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.path[..^4])
            .ToList();
        Directory.CreateDirectory(_cacheRoot);
        await File.WriteAllTextAsync(cacheFile, JsonSerializer.Serialize(names), ct).ConfigureAwait(false);
        return new HashSet<string>(names);
    }

    async Task<List<(string path, string type, string sha)>> GetTreeAsync(string url, CancellationToken ct)
    {
        using var stream = await _http.GetStreamAsync(url, ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var list = new List<(string, string, string)>();
        foreach (var e in doc.RootElement.GetProperty("tree").EnumerateArray())
            list.Add((e.GetProperty("path").GetString() ?? "", e.GetProperty("type").GetString() ?? "", e.GetProperty("sha").GetString() ?? ""));
        return list;
    }

    static readonly HashSet<char> BadFileNameChars =
        Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();

    public static string SafeFileName(string name) =>
        new(name.Select(c => BadFileNameChars.Contains(c) ? '_' : c).ToArray());

    public void Dispose() => _http.Dispose();
}
