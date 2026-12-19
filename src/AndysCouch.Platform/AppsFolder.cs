using System.Runtime.Versioning;
using AndysCouch.Core;

namespace AndysCouch.Platform;

/// <summary>32-bit premultiplied BGRA pixels, top row first. Ready for WPF's Pbgra32 format.</summary>
public sealed record IconPixels(int Width, int Height, int Stride, byte[] Pixels);

/// <summary>Reads the Windows Start menu app list (shell:AppsFolder), the same list Get-StartApps shows.</summary>
[SupportedOSPlatform("windows")]
public static class AppsFolder
{
    /// <summary>Lists installed apps. Runs on its own STA thread because the Shell objects require it.</summary>
    public static Task<List<AppEntry>> GetAppsAsync() => RunSta(() =>
    {
        var list = new List<AppEntry>();
        var shellType = Type.GetTypeFromProgID("Shell.Application")
            ?? throw new InvalidOperationException("Shell.Application is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            foreach (dynamic item in folder.Items())
            {
                string name = item.Name;
                string id = item.Path;
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
                    list.Add(new AppEntry(name, id));
            }
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
        return list;
    });

    static readonly Queue<(string appId, int size, TaskCompletionSource<IconPixels?> done)> IconQueue = new();
    static int _iconThreads;

    /// <summary>
    /// An app's icon, or null if it has none. The Shell needs threads of its own kind for this, so a couple are
    /// started when there are icons to load, and end when there are no more.
    /// </summary>
    public static Task<IconPixels?> GetIconAsync(string appId, int size)
    {
        var done = new TaskCompletionSource<IconPixels?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (IconQueue)
        {
            IconQueue.Enqueue((appId, size, done));
            if (_iconThreads < 2)
            {
                _iconThreads++;
                _ = RunSta(LoadQueuedIcons);
            }
        }
        return done.Task;
    }

    static bool LoadQueuedIcons()
    {
        while (true)
        {
            (string appId, int size, TaskCompletionSource<IconPixels?> done) next;
            lock (IconQueue)
                if (!IconQueue.TryDequeue(out next))
                {
                    _iconThreads--;
                    return true;
                }
            try { next.done.SetResult(TryGetIcon(next.appId, next.size)); }
            catch (Exception ex) { next.done.SetException(ex); }
        }
    }

    static IconPixels? TryGetIcon(string appId, int size)
    {
        var iid = Native.IID_IShellItemImageFactory;
        // Programs that aren't in the Start menu, like most emulators, have their icon in the .exe itself.
        if ((Native.SHCreateItemFromParsingName("shell:AppsFolder\\" + appId, IntPtr.Zero, ref iid, out var factory) != 0 || factory is null) &&
            (!Path.IsPathRooted(appId) || Native.SHCreateItemFromParsingName(appId, IntPtr.Zero, ref iid, out factory) != 0 || factory is null))
            return null;
        try
        {
            var sz = new Native.SIZE { cx = size, cy = size };
            if (factory.GetImage(sz, Native.SIIGBF.IconOnly | Native.SIIGBF.BiggerSizeOk, out var hbmp) != 0 || hbmp == IntPtr.Zero)
                return null;
            try { return ToPixels(hbmp); }
            finally { Native.DeleteObject(hbmp); }
        }
        catch
        {
            return null;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.ReleaseComObject(factory);
        }
    }

    static IconPixels? ToPixels(IntPtr hbmp)
    {
        if (Native.GetObject(hbmp, System.Runtime.InteropServices.Marshal.SizeOf<Native.BITMAP>(), out var bm) == 0)
            return null;
        int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
        if (w <= 0 || h <= 0) return null;

        var header = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h, // negative = top row first
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0, // BI_RGB
        };
        int stride = w * 4;
        var pixels = new byte[stride * h];
        var hdc = Native.GetDC(IntPtr.Zero);
        try
        {
            if (Native.GetDIBits(hdc, hbmp, 0, (uint)h, pixels, ref header, 0) == 0) return null;
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, hdc);
        }

        // Some icons come back without an alpha channel (every alpha byte 0): make them opaque.
        bool anyAlpha = false;
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha)
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;

        return new IconPixels(w, h, stride, pixels);
    }

    internal static Task<T> RunSta<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        })
        { IsBackground = true, Name = "AndysCouch shell" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }
}
