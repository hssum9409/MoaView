using System.Windows.Input;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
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
        foreach (string ext in new[] { "mp3", "m4a", "flac", "ogg", "opus", "wav", "aiff", "wma", "aac" })
        {
            audio = _nonSilent;
            await w.OpenAsync(file("02 산책." + ext));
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
