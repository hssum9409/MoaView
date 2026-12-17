namespace Viewer.Core;

// A single folder snapshot. Keep the previous pass for back navigation and
// retain the remainder of the current pass when a user revisits a photo.
public sealed class ShuffleOrder(int[] candidates, int current, Random? random = null)
{
    private readonly Random _random = random ?? Random.Shared;
    private readonly List<int> _history = [current];
    private int[]? _pass;
    private int _cursor, _next;

    public int Current => _history[_cursor];
    public bool CanGoBack => _cursor > 0 && _history[_cursor - 1] >= 0;
    public bool CanAdvance(bool repeat) => _cursor + 1 < _history.Count ||
        (_pass == null ? candidates.Any(item => item != Current) :
            _next < _pass.Length || (repeat && candidates.Length > 1));

    // Prepare the next pass once, without consuming a step for a presenter preview.
    public int Peek(bool repeat)
    {
        if (!CanAdvance(repeat)) return -1;
        if (_cursor + 1 < _history.Count) return _history[_cursor + 1];
        if (_pass == null || _next >= _pass.Length)
        {
            if (_pass == null)
            {
                _pass = candidates.Where(i => i != Current).ToArray();
                // The starting item may be a video excluded from photo-only navigation.
            }
            else _pass = (int[])candidates.Clone();
            _random.Shuffle(_pass);
            if (_pass.Length > 1 && _pass[0] == Current)
            {
                int other = _random.Next(1, _pass.Length);
                (_pass[0], _pass[other]) = (_pass[other], _pass[0]);
            }
            _next = 0;
        }
        return _pass[_next];
    }

    public int Move(int direction, bool repeat)
    {
        if (direction < 0) return CanGoBack ? _history[--_cursor] : -1;
        int next = Peek(repeat);
        if (next < 0) return -1;
        if (_cursor + 1 < _history.Count) return _history[++_cursor];
        if (_history.Count == 1 && _pass?.Length == candidates.Length) _history[0] = -1;
        int trim = Math.Max(0, _cursor - candidates.Length);
        _history.RemoveRange(0, trim);
        _cursor -= trim;
        _history.Add(next);
        _next++;
        return _history[++_cursor];
    }
}
