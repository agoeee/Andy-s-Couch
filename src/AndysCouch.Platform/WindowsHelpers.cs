using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AndysCouch.Platform;

[SupportedOSPlatform("windows")]
public static class WindowFocus
{
    /// <summary>
    /// Brings a window to the front even when another app has focus. Windows normally blocks this, so it
    /// borrows the foreground thread's input queue and, only if that isn't enough, taps Alt. The app in
    /// front sees that tap too, and it can open a menu there.
    /// </summary>
    public static void Bring(IntPtr hwnd)
    {
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);

        var fg = Native.GetForegroundWindow();
        if (fg == hwnd) return;

        uint fgThread = Native.GetWindowThreadProcessId(fg, out _);
        uint myThread = Native.GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != myThread && Native.AttachThreadInput(myThread, fgThread, true);
        try
        {
            Native.BringWindowToTop(hwnd);
            Native.SetForegroundWindow(hwnd);
            if (Native.GetForegroundWindow() == hwnd) return;

            Native.keybd_event(Native.VK_MENU, 0, 0, UIntPtr.Zero);
            Native.keybd_event(Native.VK_MENU, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
            Native.BringWindowToTop(hwnd);
            Native.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) Native.AttachThreadInput(myThread, fgThread, false);
        }
    }
}

[SupportedOSPlatform("windows")]
public static class GlobalHotkey
{
    public const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    const uint VK_HOME = 0x24;

    /// <summary>Registers Ctrl+Alt+Home for the window. Returns false if another app already owns it.</summary>
    public static bool RegisterHome(IntPtr hwnd, int id) =>
        Native.RegisterHotKey(hwnd, id, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_HOME);

    public static void Unregister(IntPtr hwnd, int id) => Native.UnregisterHotKey(hwnd, id);
}

[SupportedOSPlatform("windows")]
public static class SystemSettings
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunValue = "AndysCouch";

    public static void SetLaunchAtLogin(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(RunValue, $"\"{exePath}\"");
        else key.DeleteValue(RunValue, throwOnMissingValue: false);
    }

    public static bool IsLaunchAtLogin()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is string;
    }

    public static bool IsTaskbarAutoHide()
    {
        var data = NewAppBarData();
        var state = (long)Native.SHAppBarMessage(Native.ABM_GETSTATE, ref data);
        return (state & Native.ABS_AUTOHIDE) != 0;
    }

    public static void SetTaskbarAutoHide(bool autoHide)
    {
        var data = NewAppBarData();
        data.lParam = autoHide ? Native.ABS_AUTOHIDE : Native.ABS_ALWAYSONTOP;
        Native.SHAppBarMessage(Native.ABM_SETSTATE, ref data);
    }

    static Native.APPBARDATA NewAppBarData() => new()
    {
        cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.APPBARDATA>(),
    };
}
