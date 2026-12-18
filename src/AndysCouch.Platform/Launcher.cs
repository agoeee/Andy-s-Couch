using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using AndysCouch.Core;

namespace AndysCouch.Platform;

/// <summary>A running app or game that Andy's Couch started. Process is null when Windows didn't say which process it is.</summary>
public sealed class LaunchSession
{
    public required string Title { get; init; }
    public required bool IsGame { get; init; }
    public Process? Process { get; init; }
    public DateTime StartedUtc { get; } = DateTime.UtcNow;
}

[SupportedOSPlatform("windows")]
public static partial class Launcher
{
    /// <summary>Starts an installed app. Store apps get a real process ID so the couch can tell when they close.</summary>
    public static LaunchSession LaunchApp(AppEntry app)
    {
        if (app.IsStoreApp)
        {
            var pid = TryActivateStoreApp(app.Id);
            if (pid is not null)
                return new LaunchSession { Title = app.Name, IsGame = false, Process = TryGetProcess(pid.Value) };
        }
        else
        {
            var exe = ResolveDesktopPath(app.Id);
            if (exe is not null && File.Exists(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var p = Process.Start(new ProcessStartInfo(exe)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
                });
                return new LaunchSession { Title = app.Name, IsGame = false, Process = p };
            }
        }

        // Works for anything in the Start menu, but Windows doesn't tell us the process.
        Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + app.Id) { UseShellExecute = true });
        return new LaunchSession { Title = app.Name, IsGame = false };
    }

    /// <summary>Starts an emulator with a game.</summary>
    public static LaunchSession LaunchGame(EmulatorConfig emulator, RomEntry rom)
    {
        var p = Process.Start(new ProcessStartInfo(emulator.ExePath, LaunchArgs.Build(emulator.Arguments, rom.Path))
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(emulator.ExePath) ?? "",
        });
        return new LaunchSession { Title = rom.DisplayTitle, IsGame = true, Process = p };
    }

    /// <summary>Opens the Microsoft Store search for an app that isn't installed.</summary>
    public static void OpenStoreSearch(string appName) =>
        Process.Start(new ProcessStartInfo("ms-windows-store://search/?query=" + Uri.EscapeDataString(appName)) { UseShellExecute = true });

    /// <summary>Asks the app to close, then ends it if it hasn't after the grace period.</summary>
    public static async Task CloseAsync(LaunchSession session, TimeSpan grace)
    {
        var p = session.Process;
        if (p is null) return;
        try
        {
            if (p.HasExited) return;
            p.CloseMainWindow();
            var deadline = DateTime.UtcNow + grace;
            while (DateTime.UtcNow < deadline)
            {
                if (p.HasExited) return;
                await Task.Delay(100).ConfigureAwait(false);
            }
            p.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { /* already gone */ }
        catch (System.ComponentModel.Win32Exception) { /* no access; leave it */ }
    }

    static uint? TryActivateStoreApp(string aumid)
    {
        try
        {
            var type = Type.GetTypeFromCLSID(Native.CLSID_ApplicationActivationManager);
            if (type is null) return null;
            var mgr = (Native.IApplicationActivationManager)Activator.CreateInstance(type)!;
            try
            {
                int hr = mgr.ActivateApplication(aumid, null, 0, out var pid);
                return hr >= 0 ? pid : null;
            }
            finally
            {
                Marshal.ReleaseComObject(mgr);
            }
        }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
    }

    static Process? TryGetProcess(uint pid)
    {
        try { return Process.GetProcessById((int)pid); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// Desktop entries in AppsFolder are either full paths or "{KnownFolderGuid}\rest\of\path.exe".
    /// Returns the real path, or null when the entry is an app ID instead of a path.
    /// </summary>
    public static string? ResolveDesktopPath(string id)
    {
        var m = KnownFolderRegex().Match(id);
        if (m.Success)
        {
            var guid = Guid.Parse(m.Groups[1].Value);
            if (Native.SHGetKnownFolderPath(ref guid, 0, IntPtr.Zero, out var ptr) != 0) return null;
            try { return Path.Combine(Marshal.PtrToStringUni(ptr) ?? "", m.Groups[2].Value); }
            finally { Native.CoTaskMemFree(ptr); }
        }
        return Path.IsPathRooted(id) ? id : null;
    }

    [GeneratedRegex(@"^\{([0-9A-Fa-f\-]{36})\}\\(.+)$")]
    private static partial Regex KnownFolderRegex();
}
