using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace AndysCouch.Platform;

/// <summary>What identifies an app's windows: a Store app ID, an .exe path, or both.</summary>
public sealed record WindowTarget(string? AppUserModelId, string? ExePath);

/// <summary>Finds, shows and closes the main windows of other apps.</summary>
[SupportedOSPlatform("windows")]
public static class AppWindows
{
    /// <summary>The visible main window of an app that is already running, or zero.</summary>
    public static IntPtr Find(WindowTarget target)
    {
        IntPtr found = IntPtr.Zero;
        int myPid = Environment.ProcessId;
        EnumWindows((hwnd, _) =>
        {
            if (!IsCandidate(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == myPid) return true;
            if (Matches(hwnd, target)) { found = hwnd; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Waits for an app's window to appear after launching it. Zero if none appeared in time.</summary>
    public static async Task<IntPtr> WaitForAsync(WindowTarget target, TimeSpan timeout, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var hwnd = Find(target);
            if (hwnd != IntPtr.Zero) return hwnd;
            await Task.Delay(250, ct).ConfigureAwait(false);
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// For apps Windows can't identify: waits for any other app's window to come to the front.
    /// Zero if nothing did in time.
    /// </summary>
    public static async Task<IntPtr> WaitForNewForegroundAsync(IntPtr ignore, TimeSpan timeout, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        int myPid = Environment.ProcessId;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != ignore && IsCandidate(fg) && GetAppProcessId(fg) is int pid && pid != 0 && pid != myPid)
                return fg;
            await Task.Delay(250, ct).ConfigureAwait(false);
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Restores the window, brings it to the front, and makes it borderless full screen over the whole
    /// monitor (or just maximizes it). Games pass false for both, since they manage their own full screen.
    /// </summary>
    public static async Task PresentAsync(IntPtr hwnd, bool maximize, bool fullScreen)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        WindowFocus.Bring(hwnd);

        if (fullScreen) await EnterFullScreenAsync(hwnd).ConfigureAwait(false);
        else if (maximize && !IsFullScreen(hwnd)) ShowWindow(hwnd, SW_MAXIMIZE);
    }

    /// <summary>
    /// Uses the app's own full screen where there is a shortcut for it, because that also hides title bars
    /// the app draws itself. Everything else gets its window frame removed and is sized to the monitor.
    /// </summary>
    static async Task EnterFullScreenAsync(IntPtr hwnd)
    {
        byte[]? shortcut = ClassName(hwnd) switch
        {
            // Edge and Chrome, web apps hosted by them (Netflix), and Electron apps.
            var c when c.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) => [VK_F11],
            // Windows' own "full screen" for UWP Store apps.
            "ApplicationFrameWindow" => [VK_LWIN, VK_SHIFT, VK_RETURN],
            _ => null,
        };

        if (shortcut is not null)
        {
            // These shortcuts are toggles. Let a window that is already full screen finish restoring first,
            // or pressing the keys would take it back out.
            if (await WaitForFullScreenAsync(hwnd, TimeSpan.FromMilliseconds(500)).ConfigureAwait(false)) return;
            if (GetForegroundWindow() == hwnd)
            {
                PressKeys(shortcut);
                if (await WaitForFullScreenAsync(hwnd, TimeSpan.FromSeconds(2)).ConfigureAwait(false)) return;
            }
        }

        // Some apps put their frame or size back while they are still starting, so check that it stuck.
        for (int attempt = 0; attempt < 3 && Exists(hwnd) && !IsFullScreen(hwnd); attempt++)
        {
            RemoveFrameAndCover(hwnd);
            await Task.Delay(250).ConfigureAwait(false);
        }
    }

    static async Task<bool> WaitForFullScreenAsync(IntPtr hwnd, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!IsFullScreen(hwnd))
        {
            if (DateTime.UtcNow >= deadline || !Exists(hwnd)) return false;
            await Task.Delay(50).ConfigureAwait(false);
        }
        return true;
    }

    static void RemoveFrameAndCover(IntPtr hwnd)
    {
        if (!TryGetMonitorRect(hwnd, out var m)) return;
        if (IsZoomed(hwnd)) ShowWindow(hwnd, SW_RESTORE); // a maximized window is kept off the taskbar
        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style & ~(WS_CAPTION | WS_THICKFRAME)));
        SetWindowPos(hwnd, IntPtr.Zero, m.left, m.top, m.right - m.left, m.bottom - m.top,
            SWP_NOOWNERZORDER | SWP_FRAMECHANGED);
    }

    static void PressKeys(byte[] keys)
    {
        foreach (var k in keys) keybd_event(k, 0, 0, UIntPtr.Zero);
        foreach (var k in keys.Reverse()) keybd_event(k, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    public static void Minimize(IntPtr hwnd) => ShowWindow(hwnd, SW_MINIMIZE);

    /// <summary>Asks the window to close the way its own X button would.</summary>
    public static void RequestClose(IntPtr hwnd) => PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    public static bool Exists(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindow(hwnd);

    /// <summary>The window exists and is visible (minimized counts as visible).</summary>
    public static bool IsShown(IntPtr hwnd) => Exists(hwnd) && IsWindowVisible(hwnd);

    public static bool IsForeground(IntPtr hwnd) => GetForegroundWindow() == hwnd;

    public static IntPtr Foreground() => GetForegroundWindow();

    /// <summary>
    /// The process that really owns a window. Store apps live inside an ApplicationFrameHost window,
    /// so for those it's the process of the CoreWindow inside it.
    /// </summary>
    public static int GetAppProcessId(IntPtr hwnd)
    {
        if (ClassName(hwnd) == "ApplicationFrameWindow")
        {
            var core = FindWindowEx(hwnd, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
            if (core != IntPtr.Zero)
            {
                GetWindowThreadProcessId(core, out uint corePid);
                return (int)corePid;
            }
            return 0; // a frame with no app inside (suspended or starting up)
        }
        GetWindowThreadProcessId(hwnd, out uint pid);
        return (int)pid;
    }

    public static Process? TryGetProcess(int pid)
    {
        try { return pid == 0 ? null : Process.GetProcessById(pid); }
        catch (ArgumentException) { return null; }
    }

    public static bool CursorPosition(out int x, out int y)
    {
        bool ok = GetCursorPos(out var p);
        x = p.X; y = p.Y;
        return ok;
    }

    /// <summary>Lets a window show on top without taking focus from the app underneath, and hides it from Alt+Tab.</summary>
    public static void MakeNoActivate(IntPtr hwnd)
    {
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
    }

    /// <summary>
    /// Makes a window that hides others count as see-through (254/255 opaque, which looks solid). Edge and
    /// Chrome ignore key presses, including F11, while a fully opaque window covers them completely.
    /// </summary>
    public static void SetSeeThrough(IntPtr hwnd, bool on)
    {
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(on ? ex | WS_EX_LAYERED : ex & ~WS_EX_LAYERED));
        if (on) SetLayeredWindowAttributes(hwnd, 0, 254, LWA_ALPHA);
    }

    // ---------------------------------------------------------------- matching

    static bool IsCandidate(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd)) return false;
        if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return false;
        if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return false;
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        return GetWindowTextLength(hwnd) > 0;
    }

    /// <summary>
    /// True when the window's process is the app itself. False for web apps such as Netflix, whose window
    /// belongs to the shared Edge browser process, so ending that process would close the user's browser too.
    /// </summary>
    public static bool OwnsProcess(IntPtr hwnd, WindowTarget target) => ProcessMatches(GetAppProcessId(hwnd), target);

    static bool Matches(IntPtr hwnd, WindowTarget target)
    {
        // The ID on the window itself is what the taskbar groups by, and it's the only thing that
        // identifies web apps: their process is plain msedge.exe.
        var windowId = WindowAppId(hwnd);
        if (target.AppUserModelId is not null &&
            string.Equals(windowId, target.AppUserModelId, StringComparison.OrdinalIgnoreCase))
            return true;
        // A Store web app's window is never the desktop program that happens to host it.
        if (target.AppUserModelId is null && windowId?.Contains('!') == true) return false;
        return ProcessMatches(GetAppProcessId(hwnd), target);
    }

    /// <summary>The app ID set on a window (System.AppUserModel.ID), or null if it has none.</summary>
    static string? WindowAppId(IntPtr hwnd)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store is null) return null;
        try
        {
            var key = PKEY_AppUserModel_ID;
            if (store.GetValue(ref key, out var value) != 0) return null;
            try { return value.vt == VT_LPWSTR ? Marshal.PtrToStringUni(value.p1) : null; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    static bool ProcessMatches(int pid, WindowTarget target)
    {
        if (pid == 0) return false;
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return false;
        try
        {
            if (target.AppUserModelId is not null)
            {
                uint len = 512;
                var sb = new StringBuilder((int)len);
                if (GetApplicationUserModelId(h, ref len, sb) == 0 &&
                    string.Equals(sb.ToString(), target.AppUserModelId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (target.ExePath is not null)
            {
                uint size = 1024;
                var sb = new StringBuilder((int)size);
                if (QueryFullProcessImageName(h, 0, sb, ref size) &&
                    string.Equals(Path.GetFullPath(sb.ToString()), Path.GetFullPath(target.ExePath), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch (Exception) { return false; }
        finally { CloseHandle(h); }
    }

    /// <summary>
    /// The window is exactly the size of its monitor and has no frame. Size alone isn't enough: Edge reopens
    /// a web app at its last size, which can be the whole monitor with the title bar still showing.
    /// </summary>
    static bool IsFullScreen(IntPtr hwnd) =>
        !IsIconic(hwnd) && !HasFrame(hwnd) && GetWindowRect(hwnd, out var r) && TryGetMonitorRect(hwnd, out var m) &&
        r.left == m.left && r.top == m.top && r.right == m.right && r.bottom == m.bottom;

    /// <summary>UWP frames are left out: Windows manages theirs and may keep the style bits in full screen.</summary>
    static bool HasFrame(IntPtr hwnd) =>
        (GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64() & WS_CAPTION) == WS_CAPTION && ClassName(hwnd) != "ApplicationFrameWindow";

    static bool TryGetMonitorRect(IntPtr hwnd, out RECT rect)
    {
        var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        bool ok = GetMonitorInfo(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref mi);
        rect = mi.rcMonitor;
        return ok;
    }

    static string ClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    // ---------------------------------------------------------------- Win32

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public uint cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    const int SW_MAXIMIZE = 3, SW_MINIMIZE = 6, SW_RESTORE = 9;
    const uint GW_OWNER = 4;
    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000;
    const long WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x00080000;
    const uint LWA_ALPHA = 2;
    const int DWMWA_CLOAKED = 14;
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    const uint WM_CLOSE = 0x0010;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    const uint SWP_FRAMECHANGED = 0x0020, SWP_NOOWNERZORDER = 0x0200;
    const byte VK_LWIN = 0x5B, VK_SHIFT = 0x10, VK_RETURN = 0x0D, VK_F11 = 0x7A;
    const uint KEYEVENTF_KEYUP = 0x0002;

    const ushort VT_LPWSTR = 31;

    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p1, p2; }

    static readonly PROPERTYKEY PKEY_AppUserModel_ID = new() { fmtid = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, out IPropertyStore? store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT value);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr h, ref uint length, StringBuilder id);
}
