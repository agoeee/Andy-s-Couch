using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AndysCouch.Platform;

/// <summary>
/// Sees the keys a TV remote sends (arrows, OK, Back, Menu) before the app in front does, and can keep them from it.
/// Remotes look like a keyboard to Windows. All other keys go straight through and are never looked at.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RemoteKeys : IDisposable
{
    public const int Enter = 0x0D, Escape = 0x1B, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, PageUp = 0x21, PageDown = 0x22,
        Space = 0x20, Menu = 0x5D, Back = 0xA6, F = 0x46;

    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_QUIT = 0x12;
    /// <summary>Marks keys sent by <see cref="Press"/>, so they aren't caught again.</summary>
    static readonly UIntPtr Ours = 0xC0C4;

    readonly Func<int, bool> _take;
    readonly HookProc _proc; // a field, or it could be cleaned up while Windows still calls it
    readonly HashSet<int> _taken = new();
    readonly Thread _thread;
    uint _threadId;

    /// <param name="take">
    /// Called for each press (and repeat) with the key. Return true to keep it from the app. Runs on the hook's own
    /// thread while all of Windows waits for the key, so it must return at once.
    /// </param>
    public RemoteKeys(Func<int, bool> take)
    {
        _take = take;
        _proc = OnKey;
        _thread = new Thread(Run) { IsBackground = true, Name = "Remote keys" };
        _thread.Start();
    }

    void Run()
    {
        _threadId = GetCurrentThreadId();
        var hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) return;
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
    }

    IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int vk = (int)key.vkCode;
            if (key.dwExtraInfo != Ours && vk is Enter or Escape or (>= Left and <= Down) or Menu or Back)
            {
                bool down = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;
                // Letting go is kept from the app exactly when the press was.
                if (down ? !ModifierHeld() && _take(vk) && (_taken.Add(vk) || true) : _taken.Remove(vk)) return 1;
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>With Ctrl, Alt, Shift or Windows held it's a keyboard shortcut, not a remote.</summary>
    static bool ModifierHeld() =>
        GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0 ||
        GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;

    /// <summary>Presses a key in the app in front.</summary>
    public static void Press(int key)
    {
        uint extended = key is (>= PageUp and <= Down) or Menu or Back ? 1u : 0;
        Native.keybd_event((byte)key, 0, extended, Ours);
        Native.keybd_event((byte)key, 0, extended | Native.KEYEVENTF_KEYUP, Ours);
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; public uint extra; }

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}
