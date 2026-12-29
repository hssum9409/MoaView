namespace Viewer.App;

// WPF sends fractions of a detent on precision wheels. Use the input timestamps
// so a busy renderer cannot turn a queued burst into separate page turns.
internal sealed class PdfPageWheel
{
    private int _direction, _pending, _lastInput, _lastTurn;
    private bool _turned;

    public void Reset()
    {
        _direction = _pending = 0;
        _turned = false;
    }

    public bool Accept(int delta, int timestamp, int notches)
    {
        if (delta == 0 || notches == 0) return false;
        int direction = Math.Sign(delta);
        if (direction != _direction || unchecked((uint)(timestamp - _lastInput)) > 550) Reset();
        _lastInput = timestamp;
        _direction = direction;
        if (_turned && unchecked((uint)(timestamp - _lastTurn)) < 325) return false;
        _pending += Math.Abs(Math.Clamp(delta, -360, 360));
        if (_pending < 120 * notches) return false;
        _pending = 0;
        _lastTurn = timestamp;
        _turned = true;
        return true;
    }
}
