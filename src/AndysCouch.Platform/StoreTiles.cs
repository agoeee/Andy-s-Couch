using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AndysCouch.Core;

namespace AndysCouch.Platform;

/// <summary>Full paths of a Store app's tile images, plus its tile colour.</summary>
public sealed record StoreTileArt(string? WideLogoPath, string? SquareLogoPath, string? BackgroundColor);

[SupportedOSPlatform("windows")]
public static class StoreTiles
{
    /// <summary>Looks up the wide banner and square logo a Store app ships with. Null for desktop apps or if anything is missing.</summary>
    public static StoreTileArt? TryGet(string aumid)
    {
        var parts = StoreManifest.SplitAumid(aumid);
        if (parts is null) return null;

        var roots = GetPackageRoots(parts.Value.Family);
        foreach (var root in roots)
        {
            var manifestPath = Path.Combine(root, "AppxManifest.xml");
            if (!File.Exists(manifestPath)) continue;

            string xml;
            try { xml = File.ReadAllText(manifestPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }

            var info = StoreManifest.ParseTile(xml, parts.Value.AppId);
            if (info is null) continue;

            // Scaled images may live in a separate resource package of the same family, so search every root.
            var wide = info.WideLogo is null ? null : StoreManifest.ResolveAsset(roots, info.WideLogo);
            var square = info.SquareLogo is null ? null : StoreManifest.ResolveAsset(roots, info.SquareLogo);
            return new StoreTileArt(wide, square, info.BackgroundColor);
        }
        return null;
    }

    /// <summary>Install folders of every package in a family (the app itself and its resource packages).</summary>
    static List<string> GetPackageRoots(string family)
    {
        var roots = new List<string>();
        try
        {
            uint count = 0, bufferLength = 0;
            int rc = GetPackagesByPackageFamily(family, ref count, IntPtr.Zero, ref bufferLength, IntPtr.Zero);
            if (rc != ERROR_INSUFFICIENT_BUFFER || count == 0) return roots;

            var names = Marshal.AllocHGlobal(IntPtr.Size * (int)count);
            var buffer = Marshal.AllocHGlobal((int)bufferLength * 2);
            try
            {
                if (GetPackagesByPackageFamily(family, ref count, names, ref bufferLength, buffer) != 0) return roots;
                for (int i = 0; i < count; i++)
                {
                    var fullName = Marshal.PtrToStringUni(Marshal.ReadIntPtr(names, i * IntPtr.Size));
                    if (fullName is null) continue;
                    var path = GetPackagePath(fullName);
                    if (path is not null) roots.Add(path);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(names);
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (EntryPointNotFoundException) { /* very old Windows */ }

        // Put the folder that holds the manifest for the main app first.
        roots.Sort((a, b) => File.Exists(Path.Combine(b, "AppxManifest.xml")).CompareTo(File.Exists(Path.Combine(a, "AppxManifest.xml"))));
        return roots;
    }

    static string? GetPackagePath(string fullName)
    {
        uint length = 0;
        if (GetPackagePathByFullName(fullName, ref length, null) != ERROR_INSUFFICIENT_BUFFER || length == 0) return null;
        var sb = new char[length];
        if (GetPackagePathByFullName(fullName, ref length, sb) != 0) return null;
        return new string(sb, 0, (int)Math.Max(0, length - 1));
    }

    const int ERROR_INSUFFICIENT_BUFFER = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetPackagesByPackageFamily(string packageFamilyName, ref uint count, IntPtr packageFullNames, ref uint bufferLength, IntPtr buffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetPackagePathByFullName(string packageFullName, ref uint pathLength, [Out] char[]? path);
}
