namespace Viewer.Core;

public enum MusicRepeat { All, One, Off }

public sealed class MusicQueue
{
    public const string Formats = "*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.aiff;*.aif";
    private static readonly HashSet<string> Extensions = new(Formats.Split(';').Select(s => s[1..]), StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _tracks = [];
    public IReadOnlyList<string> Tracks => _tracks;
    public int Index { get; set; } = -1;
    public MusicRepeat Mode { get; set; }
    public string? Current => (uint)Index < (uint)_tracks.Count ? _tracks[Index] : null;

    public static bool Accepts(string path) => Extensions.Contains(Path.GetExtension(path)) && MediaLibrary.LocalPath(path) != null;

    public void Add(IEnumerable<string> paths)
    {
        var known = new HashSet<string>(_tracks, StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
            if (Accepts(path) && known.Add(path)) _tracks.Add(path);
        if (Index < 0 && _tracks.Count > 0) Index = 0;
    }

    public int Next(int direction, bool automatic)
    {
        if (Current == null) return -1;
        if (automatic && Mode == MusicRepeat.One) return Index;
        int next = Index + Math.Sign(direction);
        if (automatic && Mode == MusicRepeat.Off && next == _tracks.Count) return -1;
        return (next + _tracks.Count) % _tracks.Count;
    }

    public void Remove(int at)
    {
        if ((uint)at >= (uint)_tracks.Count) return;
        _tracks.RemoveAt(at);
        if (at < Index || Index >= _tracks.Count) Index--;
    }

    public void Clear()
    {
        _tracks.Clear();
        Index = -1;
    }
}
