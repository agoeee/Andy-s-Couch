using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows.Automation;
using System.Windows.Threading;
using AndysCouch.Core;
using AndysCouch.Platform;

namespace AndysCouch;

/// <summary>
/// Makes a TV remote's arrows, OK and Back work in streaming apps, which on Windows expect a mouse. It asks Windows
/// where the app's buttons and posters are (the same way screen readers do), moves a highlight between them, and
/// gives the chosen one focus so OK opens it. While a video plays, the arrows go to the player instead.
/// </summary>
public sealed class AppNavigator : IDisposable
{
    /// <summary>Fewer buttons than this means the app only shows a video, or is still loading.</summary>
    const int FewItems = 3;

    sealed record Item(AutomationElement Element, ScreenRect Bounds, string Name);

    /// <param name="Items">Everything on screen that can be chosen.</param>
    /// <param name="Beyond">What else there is on the page, scrolled out of view.</param>
    /// <param name="Playing">A video player is showing.</param>
    /// <param name="HasPlayer">There is a player on the page, but it may be scrolled away.</param>
    sealed record Page(List<Item> Items, List<Item> Beyond, bool Playing, bool HasPlayer);

    readonly BlockingCollection<(IntPtr window, int key)> _keys = new(2); // a held arrow mustn't run on after it's let go
    readonly HighlightWindow _highlight = new();
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    volatile object? _target; // the app's window (a boxed IntPtr), or null when the arrows aren't ours
    volatile object? _videoTarget; // the web app whose player should fill the screen, or null
    volatile bool _highlighting;

    // Only used on the worker thread.
    Item? _current;
    ScreenRect? _place; // where the highlight last was, in case the page swaps the item under it for a new one
    PageScale _scale = PageScale.None;
    List<ScreenRect> _visible = new(); // what was on screen at the last look
    IntPtr _currentWindow;
    (int x, int y) _cursor;
    DateTime _playerUntil;
    readonly PlayerFullScreen _fullScreen = new();
    IntPtr _videoWindow;
    DateTime _nextLook;

    /// <summary>Back did nothing in the app, so there's nowhere left to go back to.</summary>
    public event Action? NowhereBack;

    public AppNavigator()
    {
        new Thread(Work) { IsBackground = true, Name = "App navigator" }.Start();
    }

    /// <summary>The app in front that the remote should work in, or zero for none.</summary>
    public void SetTarget(IntPtr window)
    {
        if ((IntPtr)(_target ?? IntPtr.Zero) == window) return;
        _target = window == IntPtr.Zero ? null : window;
        // Web pages only start describing themselves once someone asks, so ask before the first press.
        _keys.TryAdd((window, 0));
    }

    /// <summary>The web app in front whose videos should fill the screen, or zero for none.</summary>
    public void SetVideoTarget(IntPtr window)
    {
        if ((IntPtr)(_videoTarget ?? IntPtr.Zero) != window) _videoTarget = window == IntPtr.Zero ? null : window;
    }

    /// <summary>Takes a key for the app in front. Called on the key hook's thread, so it only makes a note of it.</summary>
    public bool Take(int key)
    {
        if (_target is not IntPtr window || AppWindows.Foreground() != window) return false;
        if (key is not (RemoteKeys.Enter or RemoteKeys.Back or (>= RemoteKeys.Left and <= RemoteKeys.Down))) return false;
        _keys.TryAdd((window, key));
        return true;
    }

    void Work()
    {
        while (!_keys.IsAddingCompleted)
        {
            try
            {
                if (_keys.TryTake(out var press, 100)) Handle(press.window, press.key);
                else
                {
                    if (_highlighting) Follow();
                    FillScreen();
                }
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or System.Runtime.InteropServices.COMException or
                InvalidOperationException or TimeoutException or ArgumentException)
            {
                Clear(); // the page changed while we were looking
            }
            catch (Exception ex) { App.Log(ex); Clear(); }
        }
    }

    void Handle(IntPtr window, int key)
    {
        if (window != _currentWindow) { Clear(); _currentWindow = window; _playerUntil = default; }
        if (window == IntPtr.Zero) return;
        if (key == 0) { Find(window); return; }
        if (AppWindows.Foreground() != window) return;

        if (key == RemoteKeys.Back) { GoBack(window); return; }
        if (key == RemoteKeys.Enter) { Open(window); return; }
        Move(window, key);
    }

    /// <summary>
    /// Presses F once a video has started, so its player covers the whole page, scroll bar included.
    /// Only looks for a while after something was pressed: a video doesn't start by itself otherwise.
    /// </summary>
    void FillScreen()
    {
        if (_videoTarget is not IntPtr window || DateTime.UtcNow < _nextLook) return;
        _nextLook = DateTime.UtcNow.AddSeconds(1);
        if (AppWindows.Foreground() != window || AppWindows.SinceInput() > TimeSpan.FromMinutes(1)) return;
        if (window != _videoWindow) { _fullScreen.Reset(); _videoWindow = window; }

        var time = Stopwatch.StartNew();
        var (items, _, playing, hasPlayer) = Find(window);
        // On a big page looking takes a while, and an arrow pressed meanwhile has to wait for it.
        _nextLook = DateTime.UtcNow.AddSeconds(Math.Max(1, time.Elapsed.TotalSeconds * 5));

        bool canPress = playing && !IsTyping(needText: false) && AppWindows.Foreground() == window;
        if (!_fullScreen.Look(playing, !hasPlayer && items.Count >= FewItems, canPress, items.Select(i => i.Name))) return;
        Clear();
        RemoteKeys.Press(RemoteKeys.F);
    }

    void Move(IntPtr window, int key)
    {
        if (DateTime.UtcNow < _playerUntil) { RemoteKeys.Press(key); return; }
        if (key is RemoteKeys.Left or RemoteKeys.Right && IsTyping(needText: true)) { RemoteKeys.Press(key); return; }

        var bounds = AppWindows.Bounds(window);
        var (items, beyond, playing, _) = Find(window);
        if (items.Count < FewItems && !playing && _current is null)
        {
            Thread.Sleep(400); // the first answer can come before the page has described itself
            (items, beyond, playing, _) = Find(window);
        }
        if (playing || items.Count < FewItems)
        {
            Clear();
            if (playing) _playerUntil = DateTime.UtcNow.AddSeconds(3); // skipping ahead has to be quick
            RemoteKeys.Press(key);
            return;
        }

        var rects = items.Select(i => i.Bounds).ToList();
        ScreenRect? from = null;
        // Pages redraw their posters all the time. The highlight stays where it was, not back at the top.
        if (_current is not null) from = BoundsNow(_current, out bool gone) ?? (gone ? _place : null);
        bool start = from is null || !SpatialNav.IsTarget(from.Value, bounds);
        var direction = key switch
        {
            RemoteKeys.Up => NavDirection.Up, RemoteKeys.Down => NavDirection.Down,
            RemoteKeys.Left => NavDirection.Left, _ => NavDirection.Right,
        };
        if (!start)
        {
            // The next one in a row, or the next row, may have to be scrolled to first.
            var all = items.Concat(beyond.Where(i => IsNear(i.Bounds, from!.Value, bounds))).ToList();
            int closest = SpatialNav.Next(all.Select(i => i.Bounds).ToList(), from!.Value, direction);
            if (closest >= items.Count && BringIntoView(all[closest], bounds, all, direction)) { Select(all[closest], bounds); return; }
        }
        int next = start ? SpatialNav.First(rects, bounds) : SpatialNav.Next(rects, from!.Value, direction);

        if (next < 0)
        {
            if (start) return;
            if (direction is NavDirection.Left or NavDirection.Right && SpatialNav.Beside(rects, from!.Value, direction) is var beside and >= 0)
            {
                Select(items[beside], bounds);
                return;
            }
            // Nothing the page tells us about: bring up its next part, and carry on from there.
            if (direction is NavDirection.Up or NavDirection.Down)
                RemoteKeys.Press(direction == NavDirection.Up ? RemoteKeys.PageUp : RemoteKeys.PageDown);
            return;
        }
        Select(items[next], bounds);
    }

    /// <summary>No further than a screen away.</summary>
    static bool IsNear(ScreenRect r, ScreenRect from, ScreenRect window) =>
        Math.Abs(r.CenterX - from.CenterX) < window.Width && Math.Abs(r.CenterY - from.CenterY) < window.Height;

    /// <summary>Scrolls to an item. False if it stays out of sight, such as something in a closed menu.</summary>
    bool BringIntoView(Item item, ScreenRect window, List<Item> all, NavDirection direction)
    {
        // An app doesn't scroll to something it counts as on screen, even if only the edge of it is. The one after it does the job.
        bool sideways = direction is NavDirection.Left or NavDirection.Right;
        if (!sideways && ScrollTo(item, window)) return true;
        if (BoundsNow(item, out _) is not null && SpatialNav.Next(all.Select(i => i.Bounds).ToList(), item.Bounds, direction) is var after and >= 0 &&
            ScrollTo(all[after], window)) Thread.Sleep(50);
        if (ScrollTo(item, window)) return true;
        if (_current is not null) Focus(_current);
        return false;
    }

    bool ScrollTo(Item item, ScreenRect window)
    {
        Focus(item);
        var at = item.Element.Current.BoundingRectangle;
        // Half a second to start moving, and longer while it's on its way: some pages glide there slowly.
        for (int i = 0, still = 0; i < 40 && still < 10; i++)
        {
            Thread.Sleep(50);
            if (BoundsNow(item, out _) is { } r && SpatialNav.IsTarget(r, window)) return true;
            if (i == 3 && item.Element.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var scroll)) ((ScrollItemPattern)scroll).ScrollIntoView();
            var now = item.Element.Current.BoundingRectangle;
            still = now == at ? still + 1 : 0;
            at = now;
        }
        return false;
    }

    static void Focus(Item item)
    {
        try { item.Element.SetFocus(); }
        catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or System.Runtime.InteropServices.COMException) { }
    }

    void Select(Item item, ScreenRect window)
    {
        if (!_highlighting)
        {
            // Out of the way, or whatever is under the pointer keeps popping up over the page.
            AppWindows.MoveCursor((int)window.Right - 1, (int)window.CenterY);
            AppWindows.CursorPosition(out _cursor.x, out _cursor.y);
        }
        _current = item;
        Focus(item);
        Thread.Sleep(60); // taking focus can scroll the page
        Show(BoundsNow(item, out _) ?? item.Bounds, window);
    }

    void Open(IntPtr window)
    {
        if (_current is { } item)
        {
            bool focused = item.Element.Current.HasKeyboardFocus;
            var at = BoundsNow(item, out _);
            Clear(keepPlace: true);
            _place = null; // what opens is a new page
            if (focused) RemoteKeys.Press(RemoteKeys.Enter);
            else if (item.Element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) ((InvokePattern)invoke).Invoke();
            else if (at is { } r) AppWindows.Click((int)r.CenterX, (int)r.CenterY);
            return;
        }
        if (IsTyping(needText: false)) { RemoteKeys.Press(RemoteKeys.Enter); return; }
        // Nothing highlighted: play or pause a video, the way OK does on a TV.
        RemoteKeys.Press(Find(window).Playing ? RemoteKeys.Space : RemoteKeys.Enter);
    }

    void GoBack(IntPtr window)
    {
        var before = Describe(window);
        Clear();
        _playerUntil = default;
        RemoteKeys.Press(RemoteKeys.Back);
        for (int i = 0; i < 5; i++)
        {
            Thread.Sleep(300);
            if (AppWindows.Foreground() != window || Describe(window) != before) return;
        }
        _ui.InvokeAsync(() => NowhereBack?.Invoke());
    }

    /// <summary>Enough about a page to tell whether it's still the same one.</summary>
    string Describe(IntPtr window)
    {
        var (items, _, playing, _) = Find(window);
        return $"{playing}|{string.Join('|', items.Select(i => i.Name))}";
    }

    Page Find(IntPtr window)
    {
        var bounds = AppWindows.Bounds(window);
        var request = new CacheRequest { AutomationElementMode = AutomationElementMode.Full };
        request.Add(AutomationElement.BoundingRectangleProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        request.Add(AutomationElement.IsOffscreenProperty);
        request.Add(AutomationElement.NameProperty);
        request.Add(AutomationElement.IsKeyboardFocusableProperty);
        request.Add(AutomationElement.IsInvokePatternAvailableProperty);
        request.Add(RangeValuePattern.MaximumProperty);

        AutomationElementCollection found;
        using (request.Activate())
            found = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                new AndCondition(
                    new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty, true),
                    new PropertyCondition(AutomationElement.IsEnabledProperty, true))));

        // Plex calls its page "custom" instead of a document, so that has to start where the window does.
        var inside = AppWindows.ClientBounds(window);
        ScreenRect? page = null;
        foreach (AutomationElement e in found)
            if ((e.Cached.ControlType == ControlType.Document || e.Cached.ControlType == ControlType.Custom) &&
                ToRect(e.Cached.BoundingRectangle) is { } d && Math.Abs(d.Left - inside.Left) + Math.Abs(d.Top - inside.Top) <= 4 &&
                (page is not { } p || d.Width * d.Height > p.Width * p.Height)) page = d;
        _scale = PageLayout.ScaleOf(page, inside);

        bool plex = AppWindows.IsPlex(window);
        var elements = new List<AutomationElement>();
        var described = new List<PageItem>();
        bool playing = false, hasPlayer = false, handle = false;
        foreach (AutomationElement e in found)
        {
            if (ToRect(e.Cached.BoundingRectangle) is not { } raw) continue;
            var r = _scale.Apply(raw);
            // A player's position bar is about as wide as the video. Volume controls are short.
            if (e.Cached.ControlType == ControlType.Slider)
            {
                if (r.Width <= bounds.Width * 0.5)
                {
                    handle |= !e.Cached.IsOffscreen && PageLayout.IsPosition(e.Cached.Name,
                        e.GetCachedPropertyValue(RangeValuePattern.MaximumProperty) is double max ? max : 0);
                    continue;
                }
                hasPlayer = true;
                if (!e.Cached.IsOffscreen) playing = true;
                continue;
            }
            if (!e.Cached.IsKeyboardFocusable) continue;
            // The arrows that turn a row of posters: the remote scrolls the row itself, and these sit in the way between rows.
            if (plex && e.Cached.Name is ("Next Page" or "Previous Page")) continue;
            elements.Add(e);
            described.Add(new PageItem(r, KindOf(e.Cached.ControlType), !e.Cached.IsOffscreen,
                e.GetCachedPropertyValue(AutomationElement.IsInvokePatternAvailableProperty) is true));
        }

        List<Item> items = new(), beyond = new();
        foreach (int i in PageLayout.Pick(described, bounds))
        {
            var r = described[i].Rect;
            (described[i].Visible && SpatialNav.IsTarget(r, bounds) ? items : beyond).Add(new Item(elements[i], r, elements[i].Cached.Name));
        }
        _visible = items.Select(i => i.Bounds).ToList();
        if (handle && !playing && PageLayout.IsWatching(_visible, bounds)) playing = hasPlayer = true;
        return new Page(items, beyond, playing, hasPlayer);
    }

    static PageItemKind KindOf(ControlType type) =>
        type == ControlType.Hyperlink ? PageItemKind.Link :
        type == ControlType.Button || type == ControlType.SplitButton || type == ControlType.CheckBox || type == ControlType.RadioButton ||
        type == ControlType.ComboBox || type == ControlType.Edit || type == ControlType.MenuItem || type == ControlType.TabItem ||
        type == ControlType.ListItem || type == ControlType.TreeItem || type == ControlType.DataItem ? PageItemKind.Control : PageItemKind.Area;

    /// <summary>Keeps the highlight on its item while the page moves, and drops it as soon as the mouse is used.</summary>
    void Follow()
    {
        AppWindows.CursorPosition(out int x, out int y);
        bool mouse = Math.Abs(x - _cursor.x) + Math.Abs(y - _cursor.y) > 12;
        if (mouse || _current is null || AppWindows.Foreground() != _currentWindow || BoundsNow(_current, out _) is not { } r ||
            !SpatialNav.IsTarget(r, AppWindows.Bounds(_currentWindow)))
        {
            Clear(keepPlace: !mouse);
            return;
        }
        Show(r, AppWindows.Bounds(_currentWindow));
    }

    static bool IsTyping(bool needText)
    {
        var e = AutomationElement.FocusedElement;
        if (e is null || e.Current.ControlType != ControlType.Edit) return false;
        return !needText || (e.TryGetCurrentPattern(ValuePattern.Pattern, out var v) && ((ValuePattern)v).Current.Value.Length > 0);
    }

    /// <summary>Where an item is on the screen, or null if it's out of view.</summary>
    /// <param name="gone">The page no longer has it at all.</param>
    ScreenRect? BoundsNow(Item item, out bool gone)
    {
        gone = false;
        try { return !item.Element.Current.IsOffscreen && ToRect(item.Element.Current.BoundingRectangle) is { } r ? _scale.Apply(r) : null; }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            gone = true;
            return null;
        }
    }

    static ScreenRect? ToRect(System.Windows.Rect r) => r.IsEmpty || double.IsInfinity(r.Width) ? null : new ScreenRect(r.Left, r.Top, r.Right, r.Bottom);

    void Show(ScreenRect r, ScreenRect window)
    {
        _place = r;
        if (PageLayout.BesideMenu(r, _visible, window).Within(window) is not { } visible) return;
        _highlighting = true;
        _ui.InvokeAsync(() => { if (_highlighting) _highlight.ShowAround(visible); });
    }

    /// <param name="keepPlace">The next arrow carries on from here, if it's still on screen.</param>
    void Clear(bool keepPlace = false)
    {
        if (!keepPlace) { _current = null; _place = null; }
        if (!_highlighting) return;
        _highlighting = false;
        _ui.InvokeAsync(_highlight.Hide);
    }

    public void Dispose()
    {
        _target = null;
        _videoTarget = null;
        _highlighting = false;
        _keys.CompleteAdding();
        _highlight.Close();
    }
}
