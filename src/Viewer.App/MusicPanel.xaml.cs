using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

internal partial class MusicPanel : UserControl, IAsyncDisposable
{
    private readonly MainWindow _host;
    private readonly ViewerSettings _settings;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Action _save;
    private bool _updating = true, _closed, _muted, _pausedForTrack;
    private int _version;
    internal VideoPlayback Audio { get; }
    internal MusicQueue Queue { get; } = new();
    internal bool Muted => _muted || _settings.MusicVolume == 0;

    internal MusicPanel(MainWindow host, ViewerSettings settings, Action save)
    {
        _host = host;
        _settings = settings;
        _save = save;
        Audio = new VideoPlayback(() => host.Root);
        host.Playback.ConfigureSibling(Audio);
        InitializeComponent();
        ControllerFocus.Attach(this, host);
        Volume.Value = settings.MusicVolume;
        Queue.Mode = settings.MusicMode;
        _clock.Tick += (_, _) => UpdatePlayer();
        Audio.Finished += async () =>
        {
            if (_closed || _pausedForTrack) return;
            int next = Queue.Next(1, true);
            if (next < 0) await Stop("목록 재생이 끝났습니다.");
            else await Start(next);
        };
        Audio.Failed += async () => await Stop("재생할 수 없는 음악입니다.");
        _updating = false;
        UpdatePlayer();
    }

    internal async Task AddFiles(IEnumerable<string> paths)
    {
        if (_closed) return;
        int before = Queue.Tracks.Count;
        Queue.Add(paths.Select(MediaLibrary.LocalPath).OfType<string>().Where(File.Exists));
        if (Queue.Tracks.Count == before)
        {
            Status.Text = "새로 추가할 음원이 없습니다.";
            return;
        }
        ListSongs();
        if (Audio.Session == null) await Start(before);
        else Status.Text = $"{Queue.Tracks.Count - before}곡을 추가했습니다.";
    }

    internal void PauseForTrack()
    {
        // The initial track may still be opening. Its ready callback must not
        // start the playlist over the newly opened foreground song.
        _pausedForTrack = true;
        if (Audio.Session is { WantsPlayback: true } player) player.SetPause(true);
        UpdatePlayer();
    }

    private void ListSongs()
    {
        Tracks.ItemsSource = Queue.Tracks.Select(p => Path.GetFileName(p)).ToArray();
        Tracks.SelectedIndex = Queue.Index;
        UpdatePlayer();
    }

    private async Task Start(int index)
    {
        if (_closed || (uint)index >= (uint)Queue.Tracks.Count) return;
        _pausedForTrack = false;
        int version = ++_version;
        _clock.Stop();
        Queue.Index = index;
        string file = Queue.Tracks[index];
        Tracks.SelectedIndex = index;
        Tracks.ScrollIntoView(Tracks.SelectedItem);
        Status.Text = "음악 여는 중…";
        UpdatePlayer();
        try
        {
            await Audio.StopAsync();
            if (version != _version || _closed) return;
            if (!File.Exists(file)) { await Stop("음악 파일을 찾을 수 없습니다."); return; }
            await Audio.StartAsync(file, () => (!_pausedForTrack, Muted, _settings.MusicVolume), false, 1, null, audioOnly: true);
            if (version != _version || _closed) return;
            Status.Text = "영상 소리와 따로 재생됩니다.";
            _clock.Start();
            UpdatePlayer();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (version == _version && !_closed) await Stop("음악을 열 수 없습니다.");
        }
    }

    private async Task Stop(string reason)
    {
        int version = ++_version;
        _clock.Stop();
        await Audio.StopAsync();
        if (_closed || version != _version) return;
        Status.Text = reason;
        UpdatePlayer();
    }

    private void SetVolume()
    {
        Audio.SetSound(Muted, _settings.MusicVolume);
        UpdatePlayer();
        _save();
    }

    private void ChangeVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || _closed) return;
        _settings.MusicVolume = (int)Math.Round(e.NewValue);
        _muted = false;
        SetVolume();
    }

    private void Seek(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating && !_closed && Audio.Session is { Length: > 0 } player)
            player.Time = Math.Min(player.Length - 1, (long)(player.Length * e.NewValue / 1000));
    }

    private void UpdatePlayer()
    {
        if (_closed) return;
        _updating = true;
        var player = Audio.Session;
        long length = Math.Max(0, player?.Length ?? 0), time = Math.Max(0, player?.Time ?? 0);
        Position.IsEnabled = length > 0;
        if (!Position.IsMouseCaptureWithin) Position.Value = length == 0 ? 0 : time * 1000d / length;
        Times.Text = MainWindow.TimeLabel(time) + " / " + MainWindow.TimeLabel(length);
        Mode.Content = Queue.Mode switch { MusicRepeat.One => "한 곡 반복", MusicRepeat.Off => "반복 끔", _ => "전체 반복" };
        Play.Content = player?.IsPlaying == true ? "Ⅱ" : "▶";
        Speaker.Data = Muted ? MainWindow.SoundOff : MainWindow.SoundOn;
        Level.Text = Muted ? "꺼짐" : $"{_settings.MusicVolume}%";
        CurrentName.Text = Queue.Current is string file ? Path.GetFileName(file) : "음악을 선택하세요";
        CurrentName.ToolTip = Queue.Current;
        Empty.Visibility = Queue.Tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Counter.Text = Queue.Current == null ? "" : $"{Queue.Index + 1} / {Queue.Tracks.Count}";
        _host.MusicButton.Foreground = (System.Windows.Media.Brush)FindResource(player?.IsPlaying == true ? "Accent" : "Light");
        _host.MusicButton.ToolTip = player == null ? "배경음악 (Ctrl+M)" : $"배경음악 · {CurrentName.Text} (Ctrl+M)";
        _updating = false;
    }

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string action }) return;
        e.Handled = true;
        await Command(action);
    }

    private async void ChooseTrack(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject item && ItemsControl.ContainerFromElement(Tracks, item) is ListBoxItem)
            await Start(Tracks.SelectedIndex);
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.Control)
        { e.Handled = true; _host.ShowMusic(false); }
        else if (e.Key == Key.Enter && Tracks.IsKeyboardFocusWithin)
        { e.Handled = true; await Start(Tracks.SelectedIndex); }
        else if (e.Key == Key.M && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        { e.Handled = true; await Command("Play"); }
    }

    private async void DropTracks(object sender, DragEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] items) await AddFiles(items);
        }
        catch (System.Runtime.InteropServices.COMException) { Status.Text = "파일을 읽을 수 없습니다."; }
    }

    internal async Task Command(string action)
    {
        if (_closed) return;
        switch (action)
        {
            case "Dismiss": _host.ShowMusic(false); break;
            case "Add":
                var dialog = new OpenFileDialog { Title = "배경음악 추가", Multiselect = true, Filter = "음악|" + MusicQueue.Formats };
                _host.ShowMusic(false);
                bool chosen = dialog.ShowDialog(_host) == true;
                if (_closed) return;
                _host.ShowMusic(true);
                if (chosen) await AddFiles(dialog.FileNames);
                break;
            case "Next" or "Previous": await Start(Queue.Next(action == "Next" ? 1 : -1, false)); break;
            case "Play":
                _pausedForTrack = false;
                if (Audio.Session is { } player && !Audio.HasEnded) player.SetPause(player.IsPlaying);
                else if (Queue.Current != null) await Start(Tracks.SelectedIndex >= 0 ? Tracks.SelectedIndex : Queue.Index);
                else await Command("Add");
                break;
            case "Stop": await Stop("음악 재생을 멈췄습니다."); break;
            case "Mute":
                if (_settings.MusicVolume == 0) Volume.Value = 30;
                else { _muted = !_muted; SetVolume(); }
                break;
            case "Mode":
                Queue.Mode = _settings.MusicMode = Queue.Mode switch
                {
                    MusicRepeat.All => MusicRepeat.One,
                    MusicRepeat.One => MusicRepeat.Off,
                    _ => MusicRepeat.All
                };
                _save();
                UpdatePlayer();
                break;
            case "Remove" when Tracks.SelectedIndex >= 0:
                bool current = Tracks.SelectedIndex == Queue.Index;
                bool playing = Audio.Session?.IsPlaying == true;
                Queue.Remove(Tracks.SelectedIndex);
                ListSongs();
                if (current && playing && Queue.Current != null) await Start(Queue.Index);
                else if (current) await Stop("목록에서 뺐습니다.");
                break;
            case "Clear":
                Queue.Clear();
                ListSongs();
                await Stop("목록을 비웠습니다.");
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _closed = true;
        ++_version;
        _clock.Stop();
        await Audio.DisposeAsync();
    }
}
