namespace AndysCouch.Core;

/// <summary>What something an app offers for the keyboard looks like to the remote.</summary>
public enum PageItemKind
{
    /// <summary>A button, tab, text box and the like.</summary>
    Control,
    Link,
    /// <summary>A panel, list or group: usually only there to be scrolled.</summary>
    Area,
}

/// <param name="Rect">Where it is, also when it's scrolled out of view.</param>
/// <param name="Visible">The app says it's on screen.</param>
/// <param name="Opens">It can be pressed. Only matters for an <see cref="PageItemKind.Area"/>.</param>
public readonly record struct PageItem(ScreenRect Rect, PageItemKind Kind, bool Visible = true, bool Opens = true);

/// <summary>
/// Sorts out what an app describes. Apps let the keyboard reach far more than a remote should stop at: scrolling
/// panels, whole rows of posters, and the titles under them.
/// </summary>
public static class PageLayout
{
    /// <summary>The indexes of everything worth stopping at, wherever it is on the page.</summary>
    public static List<int> Pick(IReadOnlyList<PageItem> items, ScreenRect window)
    {
        var all = Enumerable.Range(0, items.Count).Where(i => SpatialNav.HasSize(items[i].Rect, window)).ToList();
        var real = all.Where(i => items[i].Kind != PageItemKind.Area).ToList();
        var kept = all.Where(i => items[i].Kind == PageItemKind.Area
            ? items[i].Opens && !real.Any(o => IsInside(items[o].Rect, items[i].Rect))
            : !IsRow(items, real, i)).ToList();
        // Panels that open nothing and hold nothing are only worth a stop when an app has nothing better to offer.
        if (kept.Count == 0)
            kept = all.Where(i => !all.Any(o => o != i && IsInside(items[o].Rect, items[i].Rect))).ToList();
        return kept.Where(i => !IsCaption(items, kept, i, window)).ToList();
    }

    /// <summary>
    /// Whether a small position handle belongs to a video that's being watched. Some players only describe the handle,
    /// not the whole bar, and keep it while the video sits in a corner. A page to browse has posters in the middle.
    /// </summary>
    public static bool IsWatching(IEnumerable<ScreenRect> visible, ScreenRect window) =>
        visible.Count(r => r.CenterY > window.Top + window.Height * 0.25 && r.CenterY < window.Top + window.Height * 0.75) <= 1;

    /// <summary>Whether a slider is a video's position, going by its name and its highest value (in seconds or less), and not a volume.</summary>
    public static bool IsPosition(string name, double max) =>
        name.Contains("seek", StringComparison.OrdinalIgnoreCase) || max >= 600;

    /// <summary>
    /// How an app's own idea of positions differs from the screen's. With display scaling at 150%, Plex reports everything
    /// half as big again, and as far out. The page itself fills the window, so its reported size gives that away.
    /// </summary>
    /// <param name="page">Where the app says its page is, or null if it has none.</param>
    /// <param name="window">The inside of the window, without a title bar.</param>
    public static PageScale ScaleOf(ScreenRect? page, ScreenRect window)
    {
        if (page is not { Width: > 0, Height: > 0 } p || window.Width <= 0 || window.Height <= 0) return PageScale.None;
        double x = p.Width / window.Width, y = p.Height / window.Height;
        // Both ways by the same amount, and one that display scaling could cause: anything else is just a smaller page.
        if (Math.Abs(x / y - 1) > 0.02 || x is < 1.04 or > 5.1) return PageScale.None;
        return new PageScale(x, p.Left, p.Top, window.Left, window.Top);
    }

    /// <summary>
    /// The part of an item that shows beside a menu down the left edge of the window. Rows of posters scroll
    /// underneath it, and apps don't say so.
    /// </summary>
    public static ScreenRect BesideMenu(ScreenRect r, IEnumerable<ScreenRect> visible, ScreenRect window)
    {
        double left = r.Left;
        foreach (var m in visible)
            if (m.Left >= window.Left - 2 && m.Left < window.Left + window.Width * 0.05 && m.Right < window.Left + window.Width * 0.4 && m.Left < r.Left &&
                m.Right > left && m.Right < r.Right - 12 && m.Bottom > r.Top && m.Top < r.Bottom) left = m.Right;
        return r with { Left = left };
    }

    static bool IsInside(ScreenRect inner, ScreenRect outer) =>
        outer.ContainsPoint(inner.CenterX, inner.CenterY) && inner.Width * inner.Height < outer.Width * outer.Height * 0.95;

    /// <summary>Holds several things nearly as tall as itself, side by side or stacked: a row or list, not a poster with buttons on it.</summary>
    static bool IsRow(IReadOnlyList<PageItem> items, List<int> real, int i)
    {
        var r = items[i].Rect;
        return real.Count(o => o != i && r.Contains(items[o].Rect) && IsInside(items[o].Rect, r) &&
            (items[o].Rect.Height >= r.Height * 0.4 || items[o].Rect.Width >= r.Width * 0.6)) >= 2;
    }

    /// <summary>
    /// The title lines right under a poster open the same page, so stopping at each of them only gets in the way.
    /// Only for posters: the link below something wide is likely a link of its own.
    /// </summary>
    static bool IsCaption(IReadOnlyList<PageItem> items, List<int> kept, int i, ScreenRect window)
    {
        if (items[i].Kind != PageItemKind.Link) return false;
        var r = items[i].Rect;
        foreach (int p in kept)
        {
            var poster = items[p].Rect;
            if (p == i || items[p].Kind == PageItemKind.Area || poster.Width > window.Width * 0.45 || poster.Height < r.Height * 3) continue;
            if (Math.Abs(r.Left - poster.Left) > poster.Width * 0.1 || r.Right > poster.Right + poster.Width * 0.1) continue;
            // Lines follow each other closely. A heading further down belongs to the next row.
            double bottom = poster.Bottom;
            foreach (int line in kept.Where(l => items[l].Kind == PageItemKind.Link && l != p && Math.Abs(items[l].Rect.Left - r.Left) < 4 &&
                items[l].Rect.Top >= poster.Bottom - 4 && items[l].Rect.Top <= r.Top).OrderBy(l => items[l].Rect.Top))
            {
                var l = items[line].Rect;
                if (l.Top - bottom > l.Height * 0.7) break;
                if (line == i) return true;
                bottom = l.Bottom;
            }
        }
        return false;
    }
}

/// <summary>Turns the positions an app reports into where things are on the screen.</summary>
public readonly record struct PageScale(double Factor, double FromX, double FromY, double ToX, double ToY)
{
    public static readonly PageScale None = new(1, 0, 0, 0, 0);

    public ScreenRect Apply(ScreenRect r) => Factor == 1 ? r : new(
        ToX + (r.Left - FromX) / Factor, ToY + (r.Top - FromY) / Factor, ToX + (r.Right - FromX) / Factor, ToY + (r.Bottom - FromY) / Factor);
}
