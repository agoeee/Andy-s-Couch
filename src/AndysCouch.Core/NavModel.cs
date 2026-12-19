namespace AndysCouch.Core;

public enum NavDirection { Up, Down, Left, Right }

/// <summary>
/// Which tile is selected on the home screen. Rows scroll sideways; moving up or down returns
/// to the tile you last had selected in that row, the way Android TV does.
/// </summary>
public sealed class NavModel
{
    int[] _lengths = Array.Empty<int>();
    int[] _remembered = Array.Empty<int>();

    public int Row { get; private set; } = -1;
    public int Col { get; private set; } = -1;
    public bool HasSelection => Row >= 0 && Col >= 0;

    public void SetRows(IReadOnlyList<int> lengths)
    {
        var oldRemembered = _remembered;
        _lengths = lengths.ToArray();
        _remembered = new int[_lengths.Length];
        for (int i = 0; i < _lengths.Length; i++)
            _remembered[i] = i < oldRemembered.Length ? Math.Clamp(oldRemembered[i], 0, Math.Max(0, _lengths[i] - 1)) : 0;

        if (Row >= 0 && Row < _lengths.Length && _lengths[Row] > 0)
        {
            Col = Math.Clamp(Col, 0, _lengths[Row] - 1);
            return;
        }
        var first = Array.FindIndex(_lengths, l => l > 0);
        Row = first;
        Col = first >= 0 ? _remembered[first] : -1;
    }

    /// <summary>For when it's known where every row and the selection should be now.</summary>
    public void SetRows(IReadOnlyList<int> lengths, IReadOnlyList<int> columns, int row)
    {
        _lengths = lengths.ToArray();
        _remembered = _lengths.Select((l, i) => Math.Clamp(columns[i], 0, Math.Max(0, l - 1))).ToArray();
        Row = row >= 0 && row < _lengths.Length && _lengths[row] > 0 ? row : Array.FindIndex(_lengths, l => l > 0);
        Col = Row >= 0 ? _remembered[Row] : -1;
    }

    public bool Move(NavDirection dir)
    {
        if (!HasSelection) return false;
        switch (dir)
        {
            case NavDirection.Left:
                if (Col == 0) return false;
                Col--; _remembered[Row] = Col; return true;
            case NavDirection.Right:
                if (Col >= _lengths[Row] - 1) return false;
                Col++; _remembered[Row] = Col; return true;
            default:
                int step = dir == NavDirection.Up ? -1 : 1;
                for (int r = Row + step; r >= 0 && r < _lengths.Length; r += step)
                {
                    if (_lengths[r] == 0) continue;
                    Row = r;
                    Col = Math.Clamp(_remembered[r], 0, _lengths[r] - 1);
                    return true;
                }
                return false;
        }
    }

    /// <summary>The tile a row is at: the selected one, or the one last selected there.</summary>
    public int ColumnIn(int row) => row >= 0 && row < _remembered.Length ? _remembered[row] : 0;

    /// <summary>
    /// In a list sorted by title: the first title of the next letter, or going back, of this letter and then the
    /// one before it. Titles that don't start with a letter count as one group.
    /// </summary>
    public static int JumpLetter(IReadOnlyList<string> titles, int from, bool forward)
    {
        char Letter(int i) => titles[i].FirstOrDefault(char.IsLetterOrDigit) is var c && char.IsLetter(c) ? char.ToUpperInvariant(c) : '#';

        int at = from;
        if (forward)
        {
            while (at < titles.Count && Letter(at) == Letter(from)) at++;
            return at < titles.Count ? at : from;
        }
        if (at > 0 && Letter(at - 1) != Letter(at)) at--;
        while (at > 0 && Letter(at - 1) == Letter(at)) at--;
        return at;
    }

    public bool SetPosition(int row, int col)
    {
        if (row < 0 || row >= _lengths.Length || col < 0 || col >= _lengths[row]) return false;
        if (row == Row && col == Col) return false;
        Row = row; Col = col; _remembered[row] = col;
        return true;
    }
}
