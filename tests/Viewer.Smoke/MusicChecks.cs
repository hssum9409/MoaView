using System.Windows.Input;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyEmbeddedArt(MainWindow w, string folder)
    {
        var songs = Directory.GetFiles(folder).Where(MusicQueue.Accepts).Order().ToArray();
        Check(songs.Length > 0 && !PlaybackComponents.Windows, "Tagged music fixtures with captured audio");
        var missing = new List<string>();
        foreach (string song in songs)
        {
            int before = _nonSilent;
            await w.OpenAsync(song);
            await Until(() => w.ErrorView.IsVisible || w.Playback.HasAudioOutput && before < _nonSilent &&
                (w.TrackHost.Content is TrackView { Cover.Source: not null } || w.Playback.DisplayTime > 2200),
                "Decode embedded art " + Path.GetExtension(song));
            bool ok = !w.ErrorView.IsVisible && w.TrackHost.Content is TrackView { Cover.Source: not null, Record.IsVisible: false }
                && w.Playback.Session?.VoutCount == 0 && w.Music.Queue.Current == null;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  Embedded art and PCM {Path.GetExtension(song)}");
            if (!ok)
            {
                missing.Add(Path.GetExtension(song));
                Console.WriteLine($"Error={w.ErrorView.IsVisible} {w.ErrorText.Text}, PCM={_nonSilent - before}, " +
                    $"cover={w.TrackHost.Content is TrackView { Cover.Source: not null }}, Vout={w.Playback.Session?.VoutCount}");
                using var reader = new DecoderClient();
                try { Console.WriteLine("Worker image " + (await reader.ReadAsync(FileStamp.Inspect(song), 0, 960)).Info.Format); }
                catch (Exception ex) { Console.WriteLine("Worker failure " + ex.Message); }
            }
            if (ok && song.EndsWith(".mp3")) await Capture(w, "audio-updates/embedded");
        }
        Check(missing.Count == 0, "All covers rendered " + string.Join(", ", missing));
    }

    private static async Task VerifyTrack(MainWindow w)
    {
        string music = Path.Combine(Reports, "music");
        string photo = Path.Combine(Samples, "한글 테스트", "01.jpg");
        var settings = ViewerSettings.Load(out _);
        bool windows = PlaybackComponents.Windows;
        await Until(() => w.MusicPopup.IsOpen || w.Playback.Session != null || w.ErrorView.IsVisible, "Command-line music");
        Check(!w.MusicPopup.IsOpen && w.Music.Queue.Tracks.Count == 0 && w.Playback.Session != null,
            "Direct open routes a track to the main transport, not the background queue");
        await Until(() => w.Playback.HasAudioOutput && w.Playback.Session is { IsPlaying: true, Time: > 100, Length: > 2500 }
            && (windows || _nonSilent > 0), "Command-line audio decode");
        Check(w.TrackHost.Content is TrackView { Record.IsVisible: true } && w.Transport.IsVisible &&
            !w.StepBackButton.IsVisible && !w.SubtitlesButton.IsVisible && !w.SnapshotButton.IsVisible &&
            w.SeekForwardButton.IsVisible && !w.MovieArea.IsVisible && w.Playback.Session?.VoutCount == 0,
            "Record fallback, music controls, no video surface or frame controls");
        await Capture(w, "audio-updates/track");
        await w.Execute("Play");
        await Until(() => w.Playback.Session?.Paused == true, "Space pauses track");
        w.SeekBar.Value = 400;
        await Until(() => w.Playback.DisplayTime > 2000, "Paused seek");
        await w.Execute("Step");
        Check(!w.Playback.IsStepping && w.Playback.DisplayedFrame == null, "Frame stepping ignores audio");
        await w.Execute("Play");
        await Until(() => w.Playback.Session?.IsPlaying == true, "Resume track");
        if (!windows)
        {
            await w.Execute("Mute");
            await Until(() => w.Playback.Player!.AudioTrack < 0, "Music mute");
            await w.Execute("Mute");
            await Until(() => w.Playback.Player!.AudioTrack >= 0, "Music unmute");
            await w.Execute("Faster");
            Check(w.RateButton.Content.ToString() == "1.25×", "Music speed");
            w.VolumeSlider.Value = 22;
        }
        var album = Directory.CreateTempSubdirectory("MoaAlbum-");
        try
        {
            string first = Path.Combine(album.FullName, "01 어제의 산책.mp3");
            File.Copy(Path.Combine(music, "02 산책.mp3"), first);
            File.Copy(Path.Combine(music, "01 바람.wav"), Path.Combine(album.FullName, "02 바람.wav"));
            File.Copy(photo, Path.Combine(album.FullName, "cover.jpg"));
            await w.OpenAsync(first);
            await Until(() => w.TrackHost.Content is TrackView { Cover.Source: not null } &&
                w.Playback.Session is { Time: > 100, Length: > 0 }, "Local cover and live position");
            Check(w.ThumbList.Items.Count == 2 && w.NextButton.IsEnabled, "Sibling list excludes the cover photo");
            await Capture(w, "audio-updates/album");
            await w.Execute("Repeat");
            var player = w.Playback.Session;
            w.SeekBar.Value = 920;
            await Until(() => w.Playback.Session is { Time: > 100, Length: > 0 } p && p != player, "Repeat current track", 5000);
            Check(w.FileTitle.Text == Path.GetFileName(first), "One-track loop does not advance the folder");
            await w.Execute("Repeat");
            w.SeekBar.Value = 920;
            await Until(() => w.FileTitle.Text == "02 바람.wav" && w.Playback.Session is { Time: > 120 }, "Advance on track end", 5000);
            await w.Execute("Previous");
            await Until(() => w.Playback.Session is { Time: > 120 }, "Navigate back to MP3");
            await w.Execute("Split2");
            var pane = ((SplitView)w.Workspace!).Panes[0];
            await Until(() => pane.TrackHost.Content is TrackView { Cover.Source: not null } && pane.Video.HasAudioOutput, "Split track");
            await ((SplitView)w.Workspace!).Panes[1].Open(photo);
            Check(pane.Video.Session?.IsPlaying == true && w.Playback.Session?.Paused == true, "Only the pane owns active playback");
            await w.Execute("Escape");
            await Until(() => w.Playback.Session?.IsPlaying == true, "Resume after leaving split");
            if (!windows) w.VolumeSlider.Value = settings.TrackVolume;
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "04.mp4"));
            await Until(() => w.Playback.Session?.VoutCount > 0, "Video after music");
            Check(w.TrackHost.Content == null && w.StepBackButton.IsVisible && w.SnapshotButton.IsVisible &&
                w.MovieArea.IsVisible && w.VolumeSlider.Value == settings.Volume, "Restore video controls and volume");
        }
        finally
        {
            await w.OpenAsync(photo);
            album.Delete(true);
        }
        if (!windows)
        {
            foreach (string ext in FileAssociations.Audio)
            {
                string path = Path.Combine(music, "02 산책" + ext);
                int before = _nonSilent;
                await w.OpenAsync(path);
                await Until(() => w.Playback.HasAudioOutput && _nonSilent > before, "Foreground PCM " + Path.GetExtension(path));
                Check(w.Playback.Session?.VoutCount == 0 && w.Music.Queue.Current == null,
                    "Foreground audio and independent playlist " + Path.GetExtension(path));
            }
        }
        await w.OpenAsync(photo);
        Check(w.Picture.Source != null && w.TrackHost.Content == null && w.Playback.Session == null,
            "Photo dismantles track and ignores stale artwork");
        if (!windows)
        {
            string wav = Path.Combine(music, "01 바람.wav"), song = Path.Combine(music, "02 산책.mp3");
            // The independent playlist can be muted in an existing profile.
            w.Music.Volume.Value = 30;
            await w.OpenItemsAsync([wav], append: true);
            await Until(() => w.Music.Audio.Session?.IsPlaying == true, "Explicit background drop");
            Check(w.MusicPopup.IsOpen && w.Music.Queue.Current == wav && w.Picture.Source != null,
                "Ctrl-drop still targets the background queue");
            await w.OpenItemsAsync([song]);
            await Until(() => w.Playback.Session?.IsPlaying == true && w.Music.Audio.Session?.Paused == true,
                "Foreground takes over audio");
            Check(!w.MusicPopup.IsOpen && w.Music.Queue.Current == wav, "Direct open hides and pauses the playlist without losing it");
            await w.Execute("Mute");
            await w.OpenAsync(wav);
            await Until(() => w.Playback.Session is { Time: > 300, IsPlaying: true }, "Muted track keeps its clock");
            int before = _nonSilent;
            await Task.Delay(250);
            Check(_nonSilent == before, "Muted next track stays silent");
            await w.Execute("Mute");
            await Until(() => _nonSilent > before, "Sound resumes at playback position");
            await w.OpenAsync(photo);
            await w.Music.Command("Clear");
            before = _nonSilent;
            await w.OpenItemsAsync([song, wav]);
            await Until(() => w.Music.Audio.Session is { IsPlaying: true, Time: > 100 } && _nonSilent > before,
                "First song of a multi-file drop produces audio");
            Check(w.MusicPopup.IsOpen && w.Music.Queue.Tracks.Count == 2 && w.Music.Queue.Current == song && w.Picture.Source != null,
                "Multiple music files retain the playlist workflow");
            await w.Music.Command("Clear");
            w.Music.Volume.Value = settings.MusicVolume;
            w.ShowMusic(false);
        }
    }

    private static async Task VerifyMusic(MainWindow w)
    {
        string file(string name) => Path.Combine(Reports, "music", name);
        string photo(string name) => Path.Combine(Samples, "한글 테스트", name);
        var saved = ViewerSettings.Load(out _);
        await w.OpenAsync(photo("01.jpg"));
        w.ReadModifiers = static () => ModifierKeys.Control;
        Press(w, Key.M);
        w.ReadModifiers = static () => ModifierKeys.None;
        var panel = w.Music;
        Check(w.MusicPopup.IsOpen && panel.Queue.Tracks.Count == 0 && !panel.Audio.Initialized, "Ctrl+M opens an empty playlist without starting an engine");
        panel.Volume.Value = 32;
        SetCheckBox(w.StartWithSound, false);
        SetCheckBox(w.AutoPlay, true);
        panel.Queue.Mode = MusicRepeat.All;
        int audio = _nonSilent;
        await panel.AddFiles([file("01 바람.wav"), file("02 산책.mp3"), file("01 바람.wav"), photo("01.jpg")]);
        await Until(() => panel.Audio.Player is { IsPlaying: true, Time: > 120 } && _nonSilent > audio, "WAV music PCM");
        var first = panel.Audio.Player!;
        Check(first.VoutCount == 0 && panel.Queue.Tracks.Count == 2 && w.Picture.Source != null, "Music plays without a video window or duplicate tracks");
        await CaptureElement(panel, "0.6.0/music");
        w.ShowMusic(false);
        long time = first.Time;
        await w.Execute("Next");
        await w.Execute("Split4");
        var deck = (SplitView)w.Workspace!;
        await deck.Panes[1].Open(photo("04.mp4"));
        await Until(() => deck.Panes[1].Video.Player?.VoutCount > 0 && first.Time > time + 150, "Music and film");
        await deck.Panes[0].Command("Next");
        await deck.Command("Merge3");
        Check(panel.Audio.Player == first && first.IsPlaying && deck.Panes[1].Muted && !panel.Muted,
            "Photo changes, split, merge and a muted movie preserve the same music player");
        await w.Execute("Escape");
        await w.Execute("PlayMusic");
        await Until(() => !first.IsPlaying, "Pause music");
        await w.Execute("PlayMusic");
        await Until(() => first.IsPlaying, "Continue music");
        await panel.Command("Mute");
        await Until(() => first.AudioTrack < 0, "Independent mute");
        await Task.Delay(130);
        audio = _nonSilent;
        await Task.Delay(220);
        Check(panel.Muted && _nonSilent == audio, "Music mute disables real PCM output");
        await panel.Command("Mute");
        await Until(() => _nonSilent > audio, "Music returns");
        panel.Position.Value = 925;
        await Until(() => panel.Queue.Index == 1 && panel.Audio.Player?.IsPlaying == true, "Queue advances at WAV end", 4200);
        var second = panel.Audio.Player!;
        Check(panel.Queue.Current?.EndsWith(".mp3") == true && second != first, "Start next track automatically");
        await panel.Command("Mode");
        await Until(() => second.Length > 1000, "Seekable MP3");
        panel.Position.Value = 920;
        await Until(() => panel.Audio.Player is { IsPlaying: true } p && p != second, "Repeat one", 4000);
        Check(panel.Queue.Index == 1 && panel.Queue.Mode == MusicRepeat.One, "Repeat one track after EOF");
        await panel.Command("Mode");
        await Until(() => panel.Audio.Player?.Length > 1000, "Reopened MP3");
        panel.Position.Value = 923;
        await Until(() => panel.Audio.Player == null, "Repeat off", 4000);
        Check(panel.Queue.Mode == MusicRepeat.Off && w.Picture.Source != null, "End playlist without touching the displayed picture");
        await panel.Command("Clear");
        foreach (string ext in FileAssociations.Audio)
        {
            audio = _nonSilent;
            await panel.AddFiles([file("02 산책" + ext)]);
            await Until(() => panel.Audio.Player?.IsPlaying == true && _nonSilent > audio, "Decode " + ext, 4000);
            Check(w.Picture.Source != null && panel.Queue.Tracks.Count == 1 && panel.Audio.Player?.VoutCount == 0, "PCM for " + ext);
            await panel.Command("Clear");
        }
        Check(File.Exists(file("01 바람.wav")) && panel.Queue.Current == null && panel.Audio.Player == null, "Clearing a playlist stops playback and keeps the files");
        panel.Volume.Value = saved.MusicVolume;
        while (panel.Queue.Mode != saved.MusicMode) await panel.Command("Mode");
        SetCheckBox(w.StartWithSound, !saved.StartMuted);
        SetCheckBox(w.AutoPlay, saved.AutoPlay);
        w.ShowMusic(false);
    }
}
