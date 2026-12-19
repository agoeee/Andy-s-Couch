using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace AndysCouch.Core;

/// <summary>
/// Looks inside a game file to see which console it's for. GameCube, Wii and Dreamcast games can then share
/// one folder, although they use the same file types as each other and as other consoles. PlayStation 2 and Xbox
/// discs are recognised too, for when those systems are added, and to keep them away from other added systems.
/// </summary>
public static partial class DiscIdentifier
{
    public const string GameCube = "gamecube", Wii = "wii", Dreamcast = "dreamcast", PlayStation2 = "ps2", Xbox = "xbox";

    const uint GameCubeMagic = 0xC2339F3D, WiiMagic = 0x5D1C9EA3;

    /// <summary>The system ID of the console a file is for, or null if it isn't a game for any of them. Throws if it's in use (<see cref="IsInUse"/>).</summary>
    public static string? Identify(string path)
    {
        try
        {
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".gdi" or ".cdi" => Dreamcast, // only the Dreamcast has these
                ".cue" => IsDreamcastCue(path) ? Dreamcast : null,
                ".chd" => IsCdChd(path) ? Dreamcast : null,
                _ => IdentifyNintendo(path) ?? (IsXbox(path) ? Xbox : IsPlayStation2(path) ? PlayStation2 : null),
            };
        }
        catch (Exception ex) when (!IsInUse(ex) && ex is (IOException or UnauthorizedAccessException or ArgumentException))
        {
            return null;
        }
    }

    /// <summary>Another program has the file open, most likely because it's still being copied, downloaded or unpacked.</summary>
    public static bool IsInUse(Exception ex) => ex is IOException && (ex.HResult & 0xFFFF) is (32 or 33);

    /// <summary>
    /// A .bin can be nearly anything, such as one track of a CD. Genesis cartridges say SEGA at 0x100, and the
    /// biggest is a few megabytes.
    /// </summary>
    public static bool IsGenesisCartridge(string path)
    {
        using var f = File.OpenRead(path);
        if (f.Length > 16 << 20) return false;
        return Read(f, 0x100, 5).AsSpan().IndexOf("SEGA"u8) >= 0 && Read(f, 0, 15).AsSpan().IndexOf("SEGA SEGAKATANA"u8) < 0;
    }

    static string? IdentifyNintendo(string path)
    {
        using var f = File.OpenRead(path);
        var head = Read(f, 0, 0x60);
        if (head.Length < 0x60) return null;

        switch (Encoding.Latin1.GetString(head, 0, 4))
        {
            case "RVZ\x01" or "WIA\x01": // the disc type is the first thing in the second header
                return BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(0x48)) switch { 1 => GameCube, 2 => Wii, _ => null };
            case "\x01\xC0\x0B\xB1": // GCZ
                return BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4)) switch { 0 => GameCube, 1 => Wii, _ => null };
            case "\xAE\x0F\x38\xA2": // TGC
                return GameCube;
            case "CISO":
                return FromDiscHeader(Read(f, 0x8000, 0x20));
            case "WBFS":
                return FromDiscHeader(Read(f, 1L << Math.Min((int)head[8], 20), 0x20));
            case "\0\0\0\x20" when head[4] == 'I' && head[5] is (byte)'s' or (byte)'b': // WAD (WiiWare and Virtual Console)
                return Wii;
            default:
                return FromDiscHeader(head);
        }
    }

    /// <summary>An Xbox disc names itself in sector 32 of its game partition, which is the whole file or comes after a short video.</summary>
    static bool IsXbox(string path)
    {
        using var f = File.OpenRead(path);
        foreach (long partition in new[] { 0, 0x18300000L })
            if (Read(f, partition + 32 * 2048, 20).AsSpan().SequenceEqual("MICROSOFT*XBOX*MEDIA"u8)) return true;
        return false;
    }

    /// <summary>A PlayStation 2 disc has a SYSTEM.CNF in its top folder with a BOOT2 line. (The first PlayStation's says BOOT.)</summary>
    static bool IsPlayStation2(string path)
    {
        using var f = File.OpenRead(path);
        // DVDs and plain images have sectors of 2048 bytes. Copies of CDs have 2352, with the data 24 or 16 bytes in.
        foreach (var (sector, skip) in new[] { (2048, 0), (2352, 24), (2352, 16) })
        {
            byte[] Sector(uint number) => Read(f, (long)number * sector + skip, 2048);

            var volume = Sector(16);
            if (volume.Length < 2048 || !volume.AsSpan(1).StartsWith("CD001"u8)) continue;
            uint folder = BinaryPrimitives.ReadUInt32LittleEndian(volume.AsSpan(158)), size = BinaryPrimitives.ReadUInt32LittleEndian(volume.AsSpan(166));
            for (uint i = 0; i < Math.Min((size + 2047L) / 2048, 32); i++) // the size is often less than a sector
            {
                var entries = Sector(folder + i);
                // Each entry starts with its length. Zero means the rest of the sector is empty.
                for (int at = 0; at + 33 < entries.Length && entries[at] >= 34; at += entries[at])
                {
                    int length = entries[at + 32];
                    if (at + 33 + length > entries.Length) break;
                    if (!entries.AsSpan(at + 33, length).StartsWith("SYSTEM.CNF"u8)) continue;
                    return Sector(BinaryPrimitives.ReadUInt32LittleEndian(entries.AsSpan(at + 2))).AsSpan().IndexOf("BOOT2"u8) >= 0;
                }
            }
            return false;
        }
        return false;
    }

    static string? FromDiscHeader(byte[] h)
    {
        if (h.Length < 0x20) return null;
        if (BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(0x18)) == WiiMagic) return Wii;
        return BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(0x1C)) == GameCubeMagic ? GameCube : null;
    }

    /// <summary>A .cue is used for CDs of many consoles. Dreamcast ones have a high density area, or Sega's name at the start of a track.</summary>
    static bool IsDreamcastCue(string path)
    {
        if (new FileInfo(path).Length > 1 << 20) return false;
        var text = File.ReadAllText(path);
        if (text.Contains("HIGH-DENSITY AREA", StringComparison.OrdinalIgnoreCase)) return true;

        var folder = Path.GetDirectoryName(path) ?? "";
        foreach (Match m in CueFileRegex().Matches(text))
        {
            var track = Path.Combine(folder, m.Groups[1].Value);
            if (!File.Exists(track)) continue;
            using var f = File.OpenRead(track);
            // A track can start with a two second gap: 150 sectors of 2352 bytes.
            if (Read(f, 0, 152 * 2352).AsSpan().IndexOf("SEGA SEGAKATANA"u8) >= 0) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether a .chd holds a CD or GD-ROM rather than a hard disk, DVD or arcade board. Which console a CD is for
    /// can't be seen without unpacking it, so CDs are taken to be Dreamcast games.
    /// </summary>
    static bool IsCdChd(string path)
    {
        using var f = File.OpenRead(path);
        var head = Read(f, 0, 0x40);
        if (head.Length < 0x40 || !head.AsSpan().StartsWith("MComprHD"u8)) return false;
        if (BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(12)) != 5) return true; // older versions keep this elsewhere
        var tag = Read(f, (long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(0x30)), 4);
        return Encoding.Latin1.GetString(tag) is "CHGD" or "CHGT" or "CHT2" or "CHTR" or "CHCD";
    }

    static byte[] Read(FileStream f, long offset, int count)
    {
        if (offset < 0 || offset >= f.Length) return [];
        f.Position = offset;
        var buffer = new byte[count];
        int got = f.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
        return got == count ? buffer : buffer[..got];
    }

    [GeneratedRegex("^\\s*FILE\\s+\"?(.+?)\"?\\s+BINARY", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex CueFileRegex();
}
