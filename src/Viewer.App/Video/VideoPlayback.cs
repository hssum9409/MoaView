using System.Windows;
using System.Windows.Controls;
using LibVLCSharp.Shared;
using LibVLCSharp.WPF;
using Viewer.Core;

namespace Viewer.App;

// All session changes run on the dispatcher. Native events only enqueue work.
// VideoView owns the HWND. The title and transport controls are separate WPF rows.
internal sealed partial class VideoPlayback(Func<Grid> getSurface) : IAsyncDisposable
{
    private Task<LibVLC>? _engine;
    private VideoView? _view;
    private Task _stopping = Task.CompletedTask;
    private int _generation;
    private int? _lastAudioTrack;
    internal PlaybackSession? Session { get; private set; }
    internal PlaybackArrows Arrows { get; } = new();
    internal bool AnnouncedBrowsing { get; set; }
    internal void SelectForArrows(string path)
    {
        Arrows.Select(MediaLibrary.Classify(path));
        AnnouncedBrowsing = false;
    }
    internal MediaPlayer? Player => Session?.Native;
    public bool Initialized => _engine != null || Session != null;
    public bool HardwareRequested { get; private set; }
    internal UIElement? InputLayer { get; init; }
    public bool HasEnded { get; private set; }
    public bool HasVideoOutput { get; private set; }
    public bool HasAudioOutput { get; private set; }
    public event Action? Failed;
    public event Action? Finished;
    public event Action<MediaPlayer>? ConfiguringAudio;
    internal void ConfigureSibling(VideoPlayback other) => other.ConfiguringAudio += ConfiguringAudio;

    private static readonly Lazy<string> LibraryRoot = new(() =>
    {
        string root = PlaybackComponents.VlcDirectory;
        if (PlaybackComponents.PublicBuild)
            Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH", Path.Combine(root, "plugins"));
        LibVLCSharp.Shared.Core.Initialize(root);
        return root;
    });

    private static LibVLC Initialize()
    {
        string root = LibraryRoot.Value;
        List<string> options = ["--no-video-title-show","--no-snapshot-preview","--no-metadata-network-access",
                               "--no-sub-autodetect-file","--no-osd","--quiet"];
        if (PlaybackComponents.PublicBuild) options.Add("--no-plugins-cache");
        else if (File.Exists(Path.Combine(root, "plugins", "plugins.dat"))) options.Add("--no-plugins-scan");
        return new LibVLC(options.ToArray());
    }

    public async Task StartAsync(string path, Func<(bool AutoPlay, bool Muted, int Volume)> preferences, bool hardware,
        float rate, string? subtitleUri, long startAt = 0, bool audioOnly = false)
    {
        if (MediaLibrary.LocalPath(path) == null)
            throw new InvalidDataException("이 PC에 저장된 파일만 재생할 수 있습니다.");
        int generation = ++_generation;
        HasAudioOutput = false;
        if (audioOnly) hardware = false;
        if (PlaybackComponents.PublicBuild && await Task.Run(() => PlaybackComponents.Windows))
        {
            await _stopping;
            if (_generation == generation) StartWindows(path, preferences, rate, startAt, generation, audioOnly);
            return;
        }
        if (_generation != generation) return;
        var engine = await (_engine ??= Task.Run(Initialize));
        await _stopping;
        if (_generation != generation) return;
        var surface = getSurface();
        if (!audioOnly && _view == null)
        {
            _view = new VideoView { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            if (InputLayer != null) _view.Content = InputLayer;
            surface.Children.Add(_view);
        }
        if (!audioOnly)
        {
            surface.Visibility = Visibility.Visible;
            surface.UpdateLayout();
        }
        HardwareRequested = hardware;
        HasEnded = false;
        HasVideoOutput = false;
        _videoPath = audioOnly ? null : path;
        var player = new MediaPlayer(engine) { EnableHardwareDecoding = hardware };
        _lastAudioTrack = null;
        Session = new PlaybackSession(player);
        if (!audioOnly) _view!.MediaPlayer = player;
        player.EnableMouseInput = false;
        player.EnableKeyInput = false;
        ConfiguringAudio?.Invoke(player);
        void Post(Action action) => surface.Dispatcher.BeginInvoke(() =>
        {
            if (generation == _generation && Player == player) action();
        });
        player.EncounteredError += (_, _) => Post(() => Failed?.Invoke());
        player.Vout += (_, e) => { if (e.Count > 0) Post(() => HasVideoOutput = true); };
        // Large Vorbis comments can delay stream discovery until after Playing.
        // Latch the event just as we latch the first video output.
        if (audioOnly) player.ESAdded += (_, e) => { if (e.Type == TrackType.Audio) Post(() => HasAudioOutput = true); };
        player.EndReached += (_, _) => Post(() => { HasEnded = true; Finished?.Invoke(); });
        bool started = false;
        player.Playing += (_, _) => Post(() =>
        {
            if (started) return;
            started = true;
            if (audioOnly && player.AudioTrackCount > 0) HasAudioOutput = true;
            Session!.StartingPlayback = null;
            // Opening may overlap a slideshow start, a mute key or a volume change.
            var (autoPlay, muted, volume) = preferences();
            SetSound(muted, volume);
            if (startAt > 0 && player.Length > startAt) Seek(startAt);
            if (rate != 1) player.SetRate(rate);
            if (subtitleUri != null) player.AddSlave(MediaSlaveType.Subtitle, subtitleUri, true);
            if (!autoPlay) player.SetPause(true);
        });
        using var media = new Media(engine, path, FromType.FromPath);
        if (audioOnly) media.AddOption(":no-video");
        if (!hardware) media.AddOption(":avcodec-hw=none");
        var initial = preferences();
        Session.StartingPlayback = initial.AutoPlay;
        // Suppress initial track selection, including samples decoded before Playing.
        // Unlike disabling the entire audio subsystem this allows M to resume in place.
        if (initial.Muted) media.AddOption(":audio-language=none");
        player.Mute = initial.Muted;
        player.Volume = initial.Volume;
        if (!player.Play(media)) Post(() => Failed?.Invoke());
    }

    private void StartWindows(string path, Func<(bool AutoPlay, bool Muted, int Volume)> preferences, float rate, long startAt, int generation, bool audioOnly)
    {
        var surface = getSurface();
        HardwareRequested = HasEnded = HasVideoOutput = false;
        _videoPath = audioOnly ? null : path;
        if (!audioOnly) surface.Visibility = Visibility.Visible;
        void Post(Action action) => surface.Dispatcher.BeginInvoke(() =>
        {
            if (generation == _generation && Session != null) action();
        });
        var session = new PlaybackSession(audioOnly ? null : surface, () => Post(() =>
        {
            var (play, muted, volume) = preferences();
            SetSound(muted, volume);
            HasVideoOutput = !audioOnly;
            HasAudioOutput = audioOnly;
            Session!.StartingPlayback = null;
            Session.SetPause(!play);
        }), () => Post(() => Failed?.Invoke()), () => Post(() => { HasEnded = true; Finished?.Invoke(); }));
        Session = session;
        session.StartingPlayback = preferences().AutoPlay;
        session.SetRate(rate);
        if (startAt > 0) session.Time = startAt;
        session.Open(path);
    }

    public void SetSound(bool muted, int volume)
    {
        if (Player is not { } player) { Session?.SetWindowsSound(muted, volume); return; }
        // Some outputs ignore the mute bit (including PCM callbacks and passthrough).
        // Remember the active stream so toggling sound keeps language and position.
        int current = player.AudioTrack;
        if (muted)
        {
            player.Mute = true;
            if (current >= 0)
            {
                _lastAudioTrack = current;
                player.SetAudioTrack(-1);
            }
            return;
        }
        if (current < 0)
        {
            int? id = _lastAudioTrack ?? player.AudioTrackDescription
                .Where(t => t.Id >= 0).Select(t => (int?)t.Id).FirstOrDefault();
            if (id.HasValue) player.SetAudioTrack(id.Value);
        }
        player.Volume = volume;
        player.Mute = false;
    }

    public Task StopAsync()
    {
        ++_generation;
        Arrows.Interrupt();
        ClearFrame();
        _videoPath = null;
        if (Session is not { } session) return _stopping;
        Session = null;
        if (session.Native is not { } player)
        {
            session.CloseWindows();
            return _stopping;
        }
        player.Mute = true;
        return _stopping = Shutdown(player);
    }

    private async Task Shutdown(MediaPlayer player)
    {
        try { await Task.Run(player.Stop); }
        finally
        {
            if (_view?.MediaPlayer == player) _view.MediaPlayer = null;
            player.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _view?.Dispose();
        if (_engine != null)
        {
            try { (await _engine).Dispose(); }
            catch (Exception) when (_engine.IsFaulted) { /* Initialization failed before a native instance existed. */ }
        }
    }
}
