using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private readonly DispatcherTimer _playTimer = new(), _animateTimer = new(DispatcherPriority.Render);
    private readonly Stopwatch _clock = new();
    private long _frameDue;
    private int _animationVersion;
    private int? _pendingFrame;
    private Task _manualDecode = Task.CompletedTask;
    private readonly ImageCache<int, Shown> _recentFrames = new(48L * 1024 * 1024);
    private static readonly float[] AnimationRates = [0.25f, 0.5f, 0.75f, 1, 1.25f, 1.5f, 2, 3, 4];
    private static readonly float[] MovieRates = [0.5f, 0.75f, 1, 1.25f, 1.5f, 2];
    private long? _loopA, _loopB;
    private bool _repeatCurrent;
    private string? _subtitleUri;
    private bool _animationPlaying, _syncPlayback, _retryingVideo, _outputStarted, _isMuted;
    private bool _trackMuted;
    private int PlaybackVolume => IsAudio ? _settings.TrackVolume : _settings.Volume;
    private float _rate = 1;
    private string? _resolution, _mediaFormat;
    private static readonly Geometry PlayGlyph = Geometry.Parse("M4 1L19 10L4 19Z");
    private static readonly Geometry PauseGlyph = Geometry.Parse("M4 2H8V18H4Z M13 2H17V18H13Z");
    internal static readonly Geometry SoundOn = Geometry.Parse("M1 7H5L11 2V18L5 13H1Z M15 6Q19 10 15 14 M18 3Q25 10 18 17");
    internal static readonly Geometry SoundOff = Geometry.Parse("M1 7H5L11 2V18L5 13H1Z M15 7L20 13M15 13L20 7");

    private void SetupPlayback()
    {
        _playTimer.Interval = TimeSpan.FromMilliseconds(100);
        _playTimer.Tick += (_, _) => UpdatePlayback();
        _animateTimer.Tick += async (_, _) => await TickAnimation();
        VolumeSlider.Value = _settings.Volume;
    }

    private async Task StartPlayback(string path, long sequence, bool retry = false, bool forcePlay = false, long startAt = 0)
    {
        _outputStarted = false;
        _resolution = null;
        _retryingVideo = retry;
        if (!retry && !forcePlay)
        {
            _isMuted = IsAudio ? _trackMuted || PlaybackVolume == 0 : _settings.StartMuted;
            SetRepeat(!IsAudio && _settings.RepeatVideos);
            ScheduleSlide();
        }
        AudioTools.Visibility = Transport.Visibility = Visibility.Visible;
        MovieArea.Visibility = ShowIf(!IsAudio);
        UpdateChrome();
        _syncPlayback = true;
        VolumeSlider.Value = PlaybackVolume;
        ConfigureTransport(0);
        SeekBar.Value = 0;
        PositionText.Text = "0:00 / 0:00";
        ImageStats.Text = IsAudio ? _mediaFormat : "동영상 여는 중";
        SpeakerIcon.Data = _isMuted ? SoundOff : SoundOn;
        PlayIcon.Data = PlayGlyph;
        _syncPlayback = false;
        await _videoPlayer.StartAsync(path, () =>
        {
            bool play = _settings.AutoPlay || _slides || forcePlay;
            if (Workspace != null) _resumeMovie = play;
            return (play && Workspace == null, _isMuted || Workspace != null, PlaybackVolume);
        },
            !retry && _settings.Hardware, _rate, _subtitleUri, startAt, audioOnly: IsAudio);
        if (!_selection.IsCurrent(sequence) || !HasPlayback) return;
        _clock.Restart();
        _playTimer.Start();
        UpdateInfo();
    }

    private async void VideoFailed()
    {
        if (!HasPlayback || _path == null || _closing) return;
        if (!_retryingVideo && _videoPlayer.HardwareRequested)
        {
            _playTimer.Stop();
            _retryingVideo = true;
            long seq = _request;
            try
            {
                await _videoPlayer.StopAsync();
                if (_selection.IsCurrent(seq)) await StartPlayback(_path, seq, true);
            }
            catch (Exception) { if (_selection.IsCurrent(seq)) ShowError("동영상 엔진을 초기화할 수 없습니다."); }
        }
        else ShowError(PlaybackComponents.Windows
            ? "Windows에서 재생할 수 없습니다. F2 설정에서 확장 미디어 구성 요소를 설치해 보세요."
            : "재생할 수 없는 파일입니다. 형식과 코덱을 확인해 주세요.");
    }

    private async void VideoFinished()
    {
        if (!HasPlayback || _closing || Workspace != null) return;
        // A truncated container can signal EOF without a playback error or a
        // single decoded frame. Treat this as startup failure, not success.
        if (!_outputStarted && !_videoPlayer.HasAudioOutput && !_videoPlayer.HasVideoOutput && _videoPlayer.Session?.VoutCount is not > 0)
        {
            VideoFailed();
            return;
        }
        PlayIcon.Data = PlayGlyph;
        _playTimer.Stop();
        if (_slides) await AdvanceSlide();
        else if (_repeatCurrent) await PlaybackCommand("Play");
        else if (IsAudio && CanMove(1)) await Navigate(1);
    }

    internal static string TimeLabel(long milliseconds)
    {
        var t = TimeSpan.FromMilliseconds(Math.Clamp(milliseconds, 0, 864000000L));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private void UpdatePlayback()
    {
        if (!HasPlayback || _videoPlayer.Session is not { } player) return;
        if (!_outputStarted)
        {
            if (IsAudio && _videoPlayer.HasAudioOutput)
            {
                _outputStarted = true;
                UpdateInfo();
            }
            else if (!IsAudio && player.VoutCount > 0)
            {
                var (w, h) = player.Size();
                if (w > 0 && h > 0)
                {
                    _outputStarted = true;
                    _resolution = $"{w} × {h}";
                    ImageStats.Text = $"{_resolution}   ·   {_mediaFormat}";
                    UpdateInfo();
                }
            }
            if (!_outputStarted && _clock.Elapsed.TotalSeconds > 9 && !player.Paused) { VideoFailed(); return; }
        }
        long length = Math.Max(0, player.Length), pos = _videoPlayer.DisplayTime;
        if (_loopA.HasValue && _loopB.HasValue && pos >= _loopB.Value && player.IsPlaying) _videoPlayer.Seek(_loopA.Value);
        PlayIcon.Data = player.IsPlaying ? PauseGlyph : PlayGlyph;
        var fraction = _videoPlayer.DisplayedFrame != null ? $".{pos % 1000:000}" : "";
        PositionText.Text = TimeLabel(pos) + fraction + " / " + TimeLabel(length);
        _syncPlayback = true;
        if (length > 0 && !SeekBar.IsMouseCaptureWithin) SeekBar.Value = 1000.0 * pos / length;
        _syncPlayback = false;
    }

    private async void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _syncPlayback || _closing) return;
        if (HasPlayback && _videoPlayer.Session is { } p && p.Length > 0)
            _videoPlayer.Seek((long)(e.NewValue / 1000 * p.Length));
        else if (_image?.Info is { Animated: true } info)
            await SeekFrame(Math.Clamp((int)Math.Round(e.NewValue) - 1, 0, info.Count - 1));
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _syncPlayback || _closing) return;
        int volume = (int)Math.Round(e.NewValue);
        if (IsAudio) _settings.TrackVolume = volume;
        else _settings.Volume = volume;
        if (_videoPlayer.Session is { } p)
        {
            p.Volume = volume;
            if (volume > 0 && _isMuted) SetMuted(false);
        }
        QueueSave();
    }

    private void SetMuted(bool state)
    {
        _isMuted = state;
        if (IsAudio) _trackMuted = state;
        if (!state && VolumeSlider.Value == 0) VolumeSlider.Value = IsAudio ? 30 : ViewerSettings.DefaultVolume;
        _videoPlayer.SetSound(state, PlaybackVolume);
        SpeakerIcon.Data = state ? SoundOff : SoundOn;
    }

    private void UpdateRepeatButton()
    {
        bool enabled = _repeatCurrent && !(HasPlayback && _slides);
        RepeatButton.Foreground = BrushOf(enabled ? "Accent" : "Light");
        System.Windows.Automation.AutomationProperties.SetItemStatus(RepeatButton, enabled ? "반복 켜짐" : "반복 꺼짐");
    }

    private void SetRepeat(bool enabled)
    {
        _repeatCurrent = enabled;
        UpdateRepeatButton();
        if (!enabled || !HasPlayback) return;
        _loopA = _loopB = null;
        LoopButton.Content = "A-B";
    }

    private async Task PlaybackCommand(string command)
    {
        var p = _videoPlayer.Session;
        switch (command)
        {
            case "Play" when HasPlayback && p != null:
                if (_videoPlayer.HasEnded && _path != null)
                {
                    var seq = _request;
                    long atFrame = _videoPlayer.DisplayedFrame == null ? 0 : _videoPlayer.DisplayTime;
                    await _videoPlayer.StopAsync();
                    if (_selection.IsCurrent(seq)) await StartPlayback(_path, seq, forcePlay: true, startAt: atFrame);
                }
                else if (p.IsPlaying) p.SetPause(true);
                else _videoPlayer.Resume();
                break;
            case "Play" when _image?.Info.Animated == true:
                if (_animationPlaying) PauseAnimation();
                else
                {
                    _playedLoops = _frameIndex == _image.Info.Count - 1 ? -1 : 0;
                    _animationPlaying = true;
                    StartAnimationClock();
                }
                break;
            case "Mute" when p != null: SetMuted(!_isMuted); break;
            case "Back5" or "Forward5" when p != null:
                _videoPlayer.Seek(_videoPlayer.DisplayTime + (command == "Back5" ? -5000 : 5000));
                break;
            case "StepBack" or "Step" when p != null && !IsAudio:
                if (_slides) SetSlideshow(false);
                await _videoPlayer.StepAsync(command == "Step" ? 1 : -1);
                UpdatePlayback();
                break;
            case "StepBack" or "Step" when _image?.Info is { Animated: true } anim:
                if (_slides) SetSlideshow(false);
                int target = (_pendingFrame ?? _frameIndex) + (command == "Step" ? 1 : -1);
                await SeekFrame((target + anim.Count) % anim.Count);
                break;
            case "Rate" or "Slower" or "Faster":
                var rates = HasPlayback ? MovieRates : AnimationRates;
                int selected = Array.IndexOf(rates, _rate);
                int at = command == "Rate" ? (selected + 1) % rates.Length :
                    Math.Clamp(selected + (command == "Faster" ? 1 : -1), 0, rates.Length - 1);
                SetRate(rates[at]);
                break;
            case string speed when speed.StartsWith("Rate:", StringComparison.Ordinal):
                if (float.TryParse(speed.AsSpan(5), System.Globalization.CultureInfo.InvariantCulture, out var value))
                    SetRate(value);
                break;
            case "Repeat" when p != null:
                bool repeat = _slides || !_repeatCurrent;
                if (_slides) SetSlideshow(false);
                SetRepeat(repeat);
                Notify(IsAudio ? (_repeatCurrent ? "한 곡 반복 켜짐" : "한 곡 반복 꺼짐") :
                    (_repeatCurrent ? "현재 영상 반복 켜짐" : "현재 영상 반복 꺼짐"));
                if (_repeatCurrent && _videoPlayer.HasEnded) await PlaybackCommand("Play");
                break;
            case "Repeat" when _image?.Info.AnimatedGif == true:
                SetRepeat(!_repeatCurrent);
                Notify(_repeatCurrent ? "현재 GIF 반복 켜짐" : "현재 GIF 반복 꺼짐");
                if (_repeatCurrent && !_animationPlaying && _frameIndex == _image.Info.Count - 1)
                    await PlaybackCommand("Play");
                break;
            case "Loop" when p != null:
                if (_slides) SetSlideshow(false);
                SetRepeat(false);
                if (_loopA == null) { _loopA = _videoPlayer.DisplayTime; LoopButton.Content = "A …"; }
                else if (_loopB == null && _videoPlayer.DisplayTime > _loopA + 250) { _loopB = _videoPlayer.DisplayTime; _videoPlayer.Seek(_loopA.Value); LoopButton.Content = "A ↔ B"; }
                else { _loopA = _loopB = null; LoopButton.Content = "A-B"; }
                UpdateRangeButton();
                break;
            case "Subtitles" when p != null && !IsAudio:
                if (p.Native == null) { Notify("외부 자막은 F2에서 확장 미디어 구성 요소를 설치한 후 사용할 수 있습니다."); break; }
                var dialog = new OpenFileDialog { Filter = "자막|*.srt;*.ass;*.ssa;*.vtt", Title = "자막 파일 열기" };
                if (dialog.ShowDialog(this) == true && p == _videoPlayer.Session && MediaLibrary.LocalPath(dialog.FileName) is { } subtitle)
                {
                    string uri = new Uri(subtitle).AbsoluteUri;
                    bool added = p.Native.AddSlave(MediaSlaveType.Subtitle, uri, true);
                    if (added) _subtitleUri = uri;
                    Notify(added ? "자막을 추가했습니다." : "자막을 열지 못했습니다.");
                }
                break;
            case "Snapshot" when p != null && !IsAudio:
                var save = new SaveFileDialog { Filter = "PNG 이미지|*.png", FileName = $"MoaView-{DateTime.Now:yyyyMMdd-HHmmss}.png", Title = "현재 화면 저장" };
                if (save.ShowDialog(this) == true && p == _videoPlayer.Session)
                {
                    if (File.Exists(save.FileName)) { Notify("새 파일 이름을 선택해 주세요."); break; }
                    await _videoPlayer.SaveFrameAsync(save.FileName);
                    Notify("현재 화면을 저장했습니다.");
                }
                break;
            case "PageNext" or "PageBack" when _image?.Info is { Count: > 1, Animated: false } page:
                int to = Math.Clamp(_frameIndex + (command == "PageBack" ? -1 : 1), 0, page.Count - 1);
                if (to != _frameIndex)
                {
                    var seq = _request;
                    try
                    {
                        var frame = await ReadFrame(_reader, _stamp, to, 0, _loading.Token);
                        if (!_selection.IsCurrent(seq)) return;
                        _frameIndex = to;
                        _fullRequested = false;
                        _view = new Viewport();
                        Present(frame);
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { if (_selection.IsCurrent(seq)) Notify(ErrorReason(ex)); }
                }
                break;
        }
    }

    private void ConfigureTransport(int frames)
    {
        bool animation = frames > 1;
        StepBackButton.Visibility = StepForwardButton.Visibility = ShowIf(!IsAudio);
        SubtitlesButton.Visibility = SnapshotButton.Visibility = ShowIf(!IsAudio);
        SeekBackButton.Visibility = SeekForwardButton.Visibility = ShowIf(IsAudio);
        RepeatButton.Visibility = ShowIf(!animation || _image?.Info.AnimatedGif == true);
        SlowerButton.Visibility = FasterButton.Visibility = ShowIf(animation);
        SeekBar.IsSnapToTickEnabled = animation;
        SeekBar.IsMoveToPointEnabled = animation || IsAudio;
        SeekBar.Minimum = animation ? 1 : 0;
        SeekBar.Maximum = animation ? frames : 1000;
        SeekBar.SmallChange = animation ? 1 : 5;
        SeekBar.LargeChange = animation ? 1 : 50;
        SeekBar.ToolTip = animation ? "프레임 선택" : "재생 위치";
        RateButton.ToolTip = "재생 속도 변경 · 우클릭으로 배속 선택";
        var menu = new System.Windows.Controls.ContextMenu();
        foreach (float rate in animation ? AnimationRates : MovieRates)
        {
            var item = new System.Windows.Controls.MenuItem { Header = $"{rate:0.##}×", Tag = rate };
            item.Click += (_, _) => SetRate(rate);
            menu.Items.Add(item);
        }
        menu.Opened += (_, _) =>
        {
            foreach (System.Windows.Controls.MenuItem item in menu.Items) item.IsChecked = (float)item.Tag == _rate;
        };
        RateButton.ContextMenu = menu;
        UpdateRate();
    }

    private void SetRate(float rate)
    {
        if (!HasPlayback && _image?.Info.Animated != true || !(HasPlayback ? MovieRates : AnimationRates).Contains(rate)) return;
        if (_videoPlayer.Session is { } player && player.SetRate(rate) != 0)
        {
            Notify("속도를 바꿀 수 없는 파일입니다.");
            return;
        }
        _rate = rate;
        UpdateRate();
        if (_animationPlaying) StartAnimationClock();
    }

    private void UpdateRate()
    {
        RateButton.Content = $"{_rate:0.##}×";
        SlowerButton.IsEnabled = _rate > AnimationRates[0];
        FasterButton.IsEnabled = _rate < AnimationRates[^1];
    }

    private async Task SeekFrame(int target)
    {
        PauseAnimation();
        int version = _animationVersion;
        _pendingFrame = target;
        try
        {
            // Start an isolated step immediately. During a burst only the most
            // recent uncached target should run after the current decode.
            if (!_manualDecode.IsCompleted && _recentFrames.Get(target) == null)
            {
                await _manualDecode;
                if (version != _animationVersion || _closing) return;
            }
            int step = target - _frameIndex;
            var read = ReadAnimation(target, version);
            if (!read.IsCompleted) _manualDecode = read;
            await read;
            // Only anticipate another single step, never a wrap or an arbitrary seek.
            // Limit the extra raster to 8 MiB within the existing frame cache.
            int next = target + step;
            if (step is -1 or 1 && version == _animationVersion && !_closing && _manualDecode.IsCompleted &&
                _image?.Info is { AnimatedGif: true } info && next > 0 && next < info.Count &&
                (long)info.Width * info.Height <= 2 * 1024 * 1024 && _recentFrames.Get(next) == null)
                _manualDecode = WarmFrame(next, _request, _loading.Token);
        }
        finally { if (version == _animationVersion) _pendingFrame = null; }
    }

    private void StartAnimationClock()
    {
        if (!_animationPlaying || _image == null) return;
        if (Workspace != null) { _resumeAnimation = true; _animationPlaying = false; return; }
        _animationVersion++;
        _pendingFrame = null;
        _animateTimer.Stop();
        _clock.Restart();
        _frameDue = (long)(_image.Delay / _rate);
        _animateTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(10, _frameDue));
        _animateTimer.Start();
        UpdateFrameStatus();
    }

    private void PauseAnimation()
    {
        _animationVersion++;
        _animateTimer.Stop();
        _animationPlaying = false;
        UpdateFrameStatus();
    }

    private void UpdateFrameStatus()
    {
        if (_image is not { Info.Animated: true } image) return;
        PlayIcon.Data = _animationPlaying ? PauseGlyph : PlayGlyph;
        PositionText.Text = $"{_frameIndex + 1} / {image.Info.Count}";
        _syncPlayback = true;
        if (!SeekBar.IsMouseCaptureWithin) SeekBar.Value = _frameIndex + 1;
        _syncPlayback = false;
    }

    private async Task TickAnimation()
    {
        _animateTimer.Stop();
        if (!_animationPlaying || _image?.Info is not { Animated: true } info) return;
        if (WindowState == WindowState.Minimized) { _animateTimer.Interval = TimeSpan.FromMilliseconds(250); _animateTimer.Start(); return; }
        int next = (_frameIndex + 1) % info.Count;
        int limit = info.PlaybackLimit(_repeatCurrent);
        if (next == 0 && limit > 0 && ++_playedLoops >= limit) { PauseAnimation(); return; }
        var version = _animationVersion;
        await ReadAnimation(next, version);
        if (!_animationPlaying || _image == null || version != _animationVersion) return;
        _frameDue = Math.Max(_frameDue + (long)(_image.Delay / _rate), _clock.ElapsedMilliseconds + 5);
        _animateTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(5, _frameDue - _clock.ElapsedMilliseconds));
        _animateTimer.Start();
    }

    // Reuse only complete immutable canvases. This also bounds tiny frames to 96 entries.
    private void RememberFrame(int index, Shown frame)
    {
        if (frame.Bitmap.PixelWidth != frame.Info.Width || frame.Bitmap.PixelHeight != frame.Info.Height) return;
        _recentFrames.Put(index, frame, Math.Max(512L * 1024, (long)frame.Info.Width * frame.Info.Height * 4));
    }

    // Warm one adjacent GIF frame on the same serialized worker. A seek,
    // navigation or close must never let this speculative result set the image.
    private async Task WarmFrame(int index, long sequence, CancellationToken token)
    {
        try
        {
            var frame = await ReadFrame(_reader, _stamp, index, 0, token);
            if (_selection.IsCurrent(sequence) && !token.IsCancellationRequested) RememberFrame(index, frame);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException or
            TimeoutException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or
            NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            // A speculative read must not change playback or display an error.
        }
    }

    private async Task ReadAnimation(int index, int version)
    {
        long seq = _request;
        try
        {
            var cached = _recentFrames.Get(index);
            var frame = cached ?? await ReadFrame(_reader, _stamp, index, 0, _loading.Token);
            if (!_selection.IsCurrent(seq) || version != _animationVersion) return;
            if (cached == null) RememberFrame(index, frame);
            SetPhotoSource(frame);
            _frameIndex = index;
            UpdateFrameStatus();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_selection.IsCurrent(seq) || version != _animationVersion) return;
            PauseAnimation();
            Notify(ErrorReason(ex));
        }
    }

    private void SetSlideshow(bool start)
    {
        _slideOrder = null;
        _slides = start && SlideCount > 1;
        UpdateRepeatButton();
        if (_slides)
        {
            _loopA = _loopB = null;
            LoopButton.Content = "A-B";
        }
        SlideButton.Content = _slides ? "슬라이드쇼 중지" : "슬라이드쇼 시작";
        SlideTool.Foreground = BrushOf(_slides ? "Accent" : "Light");
        if (_slides && !_settings.PicturesOnly && !_videoPlayer.HasEnded)
            _videoPlayer.Resume();
        if (start && _slides) TogglePanel("HidePanel");
        if (start && !_slides) Notify("슬라이드쇼에 표시할 파일이 두 개 이상 필요합니다.");
        UpdateNavigation();
        ScheduleSlide();
    }
    private void ScheduleSlide()
    {
        _slideTimer.Stop();
        if (!_slides || _closing || (HasPlayback && _settings.WaitForVideoEnd)) return;
        _slideTimer.Interval = TimeSpan.FromSeconds(_settings.Interval);
        _scheduledUntil = Environment.TickCount64 + _settings.Interval * 1000L;
        _slideTimer.Start();
    }
    private async Task AdvanceSlide()
    {
        if (!_slides) return;
        int target = NextTarget(1);
        if (target < 0 && HasPlayback && _settings.PicturesOnly && _pictures.Length > 0)
            target = _pictures[0];
        if (target < 0 || target == _index) { SetSlideshow(false); return; }
        await GoTo(target);
    }
}
