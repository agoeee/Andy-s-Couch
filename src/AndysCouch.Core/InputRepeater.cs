namespace AndysCouch.Core;

/// <summary>What the couch does, independent of controller or keyboard.</summary>
public enum PadAction { Up, Down, Left, Right, Select, Back, Menu, Home, PreviousLetter, NextLetter }

/// <summary>
/// Raw controller state (all connected controllers combined), in Xbox terms: A = confirm, B = back,
/// Start = menu, View = the small left button, Guide = the PlayStation / Switch Home button.
/// </summary>
public readonly record struct PadState(
    bool Up, bool Down, bool Left, bool Right,
    bool A, bool B, bool Start, bool View, bool Guide = false, bool L1 = false, bool R1 = false)
{
    public PadState Or(PadState o) => new(
        Up || o.Up, Down || o.Down, Left || o.Left, Right || o.Right,
        A || o.A, B || o.B, Start || o.Start, View || o.View, Guide || o.Guide,
        L1 || o.L1, R1 || o.R1);
}

/// <summary>
/// Turns raw controller states into actions: held directions and shoulder buttons repeat, A and B fire once,
/// Start alone opens the menu, and holding View + Start fires Home.
/// </summary>
public sealed class InputRepeater
{
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromMilliseconds(400);
    public TimeSpan RepeatInterval { get; init; } = TimeSpan.FromMilliseconds(110);
    public TimeSpan ComboHold { get; init; } = TimeSpan.FromMilliseconds(1000);

    readonly TimeSpan?[] _nextRepeat = new TimeSpan?[6];
    PadState _prev;
    bool _startAlone;
    TimeSpan? _comboSince;
    bool _comboFired;

    public IReadOnlyList<PadAction> Update(PadState s, TimeSpan now)
    {
        // Nothing held now or last time, which is nearly always: nothing to do.
        if (s == default && _prev == default) return Array.Empty<PadAction>();

        var actions = new List<PadAction>();

        bool comboHeld = s.View && s.Start;

        // Directions are ignored while the Home combo is being held.
        Direction(0, s.Up && !comboHeld, PadAction.Up);
        Direction(1, s.Down && !comboHeld, PadAction.Down);
        Direction(2, s.Left && !comboHeld, PadAction.Left);
        Direction(3, s.Right && !comboHeld, PadAction.Right);

        Direction(4, s.L1, PadAction.PreviousLetter);
        Direction(5, s.R1, PadAction.NextLetter);

        // The PlayStation / Switch Home button goes straight back to the couch.
        if (s.Guide && !_prev.Guide) actions.Add(PadAction.Home);

        if (s.A && !_prev.A && !comboHeld) actions.Add(PadAction.Select);
        if (s.B && !_prev.B && !comboHeld) actions.Add(PadAction.Back);

        if (s.Start && !_prev.Start) _startAlone = !s.View;
        if (s.Start && s.View) _startAlone = false;
        if (!s.Start && _prev.Start && _startAlone) { actions.Add(PadAction.Menu); _startAlone = false; }

        if (comboHeld)
        {
            _comboSince ??= now;
            if (!_comboFired && now - _comboSince.Value >= ComboHold)
            {
                actions.Add(PadAction.Home);
                _comboFired = true;
            }
        }
        else
        {
            _comboSince = null;
            _comboFired = false;
        }

        _prev = s;
        return actions;

        void Direction(int i, bool held, PadAction action)
        {
            if (!held) { _nextRepeat[i] = null; return; }
            if (_nextRepeat[i] is null)
            {
                actions.Add(action);
                _nextRepeat[i] = now + InitialDelay;
            }
            else if (now >= _nextRepeat[i]!.Value)
            {
                actions.Add(action);
                _nextRepeat[i] = now + RepeatInterval;
            }
        }
    }
}
