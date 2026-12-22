using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AndysCouch.Platform;

[SupportedOSPlatform("windows")]
public static class WindowFocus
{
    /// <summary>
    /// Brings a window to the front even when another app has focus. Windows only allows that for the program
    /// that had the last input, so if needed this sends a mouse event that does nothing, then a tap on Alt (the
    /// app in front sees that one, and it can open a menu there). Don't use AttachThreadInput for this: when the
    /// app in front is busy, it freezes both that app and the couch.
    /// </summary>
    public static void Bring(IntPtr hwnd)
    {
        if (Native.IsIconic(hwnd)) Native.ShowWindowAsync(hwnd, Native.SW_RESTORE);
        if (TryBring(hwnd)) return;

        Native.mouse_event(Native.MOUSEEVENTF_MOVE, 0, 0, 0, UIntPtr.Zero);
        if (TryBring(hwnd)) return;

        Native.keybd_event(Native.VK_MENU, 0, 0, UIntPtr.Zero);
        Native.keybd_event(Native.VK_MENU, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
        TryBring(hwnd);
    }

    static bool TryBring(IntPtr hwnd) =>
        Native.GetForegroundWindow() == hwnd || (Native.SetForegroundWindow(hwnd) && Native.GetForegroundWindow() == hwnd);
}

[SupportedOSPlatform("windows")]
public static class GlobalHotkey
{
    public const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    const uint VK_HOME = 0x24, VK_BROWSER_HOME = 0xAC;

    /// <summary>Registers Ctrl+Alt+Home for the window. Returns false if another app already owns it.</summary>
    public static bool RegisterHome(IntPtr hwnd, int id) =>
        Native.RegisterHotKey(hwnd, id, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_HOME);

    /// <summary>The Home button on TV remotes and some keyboards, which otherwise opens a browser.</summary>
    public static bool RegisterRemoteHome(IntPtr hwnd, int id) => Native.RegisterHotKey(hwnd, id, MOD_NOREPEAT, VK_BROWSER_HOME);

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

    /// <summary>Points the start entry at this copy if the one it names is gone, such as after the exe was moved.</summary>
    public static void RepairLaunchAtLogin(string exePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (exePath.Length > 0 && key?.GetValue(RunValue) is string value && !File.Exists(value.Trim('"'))) SetLaunchAtLogin(true, exePath);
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
