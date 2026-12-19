using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using AndysCouch.Core;

namespace AndysCouch.Platform;

/// <summary>An app or game Andy's Couch started (or found already running).</summary>
public sealed class LaunchSession
{
    public required string Title { get; init; }
    public required bool IsGame { get; init; }
    /// <summary>A pinned streaming app, where a remote's arrow keys move a highlight.</summary>
    public bool ForTv { get; set; }
    /// <summary>How to find this app's window; null when Windows gives no way to identify it.</summary>
    public WindowTarget? Target { get; init; }
    /// <summary>Set for games so launching the same game again reuses the running emulator.</summary>
    public string? RomPath { get; init; }
    /// <summary>The app's process, when known (not ApplicationFrameHost).</summary>
    public Process? Process { get; set; }
    /// <summary>The app's main window once it has appeared.</summary>
    public IntPtr Window { get; set; }
}

[SupportedOSPlatform("windows")]
public static partial class Launcher
{
    /// <summary>Starts an installed app. Store apps get a real process ID so the couch can tell when they close.</summary>
    public static LaunchSession LaunchApp(AppEntry app)
    {
        if (app.IsWebsite)
        {
            // Its own window without tabs. The process isn't kept: it's the user's whole browser.
            Process.Start(new ProcessStartInfo("msedge.exe", $"--profile-directory=Default --app=\"{new Uri(app.Id).AbsoluteUri}\"") { UseShellExecute = true });
            return new LaunchSession { Title = app.Name, IsGame = false, Target = TargetFor(app) };
        }
        if (app.IsStoreApp)
        {
            var pid = TryActivateStoreApp(app.Id);
            if (pid is not null)
                return new LaunchSession { Title = app.Name, IsGame = false, Target = TargetFor(app), Process = TryGetProcess(pid.Value) };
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
                return new LaunchSession { Title = app.Name, IsGame = false, Target = TargetFor(app), Process = p };
            }
        }

        // Works for anything in the Start menu, but Windows doesn't tell us the process.
        Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + app.Id) { UseShellExecute = true });
        return new LaunchSession { Title = app.Name, IsGame = false, Target = TargetFor(app) };
    }

    /// <summary>How to recognise an app's windows: Store apps by their app ID, desktop apps by their .exe.</summary>
    public static WindowTarget? TargetFor(AppEntry app)
    {
        if (app.IsWebsite) return new WindowTarget(app.EdgeWindowId, null);
        if (app.IsStoreApp) return new WindowTarget(app.Id, null);
        var exe = ResolveDesktopPath(app.Id);
        if (exe is not null && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return new WindowTarget(null, exe);
        // Desktop apps with an explicit app ID (no path) can still be matched by that ID.
        return app.Id.Contains('\\') ? null : new WindowTarget(app.Id, null);
    }

    /// <summary>RetroArch in one of the places its installer puts it, or null.</summary>
    public static string? FindRetroArch() => new[]
    {
        Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "", "RetroArch-Win64"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RetroArch"),
    }.Select(folder => Path.Combine(folder, "retroarch.exe")).FirstOrDefault(File.Exists);

    /// <summary>Starts an emulator with a game.</summary>
    public static LaunchSession LaunchGame(EmulatorConfig emulator, RomEntry rom, string corePath = "")
    {
        var p = Process.Start(new ProcessStartInfo(emulator.ExePath, LaunchArgs.Build(emulator.Arguments, rom.Path, corePath))
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(emulator.ExePath) ?? "",
        });
        return new LaunchSession
        {
            Title = rom.DisplayTitle, IsGame = true, Process = p, RomPath = rom.Path,
            Target = new WindowTarget(null, emulator.ExePath),
        };
    }

    /// <summary>Opens the Microsoft Store search for an app that isn't installed.</summary>
    public static void OpenStoreSearch(string appName) =>
        Process.Start(new ProcessStartInfo("ms-windows-store://search/?query=" + Uri.EscapeDataString(appName)) { UseShellExecute = true });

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
