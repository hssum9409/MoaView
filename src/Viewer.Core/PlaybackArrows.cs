namespace Viewer.Core;

/// <summary>Arrow behavior belongs to a browsing session, not a saved property of a directory.</summary>
public sealed class PlaybackArrows
{
    private bool? _photoFirst;
    private long _watched, _position;
    private long? _lastAdvance;
    public bool Browsing { get; private set; }

    public void BeginFolder()
    {
        _photoFirst = null;
        Browsing = false;
        Interrupt();
    }

    public void Select(MediaKind kind)
    {
        _photoFirst ??= kind == MediaKind.Picture;
        Browsing = _photoFirst == true && kind == MediaKind.Video;
        _watched = 0;
        Interrupt();
    }

    public void CopyFrom(PlaybackArrows source)
    {
        _photoFirst = source._photoFirst;
        Browsing = source.Browsing;
        _watched = source._watched;
        Interrupt();
    }

    public void Interrupt() => _lastAdvance = null;

    // Sample a monotonic clock only while output is advancing. A seek, pause,
    // stalled decoder or a switch between players must not add its time gap.
    public bool Observe(long now, long position, bool playing)
    {
        if (!Browsing) return false;
        if (!playing) { Interrupt(); return false; }
        if (_lastAdvance is long previous)
        {
            if (position == _position) return false;
            long elapsed = now - previous;
            // VLC can publish timestamps in batches, several ticks apart.
            if (elapsed is > 0 and <= 750 && position > _position) _watched += elapsed;
        }
        _lastAdvance = now;
        _position = position;
        if (_watched < 10000) return false;
        Browsing = false;
        return true;
    }
}
