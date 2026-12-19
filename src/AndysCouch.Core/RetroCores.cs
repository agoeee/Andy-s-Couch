using System.IO.Compression;
using System.Net.Http.Headers;

namespace AndysCouch.Core;

/// <summary>
/// RetroArch needs a "core" for each console, and comes without any. This gets them from the server that
/// RetroArch's own Core Downloader uses, and puts them in the same folder.
/// </summary>
public sealed class RetroCores : IDisposable
{
    readonly HttpClient _http;

    public RetroCores(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AndysCouch", "1.0"));
    }

    /// <summary>Where a core belongs, e.g. "snes9x" -> ...\cores\snes9x_libretro.dll next to retroarch.exe.</summary>
    public static string PathFor(string retroArchExe, string core) =>
        Path.Combine(Path.GetDirectoryName(retroArchExe) ?? "", "cores", FileName(core));

    static string FileName(string core) => core + "_libretro.dll";

    /// <summary>Downloads a core to <paramref name="dest"/>. Nothing is left there if it fails.</summary>
    public async Task DownloadAsync(string core, string dest, CancellationToken ct = default)
    {
        if (core.Length == 0 || !core.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            throw new ArgumentException($"\"{core}\" isn't the name of a RetroArch core.");

        var url = $"https://buildbot.libretro.com/nightly/windows/x86_64/latest/{FileName(core)}.zip";
        using var zip = new MemoryStream(await _http.GetByteArrayAsync(url, ct).ConfigureAwait(false));
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var part = dest + ".download";
        try
        {
            Unpack(zip, FileName(core), part);
            File.Move(part, dest, overwrite: true);
        }
        finally { File.Delete(part); }
    }

    /// <summary>Takes one program file out of a zip.</summary>
    public static void Unpack(Stream zip, string name, string dest)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        var entry = archive.GetEntry(name) ?? throw new InvalidDataException($"The download has no {name}.");
        entry.ExtractToFile(dest, overwrite: true);
        using var f = File.OpenRead(dest);
        if (f.ReadByte() != 'M' || f.ReadByte() != 'Z') throw new InvalidDataException("The download wasn't a valid RetroArch core.");
    }

    public void Dispose() => _http.Dispose();
}
