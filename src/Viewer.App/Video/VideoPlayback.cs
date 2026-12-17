using System.Windows;
using System.Windows.Controls;
using LibVLCSharp.Shared;
using LibVLCSharp.WPF;
using Viewer.Core;

namespace Viewer.App;

// All session changes run on the dispatcher. Native events only enqueue work.
// VideoView owns the HWND. The title and transport controls are separate WPF rows.
internal sealed partial class VideoPlayback(Func<Grid> getSurface, bool audioOnly = false) : IAsyncDisposable
{
    private Task<LibVLC>? _engine;
    private VideoView? _view;
    private Task _stopping = Task.CompletedTask;
    private int _generation;
    private int? _lastAudioTrack;
    public MediaPlayer? Player { get; private set; }
    public bool Initialized => _engine != null;
    public bool HardwareRequested { get; private set; }
    internal UIElement? InputLayer { get; init; }
    public bool HasEnded { get; private set; }
    public bool HasVideoOutput { get; private set; }
    public event Action? Failed;
    public event Action? Finished;
    public event Action<MediaPlayer>? ConfiguringAudio;
    internal void ConfigureSibling(VideoPlayback other) => other.ConfiguringAudio += ConfiguringAudio;

    private static readonly Lazy<string> LibraryRoot = new(() =>
    {
        string root = Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64");
        LibVLCSharp.Shared.Core.Initialize(root);
        return root;
    });

    private static LibVLC Initialize()
    {
        string root = LibraryRoot.Value;
        List<string> options = ["--no-video-title-show","--no-snapshot-preview","--no-metadata-network-access",
                               "--no-sub-autodetect-file","--no-osd","--quiet"];
        if (File.Exists(Path.Combine(root, "plugins", "plugins.dat"))) options.Add("--no-plugins-scan");
        return new LibVLC(options.ToArray());
    }

    public async Task StartAsync(string path, Func<(bool AutoPlay, bool Muted, int Volume)> preferences, bool hardware,
        float rate, string? subtitleUri, long startAt = 0)
    {
        if (MediaLibrary.LocalPath(path) == null)
            throw new InvalidDataException("로컬 동영상 파일만 재생할 수 있습니다.");
        int generation = ++_generation;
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
        Player = player;
        if (_view != null) _view.MediaPlayer = player;
        player.EnableMouseInput = false;
        player.EnableKeyInput = false;
        ConfiguringAudio?.Invoke(player);
        void Post(Action action) => surface.Dispatcher.BeginInvoke(() =>
        {
            if (generation == _generation && Player == player) action();
        });
        player.EncounteredError += (_, _) => Post(() => Failed?.Invoke());
        player.Vout += (_, e) => { if (e.Count > 0) Post(() => HasVideoOutput = true); };
        player.EndReached += (_, _) => Post(() => { HasEnded = true; Finished?.Invoke(); });
        bool started = false;
        player.Playing += (_, _) => Post(() =>
        {
            if (started) return;
            started = true;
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
        // Suppress initial track selection, including samples decoded before Playing.
        // Unlike disabling the entire audio subsystem this allows M to resume in place.
        if (initial.Muted) media.AddOption(":audio-language=none");
        player.Mute = initial.Muted;
        player.Volume = initial.Volume;
        if (!player.Play(media)) Post(() => Failed?.Invoke());
    }

    public void SetSound(bool muted, int volume)
    {
        if (Player is not { } player) return;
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
        ClearFrame();
        _videoPath = null;
        if (Player is not { } player) return _stopping;
        Player = null;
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
