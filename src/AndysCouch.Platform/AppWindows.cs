using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using AndysCouch.Core;

namespace AndysCouch.Platform;

/// <summary>What identifies an app's windows: a Store app ID, an .exe path, or both.</summary>
public sealed record WindowTarget
{
    public WindowTarget(string? appUserModelId, string? exePath)
    {
        AppUserModelId = appUserModelId;
        ExePath = string.IsNullOrWhiteSpace(exePath) ? null : Path.GetFullPath(exePath);
    }

    public string? AppUserModelId { get; }
    public string? ExePath { get; }
}

/// <summary>Finds, shows and closes the main windows of other apps.</summary>
[SupportedOSPlatform("windows")]
public static class AppWindows
{
    /// <summary>The visible main window of an app that is already running, or zero.</summary>
    public static IntPtr Find(WindowTarget target)
    {
        IntPtr found = IntPtr.Zero;
        ForEachAppWindow((hwnd, app) =>
        {
            if (!Matches(app, target)) return true;
            found = hwnd;
            return false;
        });
        return found;
    }

    /// <summary>Whether a window is one of the app's main windows.</summary>
    public static bool Belongs(IntPtr hwnd, WindowTarget target) =>
        hwnd != IntPtr.Zero && IsCandidate(hwnd) && Matches(Identify(hwnd), target);

    /// <summary>The app IDs and .exe paths of everything that has a window open. See <see cref="IsIn"/>.</summary>
    public static HashSet<string> OpenApps()
    {
        var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ForEachAppWindow((_, app) =>
        {
            if (app.WindowId is not null) open.Add(app.WindowId);
            if (app.ProcessId is not null) open.Add(app.ProcessId);
            if (app.ExePath is not null && !app.IsHostedStoreApp) open.Add(app.ExePath);
            return true;
        });
        return open;
    }

    /// <summary>Whether an app is in the set from <see cref="OpenApps"/>.</summary>
    public static bool IsIn(HashSet<string> openApps, WindowTarget target) =>
        (target.AppUserModelId is not null && openApps.Contains(target.AppUserModelId)) ||
        (target.ExePath is not null && openApps.Contains(target.ExePath));

    /// <summary>Visits other apps' main windows, front to back, until the callback returns false.</summary>
    static void ForEachAppWindow(Func<IntPtr, AppIdentity, bool> visit)
    {
        int myPid = Environment.ProcessId;
        EnumWindows((hwnd, _) =>
        {
            if (!IsCandidate(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == myPid) return true;
            return visit(hwnd, Identify(hwnd));
        }, IntPtr.Zero);
    }

    /// <summary>
    /// Waits for an app's window to appear after launching it. Zero if none appeared in time.
    /// Calls onMessageBox once if a message box stays in front for a second meanwhile.
    /// Gives up early if the process is passed and has ended, after a moment in case it handed over to another one.
    /// </summary>
    public static async Task<IntPtr> WaitForAsync(WindowTarget target, TimeSpan timeout, Action? onMessageBox = null, Process? process = null, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        bool ended = false;
        int messageBoxTicks = 0;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var hwnd = Find(target);
            if (hwnd != IntPtr.Zero) return hwnd;
            if (!ended && process is { HasExited: true })
            {
                ended = true;
                var soon = DateTime.UtcNow + TimeSpan.FromSeconds(2);
                if (soon < deadline) deadline = soon;
            }
            if (messageBoxTicks < 4)
            {
                messageBoxTicks = IsMessageBoxInFront() ? messageBoxTicks + 1 : 0;
                if (messageBoxTicks == 4) onMessageBox?.Invoke();
            }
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
        if (IsDialog(hwnd)) maximize = fullScreen = false; // stretching a message box only breaks its layout
        if (IsIconic(hwnd))
        {
            // Full screen apps are restored from the couch's own thread. Any other way, the taskbar often doesn't
            // notice that the app is full screen and stays on top of it.
            if (fullScreen && IsResponding(hwnd)) ShowWindow(hwnd, SW_RESTORE);
            else await ShowAsync(hwnd, SW_RESTORE);
        }
        WindowFocus.Bring(hwnd);

        if (fullScreen) await EnterFullScreenAsync(hwnd).ConfigureAwait(false);
        else if (maximize && !IsFullScreen(hwnd)) await ShowAsync(hwnd, SW_MAXIMIZE);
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

        // Edge and Chrome windows also take the command itself. Unlike the key, it can't get lost while the page loads.
        if (shortcut is [VK_F11])
        {
            if (await WaitForFullScreenAsync(hwnd, TimeSpan.FromMilliseconds(500)).ConfigureAwait(false)) return;
            PostMessage(hwnd, WM_SYSCOMMAND, IDC_FULLSCREEN, IntPtr.Zero);
            if (await WaitForFullScreenAsync(hwnd, TimeSpan.FromSeconds(2)).ConfigureAwait(false)) return;
        }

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
        // WinUI apps such as Apple Music set this to tell Windows they're never full screen, which keeps the taskbar on top.
        RemoveProp(hwnd, "NonRudeHWND");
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

    /// <summary>
    /// Makes a window that covers its monitor exactly one pixel taller. At the exact size, the graphics driver can give
    /// an OpenGL window such as Redream's the whole screen, and then all of Windows stalls for up to half a second at a
    /// time, most of all when anything shows over it, like the hidden menu.
    /// </summary>
    public static void AvoidExactFullScreen(IntPtr hwnd)
    {
        if (!IsShown(hwnd) || !IsFullScreen(hwnd) || !TryGetMonitorRect(hwnd, out var m)) return;
        SetWindowPos(hwnd, IntPtr.Zero, m.left, m.top, m.right - m.left, m.bottom - m.top + 1,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
    }

    public static void Minimize(IntPtr hwnd) => _ = ShowAsync(hwnd, SW_MINIMIZE);

    static bool IsResponding(IntPtr hwnd) =>
        SendMessageTimeout(hwnd, 0, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 500, out _) != IntPtr.Zero;

    /// <summary>
    /// Changes the state of another app's window and waits until the app has handled it, but not for long and not
    /// on the caller's thread: an app that's stuck would freeze the couch too.
    /// </summary>
    static Task ShowAsync(IntPtr hwnd, int command) =>
        Task.WhenAny(Task.Run(() => ShowWindow(hwnd, command)), Task.Delay(3000));

    /// <summary>
    /// Minimizes the couch and leaves the app it opened in front. A normal minimize makes Windows pick the next
    /// window, which is the wrong one while the app is still busy starting (Redream does that).
    /// </summary>
    public static async Task LeaveInFrontAsync(IntPtr app, IntPtr couch)
    {
        ShowWindow(couch, SW_SHOWMINNOACTIVE);
        for (int i = 0; i < 8; i++)
        {
            await Task.Delay(100);
            if (!IsShown(app) || IsIconic(app) || IsMessageBoxInFront()) return;
            GetWindowThreadProcessId(GetForegroundWindow(), out uint front);
            GetWindowThreadProcessId(app, out uint pid);
            if (front != pid && front != Environment.ProcessId) WindowFocus.Bring(app);
        }
    }

    /// <summary>Asks the window to close the way its own X button would.</summary>
    public static void RequestClose(IntPtr hwnd) => PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    public static bool Exists(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindow(hwnd);

    /// <summary>The window exists and is visible (minimized counts as visible).</summary>
    public static bool IsShown(IntPtr hwnd) => Exists(hwnd) && IsWindowVisible(hwnd);

    public static IntPtr Foreground() => GetForegroundWindow();

    /// <summary>Whether the front window is a standard Windows message box or dialog.</summary>
    public static bool IsMessageBoxInFront() => IsDialog(GetForegroundWindow());

    static bool IsDialog(IntPtr hwnd) => ClassName(hwnd) == "#32770";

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

    internal static string? ProcessPath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            uint size = 1024;
            var path = new StringBuilder((int)size);
            return QueryFullProcessImageName(h, 0, path, ref size) ? path.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>The process that started this one, or 0.</summary>
    internal static int ParentProcessId(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return 0;
        try
        {
            var info = new IntPtr[6]; // PROCESS_BASIC_INFORMATION; the last field is the parent
            return NtQueryInformationProcess(h, 0, info, info.Length * IntPtr.Size, out _) == 0 ? (int)info[5] : 0;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>True when the mouse is pushed against the top edge of whichever screen it's on.</summary>
    public static bool CursorAtTopEdge(int pixels = 2)
    {
        if (!GetCursorPos(out var p)) return false;
        var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST), ref mi)) return false;
        return p.Y <= mi.rcMonitor.top + pixels;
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
    public static bool OwnsProcess(IntPtr hwnd, WindowTarget target) => ProcessMatches(Identify(hwnd), target);

    /// <summary>What is known about a window: the app ID on the window, and its process's app ID and .exe.</summary>
    readonly record struct AppIdentity(string? WindowId, string? ProcessId, string? ExePath)
    {
        /// <summary>A web app's window (Netflix, or a website opened by the couch) is never the desktop program that happens to host it.</summary>
        public bool IsHostedStoreApp => WindowId is not null &&
            (WindowId.Contains('!') || WindowId.StartsWith("MSEdge.", StringComparison.OrdinalIgnoreCase));
    }

    static AppIdentity Identify(IntPtr hwnd)
    {
        string? windowId = WindowAppId(hwnd), processId = null, exe = null;
        int pid = GetAppProcessId(hwnd);
        var h = pid == 0 ? IntPtr.Zero : OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                uint len = 512;
                var id = new StringBuilder((int)len);
                if (GetApplicationUserModelId(h, ref len, id) == 0) processId = id.ToString();
                uint size = 1024;
                var path = new StringBuilder((int)size);
                if (QueryFullProcessImageName(h, 0, path, ref size)) exe = path.ToString();
            }
            finally { CloseHandle(h); }
        }
        return new AppIdentity(windowId, processId, exe);
    }

    static bool Matches(AppIdentity app, WindowTarget target)
    {
        // The ID on the window itself is what the taskbar groups by, and it's the only thing that
        // identifies web apps: their process is plain msedge.exe.
        if (target.AppUserModelId is not null && SameText(app.WindowId, target.AppUserModelId)) return true;
        return (target.AppUserModelId is not null || !app.IsHostedStoreApp) && ProcessMatches(app, target);
    }

    static bool ProcessMatches(AppIdentity app, WindowTarget target) =>
        (target.AppUserModelId is not null && SameText(app.ProcessId, target.AppUserModelId)) ||
        (target.ExePath is not null && SameText(app.ExePath, target.ExePath));

    static bool SameText(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The app ID set on a window (System.AppUserModel.ID), or null if it has none.</summary>
    internal static string? WindowAppId(IntPtr hwnd)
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

    /// <summary>Lets the mouse click whatever is behind a window.</summary>
    public static void MakeClickThrough(IntPtr hwnd)
    {
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_LAYERED));
    }

    /// <summary>Moves a window (in screen pixels) above all others without giving it focus.</summary>
    public static void PlaceOnTop(IntPtr hwnd, int x, int y, int width, int height) =>
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);

    /// <summary>Where a window is on the screen, in pixels.</summary>
    public static ScreenRect Bounds(IntPtr hwnd) =>
        GetWindowRect(hwnd, out var r) ? new ScreenRect(r.left, r.top, r.right, r.bottom) : default;

    /// <summary>Where the inside of a window is, without its title bar and borders, in pixels.</summary>
    public static ScreenRect ClientBounds(IntPtr hwnd)
    {
        var at = new POINT();
        return GetClientRect(hwnd, out var r) && ClientToScreen(hwnd, ref at) ? new ScreenRect(at.X, at.Y, at.X + r.right, at.Y + r.bottom) : default;
    }

    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);

    /// <summary>Plex's desktop app, which is its website in a window of its own.</summary>
    public static bool IsPlex(IntPtr hwnd) => ClassName(hwnd) == "Plex";

    /// <summary>Modern Windows apps such as Apple Music, and Plex's own TV version, where the arrow keys already work.</summary>
    public static bool HandlesArrows(IntPtr hwnd) => ClassName(hwnd) == "WinUIDesktopWin32WindowClass" ||
        string.Equals(System.IO.Path.GetFileName(Identify(hwnd).ExePath), "Plex HTPC.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a web app that runs inside Edge or Chrome, such as Netflix, or a website opened by the couch.</summary>
    public static bool IsWebApp(IntPtr hwnd) =>
        ClassName(hwnd).StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) && Identify(hwnd).IsHostedStoreApp;

    /// <summary>How long ago the keyboard, mouse or remote was last used.</summary>
    public static TimeSpan SinceInput()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime)) : TimeSpan.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize, dwTime; }

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    public static void MoveCursor(int x, int y) => SetCursorPos(x, y);

    public static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        Native.mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); // left button down
        Native.mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); // and up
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

    const uint WM_SYSCOMMAND = 0x0112;
    static readonly IntPtr IDC_FULLSCREEN = new(34030); // Chromium's own command number, the same in Edge and Chrome
    const int SW_MAXIMIZE = 3, SW_MINIMIZE = 6, SW_SHOWMINNOACTIVE = 7, SW_RESTORE = 9;
    const uint GW_OWNER = 4;
    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000;
    const long WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x00080000, WS_EX_TRANSPARENT = 0x00000020;
    static readonly IntPtr HWND_TOPMOST = new(-1);
    const uint LWA_ALPHA = 2;
    const int DWMWA_CLOAKED = 14;
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    const uint WM_CLOSE = 0x0010;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    const uint SMTO_ABORTIFHUNG = 2;
    const uint SWP_FRAMECHANGED = 0x0020, SWP_NOACTIVATE = 0x0010, SWP_NOOWNERZORDER = 0x0200, SWP_NOZORDER = 0x0004, SWP_ASYNCWINDOWPOS = 0x4000;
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr hwnd, string name);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeoutMs, out IntPtr result);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int infoClass, [Out] IntPtr[] info, int size, out int written);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr h, ref uint length, StringBuilder id);
}
