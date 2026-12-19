namespace AndysCouch.Core;

/// <summary>
/// Says when something in the game folders changes. Waits for a quiet moment first, so copying a hundred games
/// counts as one change or a few, not hundreds.
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1.5), AtLeastEvery = TimeSpan.FromSeconds(10);

    readonly object _lock = new();
    readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    readonly Timer _timer;
    DateTime? _since;
    bool _disposed;

    /// <summary>Raised on a background thread.</summary>
    public event Action? Changed;

    public FolderWatcher() => _timer = new Timer(_ =>
    {
        lock (_lock) _since = null;
        Changed?.Invoke();
    });

    /// <summary>Watches these folders instead of the ones before. Call it again to pick up a folder that was missing.</summary>
    public void Watch(IEnumerable<string> folders)
    {
        lock (_lock)
        {
            if (_disposed) return;
            var wanted = folders.Where(Directory.Exists).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var gone in _watchers.Keys.Where(f => !wanted.Contains(f)).ToList())
            {
                _watchers[gone].Dispose();
                _watchers.Remove(gone);
            }
            foreach (var folder in wanted.Where(f => !_watchers.ContainsKey(f)))
            {
                try
                {
                    var w = new FileSystemWatcher(folder)
                    {
                        IncludeSubdirectories = true,
                        InternalBufferSize = 64 << 10,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    };
                    w.Created += (_, _) => Touch();
                    w.Deleted += (_, _) => Touch();
                    w.Renamed += (_, _) => Touch();
                    w.Changed += (_, _) => Touch();
                    w.Error += (_, _) => Failed(folder);
                    w.EnableRaisingEvents = true;
                    _watchers[folder] = w;
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { /* some network drives can't be watched */ }
            }
        }
    }

    /// <summary>Asks for another look in a while, for files that aren't finished yet.</summary>
    public void LookAgainIn(TimeSpan delay)
    {
        lock (_lock) if (!_disposed && _since is null) _timer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    void Touch()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _since ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _since < AtLeastEvery) _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Too much happened at once, or the folder went away (an unplugged drive).</summary>
    void Failed(string folder)
    {
        lock (_lock)
            if (_watchers.Remove(folder, out var w)) w.Dispose();
        Touch(); // whoever looks then also calls Watch again
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            foreach (var w in _watchers.Values) w.Dispose();
            _watchers.Clear();
            _timer.Dispose();
        }
    }
}
