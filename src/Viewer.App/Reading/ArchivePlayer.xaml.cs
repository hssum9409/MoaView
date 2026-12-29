using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

internal partial class ArchivePlayer : UserControl, IWorkspace
{
    private readonly ArchiveContents _contents;
    private readonly FileStamp _archive;
    private readonly ArchiveMember? _preferredSubtitle;
    private readonly ViewerSettings _settings;
    private readonly Grid _nativeOverlay = new() { Background = Brushes.Transparent };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ArchiveMember[] _tracks;
    private CancellationTokenSource _load = new();
    private ArchivePlayback? _staged;
    private bool _closed, _silent, _repeat, _captions = true, _sync, _error, _preparing;
    private int _volume;
    private float _rate = 1f;
    private long _lastMotion = Environment.TickCount64;
    internal VideoPlayback Video { get; }
    internal int Index { get; private set; } = -1;
    internal string? StagedPath => _staged?.Filename;
    private static readonly Geometry Play = Geometry.Parse("M2 1L18 10L2 19Z");
    private static readonly Geometry Pause = Geometry.Parse("M3 1H7V19H3Z M13 1H17V19H13Z");

    public ArchivePlayer(FileStamp archive, ArchiveContents contents, ViewerSettings settings, VideoPlayback main, ArchiveMember? subtitle)
    {
        InitializeComponent();
        ControllerFocus.Attach(Layer, this);
        _archive = archive;
        _preferredSubtitle = subtitle;
        _contents = contents;
        _tracks = contents.Tracks;
        _settings = settings;
        _silent = settings.StartMuted;
        _volume = settings.Volume;
        _repeat = settings.RepeatVideos;
        Video = new VideoPlayback(() => Movie) { InputLayer = _nativeOverlay };
        main.ConfigureSibling(Video);
        Video.Failed += Failed;
        Video.Finished += Finished;
        _clock.Tick += (_, _) => Tick();
        _sync = true;
        Volume.Value = _volume;
        _sync = false;
        SizeChanged += (_, _) => Caption.FontSize = Math.Clamp(ActualWidth / 39, 17, 40);
    }

    private void MoveLayer(Grid target)
    {
        if (Layer.Parent == target) return;
        if (Layer.Parent is Panel parent) parent.Children.Remove(Layer);
        target.Children.Add(Layer);
    }

    internal async Task Open(int index, bool restart = false, bool software = false, bool? play = null)
    {
        if (_closed || (uint)index >= _tracks.Length) return;
        _load.Cancel();
        _load.Dispose();
        _load = new();
        var token = _load.Token;
        var item = _tracks[index];
        bool reuse = restart && index == Index;
        Index = index;
        _clock.Stop();
        _preparing = true;
        try
        {
            await _gate.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                _error = false;
                await Video.StopAsync();
                token.ThrowIfCancellationRequested();
                MoveLayer(Root);
                Movie.Visibility = Visibility.Collapsed;
                Title.Text = Path.GetFileName(item.Name);
                Title.ToolTip = item.Name;
                Info.Text = $"{index + 1} / {_tracks.Length}   ·   {item.Length / 1048576d:N1} MiB";
                Caption.Text = "";
                SubtitleBox.Visibility = MusicIcon.Visibility = Visibility.Collapsed;
                Prev.IsEnabled = index > 0;
                Next.IsEnabled = index + 1 < _tracks.Length;
                ShowTransport();
                Message.Text = "재생할 파일을 준비하는 중…";
                if (!reuse || _staged == null)
                {
                    if (_staged != null) await _staged.DisposeAsync();
                    _staged = null;
                    _staged = await ArchivePlayback.PrepareAsync(_archive, item, _contents.SubtitleFor(item, _preferredSubtitle), token);
                }
                token.ThrowIfCancellationRequested();
                CC.IsEnabled = _staged.Subtitles is { Count: > 0 };
                CC.ToolTip = CC.IsEnabled ? "자막 표시 / 숨기기 (Ctrl+L)" :
                    _staged.SubtitleError ? "자막을 해석할 수 없습니다." : "같은 폴더에 같은 이름의 SRT 또는 VTT가 없습니다.";
                bool audio = item.Kind == ArchiveKind.Audio;
                bool windows = PlaybackComponents.PublicBuild && await Task.Run(() => PlaybackComponents.Windows, token);
                token.ThrowIfCancellationRequested();
                if (!audio && !windows) MoveLayer(_nativeOverlay);
                MusicIcon.Visibility = audio ? Visibility.Visible : Visibility.Collapsed;
                Message.Text = audio ? Path.GetFileNameWithoutExtension(item.Name) : "";
                await Video.StartAsync(_staged.Filename, () => (play ?? (restart || _settings.AutoPlay), _silent, _volume),
                    !software && _settings.Hardware, _rate, null, audioOnly: audio);
                token.ThrowIfCancellationRequested();
                _preparing = false;
                ShowTransport();
                Tick();
                _clock.Start();
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested) Error(ex is InvalidDataException ? ex.Message : "압축된 파일을 재생할 수 없습니다. 남은 디스크 공간과 형식을 확인해 주세요.");
        }
    }

    private async void Failed()
    {
        if (_closed) return;
        if (Video.HardwareRequested)
            await Open(Index, restart: true, software: true, play: Video.Session?.WantsPlayback ?? _settings.AutoPlay);
        else Error("이 영상을 재생할 수 없습니다. 파일 형식과 미디어 확장 설치 여부를 확인해 주세요.");
    }

    private void Error(string message)
    {
        _clock.Stop();
        MoveLayer(Root);
        Movie.Visibility = SubtitleBox.Visibility = MusicIcon.Visibility = Visibility.Collapsed;
        Caption.Text = "";
        CC.IsEnabled = false;
        _preparing = false;
        _error = true;
        Message.Text = message;
        ShowTransport();
    }

    private async void Finished()
    {
        if (_closed || _preparing || _error) return;
        if (_repeat) await Open(Index, restart: true);
        else if (Index + 1 < _tracks.Length) await Open(Index + 1);
        else ShowTransport();
    }

    private static string Duration(long ms)
    {
        long seconds = Math.Max(0, ms / 1000);
        return seconds < 3600 ? $"{seconds / 60}:{seconds % 60:00}" : $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}";
    }

    private void Tick()
    {
        if (_closed || _preparing || _error || Video.Session is not { } session) return;
        long position = Video.DisplayTime, length = session.Length;
        _sync = true;
        Seek.Maximum = Math.Max(1, length);
        if (!Seek.IsMouseCaptureWithin) Seek.Value = position;
        _sync = false;
        Time.Text = $"{Duration(position)} / {Duration(length)}";
        Playing.Data = session.WantsPlayback && !Video.HasEnded ? Pause : Play;
        Speaker.Data = _silent ? MainWindow.SoundOff : MainWindow.SoundOn;
        Repeat.Background = _repeat ? (Brush)FindResource("Pinned") : Brushes.Transparent;
        CC.Background = CC.IsEnabled && _captions ? (Brush)FindResource("Pinned") : Brushes.Transparent;
        Speed.Content = $"{_rate:0.##}×";
        if (Environment.TickCount64 - _lastMotion > 2100 && session.WantsPlayback &&
            !Transport.IsMouseOver && !Heading.IsMouseOver && !Transport.IsMouseCaptureWithin)
            Transport.Visibility = Heading.Visibility = Visibility.Collapsed;
        var text = _captions && CC.IsEnabled ? _staged?.Subtitles?.TextAt(position) : null;
        Caption.Text = text ?? "";
        SubtitleBox.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        SubtitleBox.Margin = new Thickness(32, 0, 32, Transport.IsVisible ? 89 : 20);
        if (_tracks[Index].Kind == ArchiveKind.Video && session.Size() is { Width: > 0, Height: > 0 } size)
            Info.Text = $"{Index + 1} / {_tracks.Length}   ·   {size.Width} × {size.Height}   ·   {_tracks[Index].Length / 1048576d:N1} MiB";
    }

    private void ShowTransport()
    {
        _lastMotion = Environment.TickCount64;
        Transport.Visibility = Heading.Visibility = Visibility.Visible;
    }

    private void Moved(object sender, MouseEventArgs e) => ShowTransport();
    private async void Press(object sender, MouseButtonEventArgs e)
    {
        if (Transport.IsMouseOver || Heading.IsMouseOver) return;
        e.Handled = true;
        await Command("Play");
    }

    internal int AdjustVolume(int delta)
    {
        Volume.Value = Math.Clamp(_volume + delta, 0, 100);
        if (_silent && _volume > 0)
        {
            _silent = false;
            Video.SetSound(false, _volume);
        }
        ShowTransport();
        return _volume;
    }

    private void Level(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_sync || _closed || Video == null) return;
        _volume = (int)Math.Round(e.NewValue);
        _silent = _volume == 0;
        Video.SetSound(_silent, _volume);
        ShowTransport();
    }

    private void Seeked(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_sync || _closed || _preparing || Video?.Session == null) return;
        Video.Seek((long)e.NewValue);
        ShowTransport();
    }

    private async void Clicked(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string action }) return;
        e.Handled = true;
        await Command(action);
    }

    public async Task Command(string action)
    {
        if (_closed) return;
        ShowTransport();
        if (action is "Back" or "Full" && Window.GetWindow(this) is MainWindow window)
        {
            await window.Execute(action == "Back" ? "ExitWorkspace" : "Full");
            return;
        }
        if (action is "Previous" or "Next" or "PageNext" or "PageBack" or "First" or "Last")
        {
            await Open(action switch { "First" => 0, "Last" => _tracks.Length - 1,
                "Previous" or "PageBack" => Index - 1, _ => Index + 1 });
            return;
        }
        if (_error)
        {
            if (action == "Play") await Open(Index);
            return;
        }
        if (_preparing || Video.Session is not { } player) return;
        switch (action)
        {
            case "Play":
                if (Video.HasEnded) await Open(Index, restart: true);
                else if (player.WantsPlayback) player.SetPause(true);
                else Video.Resume();
                break;
            case "Mute": _silent = !_silent; Video.SetSound(_silent, _volume); break;
            case "Repeat": _repeat = !_repeat; break;
            case "Subtitles": _captions = !_captions; break;
            case "Rate" or "Faster" or "Slower":
                _rate = action == "Rate" && _rate >= 2f ? .5f : Math.Clamp(_rate + (action == "Slower" ? -.25f : .25f), .5f, 2f);
                player.SetRate(_rate);
                break;
            case "Back5" or "Forward5": Video.SeekBy(action == "Back5" ? -_settings.FineSeekSeconds : _settings.FineSeekSeconds); break;
            case "Step" or "StepBack" when _tracks[Index].Kind == ArchiveKind.Video:
                try { await Video.StepAsync(action == "Step" ? 1 : -1); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { if (!_closed) Info.Text = "이 파일은 프레임 이동을 지원하지 않습니다."; }
                break;
        }
        Tick();
    }

    public async ValueTask DisposeAsync()
    {
        if (_closed) return;
        _closed = true;
        _clock.Stop();
        _load.Cancel();
        await _gate.WaitAsync();
        try
        {
            await Video.DisposeAsync();
            if (_staged != null) await _staged.DisposeAsync();
        }
        finally { _load.Dispose(); _gate.Release(); }
    }
}
