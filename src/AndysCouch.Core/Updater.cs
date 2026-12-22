using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace AndysCouch.Core;

/// <summary>The newest build published on GitHub Releases.</summary>
/// <param name="Sha256">The checksum GitHub lists for the exe, in hex. Null if it lists none.</param>
public sealed record ReleaseInfo(int Build, string DownloadUrl, long Size, string? Sha256 = null);

/// <summary>
/// Checks GitHub Releases for a newer AndysCouch.exe, downloads it, and swaps it in for the running exe.
/// Releases are tagged "build-N" by the GitHub build; the exe carries N as the build part of its version (1.0.N).
/// </summary>
public sealed class Updater : IDisposable
{
    public const string AssetName = "AndysCouch.exe";
    readonly HttpClient _http;

    /// <summary>How long a download may stand still. The client's own timeout stops counting once a download has begun.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public Updater(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AndysCouch", "1.0"));
    }

    /// <summary>"build-12" -> 12.</summary>
    public static int? ParseBuild(string? tag)
    {
        if (tag is null || !tag.StartsWith("build-", StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse(tag.AsSpan(6), out var n) && n > 0 ? n : null;
    }

    /// <summary>Reads GitHub's "latest release" JSON. Null if it has no build tag or no AndysCouch.exe.</summary>
    public static ReleaseInfo? ParseLatest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var build = ParseBuild(root.TryGetProperty("tag_name", out var t) ? t.GetString() : null);
        if (build is null || !root.TryGetProperty("assets", out var assets)) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (!string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
            var url = a.GetProperty("browser_download_url").GetString();
            long size = a.TryGetProperty("size", out var s) ? s.GetInt64() : 0;
            const string prefix = "sha256:";
            var digest = a.TryGetProperty("digest", out var d) ? d.GetString() : null;
            var sha256 = digest is not null && digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? digest[prefix.Length..] : null;
            if (!string.IsNullOrEmpty(url)) return new ReleaseInfo(build.Value, url, size, sha256);
        }
        return null;
    }

    /// <summary>The newest release of owner/repo, or null if the repo has none (or isn't public).</summary>
    public async Task<ReleaseInfo?> GetLatestAsync(string ownerAndRepo, CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync($"https://api.github.com/repos/{ownerAndRepo}/releases/latest", ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return ParseLatest(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    /// <summary>
    /// Downloads the new exe next to the current one (so the swap is a quick rename). Reports 0-100.
    /// The file is only kept if it matches the checksum GitHub lists for it.
    /// </summary>
    public async Task<string> DownloadAsync(ReleaseInfo release, string currentExe, IProgress<int>? progress, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(release.Sha256)) throw new InvalidDataException("GitHub lists no checksum for this release, so it can't be checked.");
        var dest = currentExe + ".download";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var resp = await _http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? release.Size;

        await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var dst = File.Create(dest))
        {
            var buffer = new byte[81920];
            long done = 0;
            int read, lastPct = -1;
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            async Task<int> ReadAsync()
            {
                stall.CancelAfter(StallTimeout);
                try { return await src.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HttpRequestException("The download stopped."); }
            }
            while ((read = await ReadAsync().ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                hash.AppendData(buffer, 0, read);
                done += read;
                if (total > 0)
                {
                    int pct = (int)(done * 100 / total);
                    if (pct != lastPct) { progress?.Report(pct); lastPct = pct; }
                }
            }
        }

        bool matches = Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);
        if (!matches || !LooksLikeExe(dest))
        {
            File.Delete(dest);
            throw new InvalidDataException(matches ? "The download wasn't a valid program." : "The download doesn't match the release on GitHub. Try again.");
        }
        return dest;
    }

    /// <summary>A Windows program starts with "MZ" and the real one is several megabytes.</summary>
    public static bool LooksLikeExe(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < 1_000_000) return false;
        using var f = info.OpenRead();
        return f.ReadByte() == 'M' && f.ReadByte() == 'Z';
    }

    /// <summary>
    /// Puts the downloaded exe in place of the current one. Windows lets a running exe be renamed
    /// but not overwritten, so the current one becomes "AndysCouch.exe.old" (deleted on next start).
    /// If anything fails, the original is put back.
    /// </summary>
    public static void Swap(string currentExe, string downloaded)
    {
        var old = currentExe + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(currentExe, old);
        try
        {
            File.Move(downloaded, currentExe);
        }
        catch
        {
            File.Move(old, currentExe);
            throw;
        }
    }

    /// <summary>Removes the previous version left behind by <see cref="Swap"/>. Retries while it's still closing.</summary>
    public static async Task CleanupAsync(string currentExe)
    {
        foreach (var leftover in new[] { currentExe + ".old", currentExe + ".download" })
            for (int attempt = 0; attempt < 15 && File.Exists(leftover); attempt++)
            {
                try { File.Delete(leftover); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(2000).ConfigureAwait(false); }
            }
    }

    public void Dispose() => _http.Dispose();
}
