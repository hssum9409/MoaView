using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

internal partial class MediaPane : UserControl, IAsyncDisposable
{
    private readonly SplitView _owner;
    private ViewerSettings Settings => _owner.Preferences;
    private readonly DecoderClient _reader = new();
    private readonly DispatcherTimer _animation = new();
    private readonly DispatcherTimer _transport = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _detail = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private CancellationTokenSource _load = new();
    private string[] _files = [];
    private int _at = -1, _frame, _played;
    private int _frameRequest, _pendingFrame = -1;
    private FileStamp _stamp;
    private MainWindow.Shown? _photo;
    private Point? _drag;
    private bool _detailBusy;
    private bool _closed, _busy, _animating, _retry, _repeat, _seeking;
    private ShuffleOrder? _order;
    private bool _defaultMuted, _trackMuted, _audio;
    private int? _movieLevel, _trackLevel;
    internal VideoPlayback Video { get; }
    internal Viewport View { get; private set; } = new();
    internal string? Current => _at >= 0 && _at < _files.Length ? _files[_at] : null;
    internal bool HasPhoto => _photo != null;
    internal int Version { get; private set; }
    private bool _covered, _resumeVideo, _slides;
    internal bool Sliding => _slides && !_covered;
    internal bool Playing => Video.Session?.IsPlaying ?? _animating;
    internal bool WantsPlayback => _covered ? _resumeVideo && !Video.HasEnded : Video.Session?.WantsPlayback ?? _animating;
    internal bool CanPlay => Video.Session != null || _photo?.Info.Animated == true;
    internal OverlayBar Header { get; }
    internal OverlayBar Footer { get; }
    internal bool Pinned { get; private set; }
    internal bool Muted { get; private set; }
    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private Brush Color(bool enabled) => (Brush)FindResource(enabled ? "Accent" : "Light");

    internal MediaPane(SplitView owner, int number)
    {
        _owner = owner;
        InitializeComponent();
        Header = new OverlayBar(PaneHeader, true);
        Footer = new OverlayBar(PaneFooter, true);
        _defaultMuted = number > 1 || Settings.StartMuted;
        _trackMuted = number > 1 || Settings.TrackVolume == 0;
        Number.Content = EmptyLabel.Text = number.ToString();
        // LibVLC draws into a native child window. Forward clicks from its
        // transparent input layer as well as both floating toolbars.
        var film = new Border { Background = Brushes.Transparent };
        film.PreviewMouseDown += ActivatePane;
        foreach (var surface in new UIElement[] { this, film, PaneHeader, PaneFooter })
            surface.PreviewMouseRightButtonUp += (_, e) => _owner.PaneContext(this, e);
        Video = new VideoPlayback(() => Movie) { InputLayer = film };
        Video.Failed += Failed;
        Video.Finished += Finished;
        _transport.Tick += (_, _) => UpdateStatus();
        _animation.Tick += async (_, _) => await Animate();
        _detail.Tick += async (_, _) => await Detail();
        if (owner.Comparing) Folder.Visibility = Run.Visibility = Pin.Visibility = Visibility.Collapsed;
        SizeChanged += (_, _) => UpdateStatus();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        RenderPhoto();
    }

    internal void Cover(bool hidden)
    {
        if (hidden == _covered || _closed) return;
        _covered = hidden;
        Visibility = Show(!hidden);
        if (hidden)
        {
            HideTools();
            _transport.Stop();
            _detail.Stop();
            _animation.Stop();
            if (Video.Session is { } player)
            {
                _resumeVideo = player.WantsPlayback;
                Video.SetSound(true, Volume);
                player.SetPause(true);
            }
        }
        else
        {
            if (Video.Session is { } player)
            {
                Video.SetSound(Muted, Volume);
                if (_resumeVideo && !Video.HasEnded) Video.Resume();
                _transport.Start();
            }
            if (_animating) ScheduleAnimation();
            RenderPhoto();
        }
    }

    internal void HideTools()
    {
        EmptyLabel.Visibility = Visibility.Visible;
        EmptyPick.Visibility = Visibility.Collapsed;
        Header.Hide();
        Footer.Hide();
    }

    internal void ShowTools(double inset)
    {
        if (_covered || _closed || !IsVisible) { HideTools(); return; }
        EmptyLabel.Visibility = Visibility.Collapsed;
        EmptyPick.Visibility = Visibility.Visible;
        Header.Show(this, 6, top: true);
        Footer.Show(this, 6, bottomInset: inset);
    }

    internal void Highlight(bool active)
    {
        Edge.BorderBrush = (Brush)FindResource(active ? "Accent" : "Line");
        Number.Foreground = Color(active);
        Number.Background = active ? (Brush)FindResource("Pinned") : Brushes.Transparent;
    }

    private void ActivatePane(object sender, MouseButtonEventArgs e) => _owner.Activate(this);
    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string action }) return;
        e.Handled = true;
        _owner.Activate(this);
        await Command(action);
    }

    internal async Task Command(string action)
    {
        if (_closed) return;
        try
        {
            switch (action)
            {
                case "Folder":
                    var pick = new OpenFolderDialog { Title = $"{Number.Content}번 영역 · 폴더 선택" };
                    if (pick.ShowDialog(Window.GetWindow(this)) == true) await Open(pick.FolderName);
                    break;
                case "Open":
                    var open = new OpenFileDialog { Filter = _owner.Comparing ? "사진|" + MediaLibrary.AllPictures : MediaLibrary.Filter };
                    if (open.ShowDialog(Window.GetWindow(this)) == true) await Open(open.FileName);
                    break;
                case "Previous" or "Next": await Move(action == "Next" ? 1 : -1); break;
                case "First" when _files.Length > 0: await Select(0); break;
                case "Last" when _files.Length > 0: await Select(_files.Length - 1); break;
                case "PreviousFolder" or "NextFolder" when Current is string path:
                    var token = _load.Token;
                    bool album = _audio;
                    var next = await Task.Run(() => FolderCatalog.FindSibling(Path.GetDirectoryName(path)!,
                        action == "NextFolder" ? 1 : -1, Settings.LoopFolder, token, album), token);
                    if (next != null && !token.IsCancellationRequested) await Open(next, audioFolder: album);
                    break;
                case "Mute" when Video.Session != null:
                    if (Muted && Volume == 0)
                    {
                        AdjustVolume(_audio ? 30 : ViewerSettings.DefaultVolume);
                        break;
                    }
                    Muted = !Muted;
                    if (_audio) _trackMuted = Muted;
                    else _defaultMuted = Muted;
                    Video.SetSound(Muted, Volume);
                    UpdateStatus();
                    break;
                case "Back5" or "Forward5" when Video.Session != null:
                    Video.SeekBy(action == "Back5" ? -Settings.FineSeekSeconds : Settings.FineSeekSeconds);
                    break;
                case "Step" or "StepBack" when Video.Session != null && !_audio:
                    if (Sliding) await Slideshow(false);
                    await Video.StepAsync(action == "Step" ? 1 : -1);
                    UpdateStatus();
                    break;
                case "Step" or "StepBack" when _photo?.Info is { Animated: true } animation:
                    if (Sliding) await Slideshow(false);
                    int current = _pendingFrame < 0 ? _frame : _pendingFrame;
                    await ReadAnimation((current + (action == "Step" ? 1 : -1) + animation.Count) % animation.Count, true);
                    break;
                case "Play" when Video.Session is { } p:
                    if (Video.HasEnded) await Select(_at, new PlaybackPosition(Video.DisplayedFrame == null ? 0 : Video.DisplayTime, true, Muted));
                    else if (p.IsPlaying) p.SetPause(true);
                    else Video.Resume();
                    break;
                case "Repeat" when Video.Session != null:
                    bool repeat = Sliding || !_repeat;
                    if (Sliding) await Slideshow(false);
                    _repeat = repeat;
                    UpdateRepeat();
                    if (_repeat && Video.HasEnded) await Select(_at, new PlaybackPosition(0, true, Muted));
                    break;
                case "Repeat" when _photo?.Info.AnimatedGif == true:
                    _repeat = !_repeat;
                    UpdateRepeat();
                    if (_repeat && !_animating && _frame == _photo.Info.Count - 1) await Command("Play");
                    break;
                case "Play" when _photo?.Info.Animated == true:
                    _frameRequest++;
                    _pendingFrame = -1;
                    _animating = !_animating;
                    // Starting on the last frame should give a one-play GIF
                    // a full run before its next stop.
                    _played = _frame == _photo.Info.Count - 1 ? -1 : 0;
                    if (_animating) ScheduleAnimation(); else _animation.Stop();
                    UpdateStatus();
                    break;
                case "Pin" when !_owner.Comparing:
                    Pinned = !Pinned;
                    if (Pinned) await Slideshow(false);
                    Pin.Foreground = Color(Pinned);
                    Pin.Background = Pinned ? (Brush)FindResource("Pinned") : Brushes.Transparent;
                    break;
                case "PaneSlide" when !_owner.Comparing: await Slideshow(!Sliding); break;
                case "Fit" or "Width" or "Actual":
                    View.Fit(action == "Width" ? SizingMode.Width : action == "Actual" ? SizingMode.Actual : SizingMode.Fit);
                    Transform();
                    break;
                case "Larger" or "Smaller": Zoom(action == "Larger" ? 1.25 : .8, new()); break;
                case "Rotate": View.Rotate(); Transform(); break;
                case "FlipX" or "FlipY": View.Mirror(action == "FlipX"); Transform(); break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_closed) Status.Text = MainWindow.ErrorReason(ex); }
    }

    internal int Volume => _audio ? _trackLevel ?? (Settings.TrackVolume > 0 ? Settings.TrackVolume : 30) :
        _movieLevel ?? (Settings.Volume > 0 ? Settings.Volume : ViewerSettings.DefaultVolume);

    internal int AdjustVolume(int delta)
    {
        int volume = Math.Clamp(Volume + delta, 0, 100);
        Muted = volume == 0;
        if (_audio) { _trackLevel = volume; _trackMuted = Muted; }
        else { _movieLevel = volume; _defaultMuted = Muted; }
        Video.SetSound(Muted || _covered, volume);
        UpdateStatus();
        return volume;
    }
    private void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_seeking && !_closed && Video?.Session is { Length: > 0 } player)
            Video.Seek((long)(e.NewValue * player.Length / 1000));
    }
    private CancellationToken BeginLoad()
    {
        Version++;
        _frameRequest++;
        _pendingFrame = -1;
        _load.Cancel();
        _load.Dispose();
        _load = new();
        return _load.Token;
    }

    internal async Task OpenAlbum(string[] photos)
    {
        if (_closed || photos.Length == 0) return;
        await Slideshow(false);
        _files = photos;
        Video.Arrows.BeginFolder();
        await Select(0);
    }

    internal async Task OpenClipboard(System.Windows.Media.Imaging.BitmapSource bitmap)
    {
        if (_closed) return;
        var token = BeginLoad();
        await Slideshow(false);
        _animation.Stop();
        _detail.Stop();
        _transport.Stop();
        _animating = _busy = _repeat = false;
        TrackHost.Content = null;
        _audio = false;
        _at = -1;
        _files = [];
        VideoStrip.Visibility = Movie.Visibility = Play.Visibility = Sound.Visibility = Empty.Visibility =
            Message.Visibility = Visibility.Collapsed;
        Title.Text = "클립보드 이미지";
        Title.ToolTip = null;
        Photo.Width = bitmap.PixelWidth;
        Photo.Height = bitmap.PixelHeight;
        _photo = new(new PictureInfo("클립보드", bitmap.PixelWidth, bitmap.PixelHeight), bitmap, 0);
        Photo.Source = bitmap;
        View = new Viewport();
        RenderPhoto();
        await Video.StopAsync();
        if (!token.IsCancellationRequested) (Window.GetWindow(this) as MainWindow)?.ReleaseWebPhotos();
    }

    internal async Task Open(string input, PlaybackPosition? start = null, bool audioFolder = false)
    {
        if (_closed) return;
        if (MediaLibrary.LocalPath(input) is not { } path) { Status.Text = "로컬 파일만 지원합니다."; return; }
        bool directory = Directory.Exists(path);
        if (!directory && _owner.Comparing && MediaLibrary.Classify(path) != MediaKind.Picture)
        { Status.Text = "사진을 선택해 주세요."; return; }
        var token = BeginLoad();
        _busy = true;
        try
        {
            string root = directory ? path : Path.GetDirectoryName(path)!;
            bool audio = directory ? audioFolder : MediaLibrary.Classify(path) == MediaKind.Audio;
            var files = await Task.Run(() => FolderCatalog.Read([root], false, Settings.Sort, token, audio).Files, token);
            if (token.IsCancellationRequested) return;
            if (_owner.Comparing) files = files.Where(p => MediaLibrary.Classify(p) == MediaKind.Picture).ToArray();
            int index = directory ? 0 : Array.FindIndex(files, p => string.Equals(path, p, StringComparison.OrdinalIgnoreCase));
            if (index < 0 && File.Exists(path)) { files = [path, .. files]; index = 0; }
            if (files.Length == 0 || index < 0)
            {
                _busy = false;
                Title.Text = "열 수 있는 파일이 없습니다.";
                if (_animating) ScheduleAnimation();
                return;
            }
            _files = files;
            Video.Arrows.BeginFolder();
            _order = null;
            if (Sliding && Candidates().Length < 2) await Slideshow(false);
            await Select(index, start);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            _busy = false;
            Title.Text = MainWindow.ErrorReason(ex);
            if (_animating) ScheduleAnimation();
        }
    }

    private async Task Select(int index, PlaybackPosition? start = null)
    {
        if (_closed || (uint)index >= (uint)_files.Length) return;
        var token = BeginLoad();
        _at = index;
        (Window.GetWindow(this) as MainWindow)?.ReleaseWebPhotos();
        _busy = true;
        _animation.Stop();
        _detail.Stop();
        _transport.Stop();
        _retry = _animating = false;
        TrackHost.Content = null;
        _audio = false;
        bool replay = start?.Time == 0 && Current == _stamp.Path;
        if (!replay)
        {
            _repeat = false;
            Video.SelectForArrows(_files[index]);
        }
        UpdateRepeat();
        _frame = _played = 0;
        _detailBusy = false;
        _photo = null;
        View = new Viewport();
        _drag = null;
        Surface.ReleaseMouseCapture();
        Photo.Source = null;
        VideoStrip.Visibility = Movie.Visibility = Play.Visibility = Sound.Visibility = Empty.Visibility = Visibility.Collapsed;
        Message.Visibility = Visibility.Visible;
        Message.Text = "여는 중…";
        string path = _files[index];
        Title.Text = $"{Path.GetFileName(path)}  ·  {Path.GetFileName(Path.GetDirectoryName(path))}";
        Title.ToolTip = path;
        UpdateStatus();
        var stopping = Video.StopAsync();
        try
        {
            _stamp = FileStamp.Inspect(path);
            var probe = await MediaProbe.ReadAsync(_stamp, token);
            token.ThrowIfCancellationRequested();
            if (probe.Kind is MediaKind.Video or MediaKind.Audio && !_owner.Comparing)
            {
                await stopping;
                token.ThrowIfCancellationRequested();
                _audio = probe.Kind == MediaKind.Audio;
                Muted = start?.Muted ?? (_audio ? _trackMuted : _defaultMuted);
                if (_audio) TrackHost.Content = new TrackView(_reader, _stamp, probe.Format, token);
                if (!replay) _repeat = !_audio && Settings.RepeatVideos;
                UpdateRepeat();
                Seek.Visibility = Visibility.Visible;
                Message.Visibility = Visibility.Collapsed;
                Movie.Visibility = Show(!_audio);
                VideoStrip.Visibility = Play.Visibility = Sound.Visibility = Visibility.Visible;
                await StartVideo(path, start);
                token.ThrowIfCancellationRequested();
                if (!_covered) _transport.Start();
            }
            else
            {
                if (probe.Kind != MediaKind.Picture) throw new InvalidDataException("이 파일을 표시할 수 없습니다.");
                int edge = Math.Clamp((int)Math.Ceiling(Math.Max(Surface.ActualWidth, Surface.ActualHeight) *
                    VisualTreeHelper.GetDpi(Surface).DpiScaleX), 1024, 4096);
                var photo = await MainWindow.ReadFrame(_reader, _stamp, 0, edge, token, false);
                token.ThrowIfCancellationRequested();
                Message.Visibility = Visibility.Collapsed;
                _photo = photo;
                Photo.Width = photo.Info.Width;
                Photo.Height = photo.Info.Height;
                Photo.Source = photo.Bitmap;
                RenderPhoto();
                if (_owner.Linked && _owner.Active != this && _owner.Active.HasPhoto) Match(_owner.Active.View);
                if (photo.Info.Animated)
                {
                    Play.Visibility = Visibility.Visible;
                    if (photo.Info.AnimatedGif)
                    {
                        _repeat = Settings.RepeatGifs;
                        UpdateRepeat();
                        VideoStrip.Visibility = Visibility.Visible;
                        Seek.Visibility = Visibility.Collapsed;
                    }
                    _animating = true;
                    ScheduleAnimation();
                }
            }
            UpdateStatus();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) Error(MainWindow.ErrorReason(ex)); }
        finally { if (!token.IsCancellationRequested) _busy = false; }
    }

    private Task StartVideo(string path, PlaybackPosition? start) =>
        Video.StartAsync(path, () =>
        {
            bool play = _slides || (start?.Playing ?? Settings.AutoPlay);
            if (_covered) _resumeVideo = play;
            return (play && !_covered, Muted || _covered, Volume);
        },
            Settings.Hardware && !_retry, 1, null, start?.Time ?? 0, audioOnly: _audio);

    private async void Failed()
    {
        if (_closed || Current == null) return;
        var token = _load.Token;
        if (Video.HardwareRequested && !_retry)
        {
            _retry = true;
            try
            {
                await Video.StopAsync();
                if (!token.IsCancellationRequested) await StartVideo(Current!, null);
                return;
            }
            catch (Exception) { if (token.IsCancellationRequested) return; }
        }
        Error(_audio ? "이 음악을 재생할 수 없습니다." : "이 영상을 재생할 수 없습니다.");
    }
    private void Error(string reason)
    {
        _transport.Stop();
        _animation.Stop();
        _ = Video.StopAsync();
        TrackHost.Content = null;
        VideoStrip.Visibility = Movie.Visibility = Play.Visibility = Sound.Visibility = Visibility.Collapsed;
        Message.Text = reason;
        Message.Visibility = Visibility.Visible;
    }

    private async void Finished()
    {
        _transport.Stop();
        Play.Content = "▶";
        if (!_closed && Sliding) await Move(1);
        else if (!_closed && !_covered && _repeat)
        {
            if ((!Video.HasVideoOutput && !Video.HasAudioOutput) || Video.Session is not { Length: > 0 })
            { Error("이 파일을 재생할 수 없습니다."); return; }
            await Select(_at, new PlaybackPosition(0, true, Muted));
        }
        else if (!_closed && !_covered && _audio && Video.HasAudioOutput) await Move(1);
    }

    private void UpdateRepeat()
    {
        bool enabled = _repeat && (!Sliding || _photo?.Info.AnimatedGif == true);
        Repeat.Foreground = Color(enabled);
        System.Windows.Automation.AutomationProperties.SetItemStatus(Repeat, enabled ? "반복 켜짐" : "반복 꺼짐");
    }

    private void UpdateStatus()
    {
        if (Status == null) return;
        string count = _at < 0 ? "" : $"{_at + 1} / {_files.Length}";
        string detail = _photo == null ? "" : $"{View.Scale:P0}";
        if (_photo is { Info.Raw: not RawRendering.None })
            detail = _detailBusy ? "RAW 현상 중…" : _photo.Info.DisplayFormat;
        if (_photo?.Info.Animated == true && !_animating) detail = $"{_frame + 1} / {_photo.Info.Count}";
        if (Video.Session is { } player)
        {
            if (!_audio && !_covered && Video.HasVideoOutput && Video.Arrows.Browsing &&
                Window.GetWindow(this) is MainWindow host) host.ObserveVideo(Video, this);
            detail = MainWindow.TimeLabel(Video.DisplayTime);
            if (Video.DisplayedFrame != null) detail += $".{Video.DisplayTime % 1000:000}";
            if (!Seek.IsMouseCaptureWithin)
            {
                _seeking = true;
                Seek.Value = player.Length > 0 ? Video.DisplayTime * 1000d / player.Length : 0;
                _seeking = false;
            }
            Play.Content = player.IsPlaying ? "Ⅱ" : "▶";
            Sound.Foreground = Color(!Muted);
            SoundGlyph.Data = Muted ? MainWindow.SoundOff : MainWindow.SoundOn;
        }
        else Play.Content = _animating ? "Ⅱ" : "▶";
        Status.Text = ActualWidth < 326 || detail.Length == 0 ? count : $"{count}    {detail}";
        Status.ToolTip = $"{count}  {detail}";
    }

    private int[] Candidates() => Enumerable.Range(0, _files.Length).Where(i => !Settings.PicturesOnly ||
        MediaLibrary.Classify(_files[i]) == MediaKind.Picture).ToArray();

    internal void ResetOrder() => _order = null;
    internal async Task Slideshow(bool start)
    {
        _slides = start && !Pinned && Candidates().Length > 1;
        _order = null;
        Run.Foreground = Color(Sliding);
        Run.Background = Sliding ? (Brush)FindResource("Pinned") : Brushes.Transparent;
        _owner.UpdateControls();
        UpdateRepeat();
        if (!Sliding) return;
        if (Video.Session != null)
        {
            if (Settings.PicturesOnly || Video.HasEnded) await Move(1);
            else Video.Resume();
        }
    }

    internal Task Tick() => !Sliding || _busy || _closed || (Settings.WaitForVideoEnd && Video.Session != null && !Video.HasEnded)
        ? Task.CompletedTask : Move(1);

    private async Task Move(int step)
    {
        if (_files.Length < 2 || _closed) return;
        int next = -1;
        if (Sliding && _owner.RandomSlides)
        {
            _order ??= new ShuffleOrder(Candidates(), _at);
            next = _order.Move(step, Settings.LoopFolder);
        }
        else
        {
            for (int n = 1; n < _files.Length; n++)
            {
                int index = _at + step * n;
                if (!Settings.LoopFolder && (uint)index >= _files.Length) break;
                index = (index + _files.Length) % _files.Length;
                if (Sliding && Settings.PicturesOnly && MediaLibrary.Classify(_files[index]) != MediaKind.Picture) continue;
                next = index;
                break;
            }
        }
        if (next >= 0) await Select(next);
        else if (Sliding) await Slideshow(false);
    }

    private void ScheduleAnimation()
    {
        if (!_animating || _closed || _covered || _photo == null) return;
        _animation.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_photo.Delay, 15, 60000));
        _animation.Start();
    }
    private async Task Animate()
    {
        _animation.Stop();
        if (!_animating || _photo == null || _closed || _covered) return;
        int next = (_frame + 1) % _photo.Info.Count;
        int limit = _photo.Info.PlaybackLimit(_repeat);
        if (next == 0 && limit > 0 && ++_played >= limit)
        { _animating = false; UpdateStatus(); return; }
        await ReadAnimation(next, false);
    }

    private async Task ReadAnimation(int next, bool manual)
    {
        int version = ++_frameRequest;
        var token = _load.Token;
        if (manual)
        {
            _animation.Stop();
            _animating = false;
            _pendingFrame = next;
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (version != _frameRequest || token.IsCancellationRequested) return;
        }
        try
        {
            var photo = await MainWindow.ReadFrame(_reader, _stamp, next, 0, token, false);
            if (token.IsCancellationRequested || version != _frameRequest) return;
            _frame = next;
            _photo = photo;
            Photo.Source = photo.Bitmap;
            if (manual) UpdateStatus();
            else ScheduleAnimation();
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested || version != _frameRequest) return;
            _animating = false;
            UpdateStatus();
            if (manual) Status.Text = MainWindow.ErrorReason(ex);
        }
        finally { if (version == _frameRequest) _pendingFrame = -1; }
    }

    private void OnResize(object sender, SizeChangedEventArgs e) => RenderPhoto();
    private void RenderPhoto()
    {
        if (_covered || _closed || _photo is not { } photo || Surface.ActualWidth <= 0 || Surface.ActualHeight <= 0) return;
        int w = photo.Info.Width, h = photo.Info.Height;
        var dpi = VisualTreeHelper.GetDpi(Surface).DpiScaleX;
        View.Resize(w, h, Surface.ActualWidth, Surface.ActualHeight, dpi);
        var transform = Matrix.Identity;
        transform.Translate(-w / 2.0, -h / 2.0);
        transform.Rotate(90 * View.QuarterTurns);
        transform.Scale(View.LogicalScale * View.FlipX, View.LogicalScale * View.FlipY);
        transform.Translate(Surface.ActualWidth / 2 + View.X, Surface.ActualHeight / 2 + View.Y);
        Photo.RenderTransform = new MatrixTransform(transform);
        RenderOptions.SetBitmapScalingMode(Photo, View.Scale >= 4 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        Surface.Cursor = View.CanPan ? Cursors.Hand : Cursors.Arrow;
        if (!_detailBusy && photo.NeedsDetail(View))
        { _detail.Stop(); _detail.Start(); }
        UpdateStatus();
    }

    private async Task Detail()
    {
        _detail.Stop();
        var token = _load.Token;
        var preview = _photo;
        if (preview == null || _detailBusy || !preview.NeedsDetail(View)) return;
        _detailBusy = true;
        UpdateStatus();
        try
        {
            var full = await MainWindow.ReadFrame(_reader, _stamp, 0, 0, token, false);
            if (token.IsCancellationRequested || _photo != preview) return;
            _photo = full;
            Photo.Width = full.Info.Width;
            Photo.Height = full.Info.Height;
            Photo.Source = full.Bitmap;
            RenderPhoto();
        }
        catch (Exception) { if (!token.IsCancellationRequested) Status.Text = "미리보기 유지"; }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                _detailBusy = false;
                if (_photo != preview) UpdateStatus();
            }
        }
    }

    private void Transform() { RenderPhoto(); _owner.Sync(this); }
    internal void Match(Viewport view) { View.Synchronize(view); RenderPhoto(); }
    internal void Zoom(double amount, Point relative) { View.Zoom(amount, relative.X, relative.Y); Transform(); }
    internal void Pan(double x, double y) { View.Pan(x, y); Transform(); }
    private async void Wheel(object sender, MouseWheelEventArgs e)
    {
        _owner.Activate(this);
        e.Handled = true;
        if (!HasPhoto || (Settings.WheelNavigates ^ Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
            await Move(e.Delta > 0 ? -1 : 1);
        else
        {
            var p = e.GetPosition(Surface);
            Zoom(Math.Pow(1.2, e.Delta / 120d), new Point(p.X - Surface.ActualWidth / 2, p.Y - Surface.ActualHeight / 2));
        }
    }
    private void PanStart(object sender, MouseButtonEventArgs e)
    {
        if (!HasPhoto) return;
        if (e.ClickCount == 2) { View.Fit(View.Mode == SizingMode.Actual ? SizingMode.Fit : SizingMode.Actual); Transform(); }
        else if (View.CanPan) { _drag = e.GetPosition(Surface); Surface.CaptureMouse(); }
    }
    private void PanMove(object sender, MouseEventArgs e)
    {
        if (_drag is not { } prior || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(Surface);
        _drag = p;
        Pan(p.X - prior.X, p.Y - prior.Y);
    }
    private void PanEnd(object sender, MouseButtonEventArgs e) { _drag = null; Surface.ReleaseMouseCapture(); }

    public async ValueTask DisposeAsync()
    {
        if (_closed) return;
        _closed = true;
        HideTools();
        _load.Cancel();
        _animation.Stop();
        _detail.Stop();
        _transport.Stop();
        _reader.Dispose();
        await Video.DisposeAsync();
        _load.Dispose();
        Photo.Source = null;
        _photo = null;
    }
}
