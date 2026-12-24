using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LibVLCSharp.Shared;
using Viewer.Core;
using VlcPlayer = LibVLCSharp.Shared.MediaPlayer;
using WindowsPlayer = System.Windows.Media.MediaPlayer;

namespace Viewer.App;

// A pane has exactly one player. The Windows path uses the OS codecs and a
// DrawingImage, so it also works when neither optional native runtime is present.
internal sealed class PlaybackSession
{
    public VlcPlayer? Native { get; }
    // A split can be requested between Open() and the first media event.
    // Preserve the intended state without reporting that a frame is playing.
    public bool? StartingPlayback { get; set; }
    public bool WantsPlayback => StartingPlayback ?? IsPlaying;
    private readonly WindowsPlayer? _windows;
    private readonly Grid? _surface;
    private readonly Image? _image;
    private bool _playing, _opened, _closed;
    private long? _pendingSeek;
    private float _speed = 1;
    public PlaybackSession(VlcPlayer native) => Native = native;

    public PlaybackSession(Grid? surface, Action ready, Action failed, Action finished)
    {
        _windows = new WindowsPlayer { ScrubbingEnabled = surface != null, IsMuted = true, Volume = 0 };
        _surface = surface;
        if (surface != null)
        {
            _image = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
            surface.Children.Add(_image);
        }
        _windows.MediaOpened += (_, _) =>
        {
            if (_closed) return;
            if (_image == null && !_windows.HasAudio) { failed(); return; }
            if (_image != null)
            {
                if (!_windows.HasVideo || _windows.NaturalVideoWidth <= 0 || _windows.NaturalVideoHeight <= 0)
                {
                    failed();
                    return;
                }
                _image.Source = new DrawingImage(new VideoDrawing
                {
                    Player = _windows, Rect = new Rect(0, 0, _windows.NaturalVideoWidth, _windows.NaturalVideoHeight)
                });
            }
            _opened = true;
            if (_pendingSeek is long start) Time = start;
            _windows.SpeedRatio = _speed;
            ready();
        };
        _windows.MediaFailed += (_, _) => { if (!_closed) { _playing = false; failed(); } };
        _windows.MediaEnded += (_, _) => { if (!_closed) { _playing = false; finished(); } };
    }

    public void Open(string path)
    {
        if (MediaLibrary.LocalPath(path) is not string local) throw new InvalidDataException();
        _windows!.Open(new Uri(local, UriKind.Absolute));
    }

    public bool IsPlaying => Native?.IsPlaying ?? _playing;
    public bool Paused => Native is { } native ? native.State == VLCState.Paused : _opened && !_playing;
    public uint VoutCount => Native?.VoutCount ?? (_opened && _image != null ? 1u : 0u);
    public long Length => Native?.Length ?? (_windows!.NaturalDuration.HasTimeSpan ? (long)_windows.NaturalDuration.TimeSpan.TotalMilliseconds : 0);
    public long Time
    {
        get => Native?.Time ?? (long)_windows!.Position.TotalMilliseconds;
        set
        {
            if (Native != null) Native.Time = value;
            else if (!_opened) _pendingSeek = value;
            else _windows!.Position = TimeSpan.FromMilliseconds(Math.Clamp(value, 0, Math.Max(0, Length - 1)));
        }
    }
    public int Volume
    {
        set
        {
            if (Native != null) Native.Volume = value;
            else _windows!.Volume = Math.Clamp(value / 100d, 0, 1);
        }
    }
    public void SetWindowsSound(bool muted, int volume)
    {
        Volume = volume;
        _windows!.IsMuted = muted;
    }
    public void SetPause(bool pause)
    {
        if (StartingPlayback.HasValue) StartingPlayback = !pause;
        if (Native != null) { Native.SetPause(pause); return; }
        if (!_opened || _closed) return;
        if (pause) _windows!.Pause();
        else _windows!.Play();
        _playing = !pause;
    }
    public int SetRate(float rate)
    {
        if (Native != null) return Native.SetRate(rate);
        _speed = rate;
        if (_opened) _windows!.SpeedRatio = rate;
        return 0;
    }
    public (uint Width, uint Height) Size()
    {
        if (Native == null) return ((uint)_windows!.NaturalVideoWidth, (uint)_windows.NaturalVideoHeight);
        uint width = 0, height = 0;
        Native.Size(0, ref width, ref height);
        return VideoSnapshot.SwapsAxes(VideoSnapshot.Orientation(Native)) ? (height, width) : (width, height);
    }
    public void ShowWindowsImage(bool show)
    {
        if (_image != null) _image.Visibility = show ? Visibility.Visible : Visibility.Hidden;
    }
    public void CloseWindows()
    {
        _closed = true;
        _playing = false;
        _windows!.IsMuted = true;
        _windows.Close();
        if (_image != null) { _image.Source = null; _surface!.Children.Remove(_image); }
    }
}
