using System.Linq;
using System.IO;
using System.Threading;
using System.Windows;
using AndysCouch.Core;

namespace AndysCouch;

public partial class App : Application
{
    Mutex? _singleInstance;
    bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Only one couch at a time. Right after an update the old copy is still closing, so wait for it.
        bool afterUpdate = e.Args.Contains("--updated", StringComparer.OrdinalIgnoreCase);
        _singleInstance = new Mutex(false, "AndysCouch.SingleInstance");
        try
        {
            _ownsMutex = _singleInstance.WaitOne(afterUpdate ? TimeSpan.FromSeconds(20) : TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true; // the old copy exited without letting go
        }
        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            args.Handled = true;
        };

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            // Without a window the couch would keep running unseen, and stop the next one from starting.
            Log(ex);
            MessageBox.Show($"Andy's Couch couldn't start: {ex.Message}\n\nIts settings are in {ConfigStore.DefaultDataFolder}.",
                "Andy's Couch", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsMutex)
        {
            try { _singleInstance?.ReleaseMutex(); }
            catch (ApplicationException) { /* not held on this thread */ }
        }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    static readonly object LogLock = new();
    const long MaxLogSize = 1 << 20;

    /// <summary>Adds a problem to error.log. Can be called from any thread.</summary>
    public static void Log(Exception ex)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(ConfigStore.DefaultDataFolder);
                var log = System.IO.Path.Combine(ConfigStore.DefaultDataFolder, "error.log");
                // Something that keeps going wrong mustn't fill the disk.
                if (new FileInfo(log) is { Exists: true, Length: > MaxLogSize }) File.Move(log, log + ".old", overwrite: true);
                File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
            }
        }
        catch { /* nothing else to do */ }
    }
}
