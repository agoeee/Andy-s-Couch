using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AndysCouch.Platform;

/// <summary>
/// Keeps apps quiet while they're open but not in front. An app is muted in Windows' volume mixer, which
/// works per program. Web apps share one program, Edge, so when another Edge window is in front the hidden
/// app's player is paused instead, and continues when the app comes back.
/// Not for use from several threads at once.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AppAudio
{
    sealed class Entry
    {
        public required WindowTarget Target;
        public int ProcessId;
        /// <summary>The app's ID on its window, when it's only a guest in that process (Netflix in Edge).</summary>
        public string? GuestId;
        public bool InFront;
    }

    readonly List<Entry> _apps = new();
    /// <summary>Players paused here, by app ID, to continue later.</summary>
    readonly HashSet<string> _paused = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Programs muted here, by path. Windows remembers a mute even after the program closes, so this is also
    /// kept in a file: if the couch is ended abruptly, the next start still knows what to turn back on.
    /// </summary>
    readonly HashSet<string> _muted = new(StringComparer.OrdinalIgnoreCase);
    readonly string _stateFile;
    /// <summary>Apps that stay audible until they're in front: see <see cref="KeepAudible"/>.</summary>
    readonly ConcurrentDictionary<WindowTarget, bool> _keepAudible = new();

    public AppAudio(string stateFile)
    {
        _stateFile = stateFile;
        try { if (File.Exists(stateFile)) _muted.UnionWith(File.ReadAllLines(stateFile).Where(l => l.Length > 0)); }
        catch (IOException) { }
    }

    /// <summary>Starts looking after an app the couch opened.</summary>
    public void Track(WindowTarget target)
    {
        if (!_apps.Any(a => a.Target == target)) _apps.Add(new Entry { Target = target });
    }

    /// <summary>
    /// Call before bringing an app to the front or closing it, followed by <see cref="Update"/>. Windows remembers
    /// a mute after a program closes, so one that closed while muted would be silent when opened without the couch.
    /// </summary>
    public void KeepAudible(WindowTarget target) => _keepAudible[target] = true;

    /// <summary>Mutes every tracked app except the one in front, and gives that one its sound back.</summary>
    public void Update(IntPtr frontWindow)
    {
        if (_apps.Count == 0 && _muted.Count == 0) return;

        int front = AppWindows.GetAppProcessId(frontWindow);
        foreach (var a in _apps.ToList())
        {
            var window = AppWindows.Belongs(frontWindow, a.Target) ? frontWindow : AppWindows.Find(a.Target);
            a.InFront = window != IntPtr.Zero && window == frontWindow;
            if (a.InFront) _keepAudible.TryRemove(a.Target, out _);
            if (window != IntPtr.Zero)
            {
                a.ProcessId = AppWindows.GetAppProcessId(window);
                a.GuestId = AppWindows.OwnsProcess(window, a.Target) ? null : AppWindows.WindowAppId(window);
            }
            else if (a.GuestId is not null || !IsRunning(a.ProcessId))
            {
                // Closed. (An app without a window that still runs, say in the notification area, stays muted.)
                _apps.Remove(a);
                if (a.GuestId is not null) _paused.Remove(a.GuestId);
            }
        }

        var quiet = _apps.Where(a => !a.InFront && a.ProcessId != 0 && a.ProcessId != front && !_keepAudible.ContainsKey(a.Target)).Select(a => a.ProcessId).ToHashSet();
        ApplyMutes(quiet);

        var pause = _apps.Where(a => !a.InFront && a.GuestId is not null && a.ProcessId == front).Select(a => a.GuestId!).ToList();
        var resume = _apps.Where(a => a.InFront && a.GuestId is not null && _paused.Contains(a.GuestId)).Select(a => a.GuestId!).ToList();
        if (pause.Count > 0 || resume.Count > 0) MediaPlayers.Control(pause, resume, _paused);
    }

    /// <summary>Gives everything its sound back, for when the couch closes or the setting is turned off.</summary>
    public void Release()
    {
        _apps.Clear();
        _paused.Clear();
        if (_muted.Count > 0) ApplyMutes(new HashSet<int>());
    }

    static bool IsRunning(int pid)
    {
        using var p = AppWindows.TryGetProcess(pid);
        return p is not null;
    }

    void ApplyMutes(HashSet<int> quiet)
    {
        if (quiet.Count == 0 && _muted.Count == 0) return;
        bool changed = false;
        var stillMuted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var restored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, volume) in MixerSessions())
        {
            if (AppWindows.ProcessPath(pid) is not { } path) continue;
            if (volume.GetMute(out bool muted) != 0) continue;
            var none = Guid.Empty;
            if (BelongsTo(pid, path, quiet))
            {
                stillMuted.Add(path);
                // One the user muted themselves is left alone, also later.
                if (!muted && volume.SetMute(true, ref none) == 0) changed |= _muted.Add(path);
            }
            else if (_muted.Contains(path) && (!muted || volume.SetMute(false, ref none) == 0)) restored.Add(path);
        }
        restored.ExceptWith(stillMuted);
        if (restored.Count > 0) { _muted.ExceptWith(restored); changed = true; }
        if (changed) Save();
    }

    void Save()
    {
        try
        {
            if (_muted.Count == 0) File.Delete(_stateFile);
            else File.WriteAllLines(_stateFile, _muted);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex.Message); }
    }

    /// <summary>Whether a process is one of the apps, was started by one (Edge plays sound from a helper process), or is in the same Store package.</summary>
    static bool BelongsTo(int pid, string path, HashSet<int> apps)
    {
        if (apps.Count == 0) return false;
        for (int p = pid, depth = 0; p != 0 && depth < 6; p = AppWindows.ParentProcessId(p), depth++)
            if (apps.Contains(p)) return true;
        return PackageFolder(path) is { } package &&
               apps.Any(a => AppWindows.ProcessPath(a) is { } app && string.Equals(PackageFolder(app), package, StringComparison.OrdinalIgnoreCase));
    }

    static string? PackageFolder(string path)
    {
        const string root = @"\WindowsApps\";
        int i = path.IndexOf(root, StringComparison.OrdinalIgnoreCase);
        int end = i < 0 ? -1 : path.IndexOf('\\', i + root.Length);
        return end < 0 ? null : path[..end];
    }

    // ---------------------------------------------------------------- Windows' volume mixer

    static List<(int pid, ISimpleAudioVolume volume)> MixerSessions()
    {
        var list = new List<(int, ISimpleAudioVolume)>();
        try
        {
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (devices.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return list; // no speakers
            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, 23, IntPtr.Zero, out var manager) != 0) return list;
            if (((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out int count) != 0) return list;
            for (int i = 0; i < count; i++)
                if (sessions.GetSession(i, out var s) == 0 && ((IAudioSessionControl2)s).GetProcessId(out uint pid) >= 0 && pid != 0)
                    list.Add(((int)pid, (ISimpleAudioVolume)s));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Debug.WriteLine(ex.Message); }
        return list;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl();
        [PreserveSig] int GetSimpleAudioVolume();
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        // Only the order matters here; the ones before GetProcessId are never called.
        [PreserveSig] int GetState();
        [PreserveSig] int GetDisplayName();
        [PreserveSig] int SetDisplayName();
        [PreserveSig] int GetIconPath();
        [PreserveSig] int SetIconPath();
        [PreserveSig] int GetGroupingParam();
        [PreserveSig] int SetGroupingParam();
        [PreserveSig] int RegisterAudioSessionNotification();
        [PreserveSig] int UnregisterAudioSessionNotification();
        [PreserveSig] int GetSessionIdentifier();
        [PreserveSig] int GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume();
        [PreserveSig] int GetMasterVolume();
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}

/// <summary>
/// Pauses and continues the players Windows knows about (the ones its volume popup shows), by app ID.
/// Calls the WinRT API by method position, because the official wrapper would add about 25 MB to the app.
/// </summary>
[SupportedOSPlatform("windows")]
static unsafe class MediaPlayers
{
    const int Playing = 4;

    /// <summary>Pauses the players in one list and continues those in the other, keeping track in the set.</summary>
    public static void Control(List<string> pause, List<string> resume, HashSet<string> paused)
    {
        IntPtr factory = IntPtr.Zero, manager = IntPtr.Zero, sessions = IntPtr.Zero;
        try
        {
            factory = Factory("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager", new Guid("2050C4EE-11A0-57DE-AED7-C97C70338245"));
            manager = Finish(Get(factory, 6)); // RequestAsync
            sessions = Get(manager, 7);        // GetSessions
            uint count;
            Check(((delegate* unmanaged<IntPtr, uint*, int>)Slot(sessions, 7))(sessions, &count));
            for (uint i = 0; i < count; i++)
            {
                IntPtr s;
                if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(sessions, 6))(sessions, i, &s) < 0 || s == IntPtr.Zero) continue;
                try
                {
                    var id = AppId(s);
                    if (pause.Contains(id, StringComparer.OrdinalIgnoreCase) && Status(s) == Playing)
                    {
                        Marshal.Release(Get(s, 11)); // TryPauseAsync
                        paused.Add(id);
                    }
                    else if (resume.Contains(id, StringComparer.OrdinalIgnoreCase))
                    {
                        if (Status(s) != Playing) Marshal.Release(Get(s, 10)); // TryPlayAsync
                    }
                }
                finally { Marshal.Release(s); }
            }
            paused.ExceptWith(resume);
        }
        catch (Exception ex) when (ex is COMException or TimeoutException) { Debug.WriteLine(ex.Message); }
        finally
        {
            foreach (var p in new[] { sessions, manager, factory }) if (p != IntPtr.Zero) Marshal.Release(p);
        }
    }

    static string AppId(IntPtr session)
    {
        var h = Get(session, 6); // SourceAppUserModelId
        try { return Marshal.PtrToStringUni(WindowsGetStringRawBuffer(h, out uint length), (int)length); }
        finally { WindowsDeleteString(h); }
    }

    static int Status(IntPtr session)
    {
        var info = Get(session, 9); // GetPlaybackInfo
        try
        {
            int status;
            Check(((delegate* unmanaged<IntPtr, int*, int>)Slot(info, 7))(info, &status));
            return status;
        }
        finally { Marshal.Release(info); }
    }

    /// <summary>Waits for an async operation and returns its result, releasing the operation.</summary>
    static IntPtr Finish(IntPtr operation)
    {
        try
        {
            var iid = new Guid("00000036-0000-0000-C000-000000000046"); // IAsyncInfo
            Check(Marshal.QueryInterface(operation, ref iid, out var async));
            try
            {
                for (var sw = Stopwatch.StartNew(); ; Thread.Sleep(5))
                {
                    int status;
                    Check(((delegate* unmanaged<IntPtr, int*, int>)Slot(async, 7))(async, &status));
                    if (status != 0) break;
                    if (sw.ElapsedMilliseconds > 2000) throw new TimeoutException("Windows' media controls didn't answer.");
                }
            }
            finally { Marshal.Release(async); }
            return Get(operation, 8); // GetResults
        }
        finally { Marshal.Release(operation); }
    }

    static IntPtr Factory(string name, Guid iid)
    {
        Check(WindowsCreateString(name, (uint)name.Length, out var h));
        try
        {
            Check(RoGetActivationFactory(h, ref iid, out var factory));
            return factory;
        }
        finally { WindowsDeleteString(h); }
    }

    static void* Slot(IntPtr obj, int index) => (*(void***)obj)[index];

    /// <summary>Calls a method that takes nothing and gives back one pointer.</summary>
    static IntPtr Get(IntPtr obj, int index)
    {
        IntPtr result;
        Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Slot(obj, index))(obj, &result));
        return result != IntPtr.Zero ? result : throw new COMException("Nothing returned.");
    }

    static void Check(int hr) { if (hr < 0) throw new COMException("Media controls failed.", hr); }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string text, uint length, out IntPtr h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
    [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr h, out uint length);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr factory);
}
