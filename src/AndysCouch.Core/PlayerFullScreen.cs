namespace AndysCouch.Core;

/// <summary>
/// Decides when to press F in a web player. An app's window being full screen isn't enough: its page can still show
/// a scroll bar, which only goes away in the player's own full screen. F switches back and forth, so it's pressed
/// once per visit to the player, and never when the player says it's already full screen.
/// </summary>
public sealed class PlayerFullScreen
{
    bool _handled, _seen;

    /// <summary>Forgets the current player, for when another app comes to the front.</summary>
    public void Reset() => _handled = _seen = false;

    /// <summary>Takes one look at the app and says whether to press F now.</summary>
    /// <param name="player">A video player's position bar is showing.</param>
    /// <param name="browsing">There's no player, but enough buttons and posters that this is an ordinary page.</param>
    /// <param name="canPress">False when F would end up somewhere else, such as in a text box.</param>
    public bool Look(bool player, bool browsing, bool canPress, IEnumerable<string> buttonNames)
    {
        if (!player)
        {
            // A player hides its controls after a few seconds, so only a page to browse means the video was left.
            if (browsing) Reset();
            return false;
        }
        if (_handled) return false;
        if (buttonNames.Any(IsExitButton)) { _handled = true; return false; }
        // Twice in a row, so the player has had time to start listening for keys.
        if (!_seen) { _seen = true; return false; }
        if (!canPress) return false;
        return _handled = true;
    }

    /// <summary>"Exit full screen (f)", "Exit Fullscreen" and the like.</summary>
    public static bool IsExitButton(string name)
    {
        var letters = string.Concat(name.Where(char.IsLetter));
        return letters.Contains("exitfullscreen", StringComparison.OrdinalIgnoreCase);
    }
}
