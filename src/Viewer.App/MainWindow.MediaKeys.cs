using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private string? _seekKey;
    private readonly DispatcherTimer _feedbackTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };

    // During an asynchronous open the extension is available before the decoder.
    // A held photo-navigation key must stop on the first video even in that gap.
    private VideoPlayback? ActivePlayback
    {
        get
        {
            if (Workspace is ArchivePlayer archive) return archive.Video;
            if (VisibleDeck?.Active is { } pane)
                return pane.Video.Session != null || !pane.HasPhoto && IsMedia(pane.Current) ? pane.Video : null;
            return Workspace == null && (HasPlayback || _image == null && IsMedia(_path)) ? _videoPlayer : null;
        }
    }

    private static bool IsMedia(string? path) =>
        path != null && MediaLibrary.Classify(path) is MediaKind.Video or MediaKind.Audio;

    internal string? ResolveShortcut(string key, bool repeat)
    {
        _shortcuts.TryGetValue(key, out var action);
        if (!repeat) _seekKey = null;
        var pane = VisibleDeck?.Active;
        if (Workspace != null && pane == null && Workspace is not ArchivePlayer) return action;
        if (action is "PageBack" or "PageNext")
        {
            if (Workspace == null && _image?.Info is { Animated: false, Count: > 1 }) return action;
            return action == "PageBack" ? "Previous" : "Next";
        }
        var video = ActivePlayback;
        if (video != null)
        {
            if (action == "First") return "SeekStart";
            if (action == "Last") return "SeekEnd";
            bool seek = _settings.MediaArrows == MediaArrowMode.Seek ||
                _settings.MediaArrows == MediaArrowMode.Auto && !video.Arrows.Browsing;
            if (seek && (key, action) is ("Left", "Previous") or ("Right", "Next"))
            {
                if (repeat && _seekKey != key) return "Ignore";
                _seekKey = key;
                return key == "Left" ? "SeekBack" : "SeekForward";
            }
        }
        else if (key == "Space" && action == "Play")
        {
            if (pane is { HasPhoto: true, CanPlay: false }) return "PaneSlide";
            if (Workspace == null && _image?.Info.Animated == false) return "Slide";
        }
        // Existing user assignments take precedence over new Up/Down defaults.
        return action ?? key switch
        {
            "Up" => video != null ? "VolumeUp" : "Larger",
            "Down" => video != null ? "VolumeDown" : "Smaller",
            _ => null
        };
    }

    internal void ObserveVideo(VideoPlayback video, FrameworkElement target)
    {
        if (!video.Arrows.Browsing || video.Session is not { } session) return;
        bool changed = video.Arrows.Observe(Environment.TickCount64, session.Time, session.IsPlaying);
        if (_settings.MediaArrows != MediaArrowMode.Auto || video != ActivePlayback || _closing ||
            !IsActive && Presenter?.IsActive != true) return;
        if (changed)
            ShowMediaFeedback(target, $"← →  {_settings.SeekSeconds}초 이동", "PgUp / PgDn  파일 이동", null);
        else if (!video.AnnouncedBrowsing)
        {
            video.AnnouncedBrowsing = true;
            ShowMediaFeedback(target, "← →  파일 이동", "10초 시청 후 재생 위치 이동", null);
        }
    }

    private static bool CanRepeat(string action) => action is "Previous" or "Next" or "Back5" or "Forward5" or
        "SeekBack" or "SeekForward" or "VolumeUp" or "VolumeDown" or "Larger" or "Smaller" or "Step" or "StepBack";

    private bool HandleMediaKey(string command)
    {
        if (command is not ("SeekBack" or "SeekForward" or "Back5" or "Forward5" or "SeekStart" or "SeekEnd" or
            "VolumeUp" or "VolumeDown") || ActivePlayback is not { } video) return false;
        if (video.Session is not { } player) return true;
        var pane = VisibleDeck?.Active;
        var archive = Workspace as ArchivePlayer;
        FrameworkElement target = (FrameworkElement?)pane ?? (FrameworkElement?)archive ?? Stage;
        if (command is "VolumeUp" or "VolumeDown")
        {
            int delta = command == "VolumeUp" ? _settings.VolumeStep : -_settings.VolumeStep;
            int volume;
            if (pane != null) volume = pane.AdjustVolume(delta);
            else if (archive != null) volume = archive.AdjustVolume(delta);
            else
            {
                volume = Math.Clamp(PlaybackVolume + delta, 0, 100);
                VolumeSlider.Value = volume;
                if (_isMuted != (volume == 0)) SetMuted(volume == 0);
            }
            ShowMediaFeedback(target, $"음량 {volume}%", "", volume / 100d);
            return true;
        }

        long length = player.Length;
        if (length <= 0) return true;
        string caption;
        long position;
        if (command is "SeekStart" or "SeekEnd")
        {
            bool end = command == "SeekEnd";
            caption = end ? "끝" : "처음";
            position = end ? length - 1 : 0;
            if (end) player.SetPause(true);
            video.Seek(position);
        }
        else
        {
            bool back = command is "SeekBack" or "Back5";
            int seconds = command is "Back5" or "Forward5" ? _settings.FineSeekSeconds : _settings.SeekSeconds;
            (position, int total) = video.SeekBy(back ? -seconds : seconds);
            caption = back ? $"↶  {total}초" : $"{total}초  ↷";
        }
        string time = TimeLabel(position == length - 1 ? length : position).PadLeft(5, '0');
        ShowMediaFeedback(target, caption, $"{time} / {TimeLabel(length).PadLeft(5, '0')}", (double)position / length);
        return true;
    }

    private void ShowMediaFeedback(FrameworkElement target, string caption, string detail, double? fraction)
    {
        _feedbackTimer.Stop();
        if (MediaFeedback.PlacementTarget != target) MediaFeedback.IsOpen = false;
        MediaFeedback.PlacementTarget = target;
        MediaAction.Text = caption;
        MediaPosition.Text = detail;
        MediaPosition.Visibility = ShowIf(detail.Length != 0);
        MediaGauge.Visibility = ShowIf(fraction.HasValue);
        ((ScaleTransform)MediaProgress.RenderTransform).ScaleX = Math.Clamp(fraction ?? 0, 0, 1);
        _feedbackTimer.Interval = TimeSpan.FromMilliseconds(fraction.HasValue ? 900 : 1700);
        MediaFeedback.IsOpen = true;
        _feedbackTimer.Start();
    }

    internal void HideMediaFeedback()
    {
        _feedbackTimer.Stop();
        if (MediaFeedback == null) return;
        MediaFeedback.IsOpen = false;
        MediaFeedback.PlacementTarget = null;
    }
}
