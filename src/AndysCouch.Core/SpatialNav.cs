namespace AndysCouch.Core;

/// <summary>A rectangle on the screen, in pixels.</summary>
public readonly record struct ScreenRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
    public double CenterX => (Left + Right) / 2;
    public double CenterY => (Top + Bottom) / 2;

    public bool Contains(ScreenRect o) => o.Left >= Left && o.Right <= Right && o.Top >= Top && o.Bottom <= Bottom;
    /// <summary>The part of this that's inside another, or null if none is.</summary>
    public ScreenRect? Within(ScreenRect o)
    {
        var r = new ScreenRect(Math.Max(Left, o.Left), Math.Max(Top, o.Top), Math.Min(Right, o.Right), Math.Min(Bottom, o.Bottom));
        return r.Width > 0 && r.Height > 0 ? r : null;
    }
    public bool ContainsPoint(double x, double y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
}

/// <summary>
/// Works out which button or poster an arrow key should go to in an app that was made for a mouse,
/// from nothing but where everything is on the screen.
/// </summary>
public static class SpatialNav
{
    /// <summary>Whether something is worth stopping at: on screen, not tiny, and not the whole page.</summary>
    public static bool IsTarget(ScreenRect r, ScreenRect window) =>
        HasSize(r, window) && window.ContainsPoint(r.CenterX, r.CenterY);

    /// <summary>Not tiny, and not the whole page, wherever it is.</summary>
    public static bool HasSize(ScreenRect r, ScreenRect window) =>
        r.Width >= 12 && r.Height >= 12 && r.Width * r.Height < window.Width * window.Height * 0.5;

    /// <summary>
    /// Where to begin: the top left item, leaving out the menu bar along the top and anything at the very bottom
    /// if there's something in between. Returns -1 if there is nothing at all.
    /// </summary>
    public static int First(IReadOnlyList<ScreenRect> items, ScreenRect window)
    {
        double top = window.Top + window.Height * 0.12, bottom = window.Top + window.Height * 0.9;
        return Best(items, r => r.CenterY >= top && r.CenterY <= bottom ? r.Top * 3 + r.Left : null) is var i and >= 0
            ? i : Best(items, r => r.Top * 3 + r.Left);
    }

    /// <summary>The closest item in that direction, or -1. Left and right stay in the same row.</summary>
    public static int Next(IReadOnlyList<ScreenRect> items, ScreenRect from, NavDirection direction)
    {
        bool sideways = direction is NavDirection.Left or NavDirection.Right;
        return Best(items, r =>
        {
            // A poster and the link inside it are the same thing to whoever holds the remote.
            if (r.Contains(from) || from.Contains(r)) return null;

            var (gap, ahead) = direction switch
            {
                NavDirection.Right => (r.Left - from.Right, r.CenterX - from.CenterX),
                NavDirection.Left => (from.Left - r.Right, from.CenterX - r.CenterX),
                NavDirection.Down => (r.Top - from.Bottom, r.CenterY - from.CenterY),
                _ => (from.Top - r.Bottom, from.CenterY - r.CenterY),
            };
            // Neighbours may overlap a little, but it has to be mostly past where we are.
            double size = sideways ? Math.Min(r.Width, from.Width) : Math.Min(r.Height, from.Height);
            if (ahead <= 0 || gap < -size * 0.4) return null;
            if (sideways)
            {
                double overlap = Math.Min(r.Bottom, from.Bottom) - Math.Max(r.Top, from.Top);
                // Only just touching isn't the same row.
                if (overlap < Math.Min(r.Height, from.Height) * 0.25) return null;
                // A row can run on underneath the menu beside it: what overlaps isn't closer than what's next to us.
                return Math.Abs(gap) + Math.Abs(r.CenterY - from.CenterY);
            }
            gap = Math.Max(0, gap);
            double beside = Math.Max(0, Math.Max(r.Left - from.Right, from.Left - r.Right));
            // What's off to the side has to be all the way past, or it's level with us, and is a last choice.
            if (beside > 0 && (direction == NavDirection.Down ? r.Top < from.Bottom : r.Bottom > from.Top)) return null;
            return gap * 2 + beside * 4 + Math.Abs(r.CenterX - from.CenterX) * 0.2;
        });
    }

    /// <summary>
    /// Where to go when nothing is level: from a small line in a menu to the posters beside it, if they're about as high,
    /// and from the start of a row back to the menu, however far up that is. Or -1.
    /// </summary>
    public static int Beside(IReadOnlyList<ScreenRect> items, ScreenRect from, NavDirection direction) => Best(items, r =>
    {
        double gap = direction == NavDirection.Right ? r.Left - from.Right : from.Left - r.Right;
        double apart = Math.Max(r.Top - from.Bottom, from.Top - r.Bottom);
        if (gap < 0 || (direction == NavDirection.Right && (from.Height > r.Height * 0.5 || apart > from.Height * 2))) return null;
        return gap + Math.Max(0, apart) * 2;
    });

    static int Best(IReadOnlyList<ScreenRect> items, Func<ScreenRect, double?> cost)
    {
        int best = -1;
        double lowest = double.MaxValue;
        for (int i = 0; i < items.Count; i++)
            if (cost(items[i]) is { } c && c < lowest) (best, lowest) = (i, c);
        return best;
    }
}
