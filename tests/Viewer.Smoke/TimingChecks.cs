using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Input;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyTiming(MainWindow w)
    {
        string sample(string name) => Path.Combine(Samples, "한글 테스트", name);
        await w.OpenAsync(sample("02.webp"));
        SetCheckBox(w.ShufflePhotos, false);
        SetCheckBox(w.ShuffleSlides, false);
        SetCheckBox(w.PicturesOnly, false);
        SetCheckBox(w.WrapNavigation, false);
        SetCheckBox(w.AutoPlay, true);
        w.SlideSeconds.Text = "1";
        try
        {
            Press(w, Key.Left);
            await Until(() => w.FileTitle.Text == "01.jpg" && w.Picture.Source != null, "Single file navigates to previous sibling");
            Press(w, Key.Right);
            await Until(() => w.FileTitle.Text == "02.webp" && w.Picture.Source != null, "Single file returns to WebP");
            Press(w, Key.Right);
            await Until(() => w.FileTitle.Text == "03.avif" && w.Picture.Source != null, "Single file navigates to next sibling");
            Check(w.Picture.Source != null, "Left and right from a single opened WebP traverse its folder");
            await w.Execute("Slide");
            await Until(() => w.FileTitle.Text == "04.mp4", "Video reached by timer", 2400);
            var watch = Stopwatch.StartNew();
            await Until(() => w.Playback.Player?.VoutCount > 0, "Video produces frames");
            Check(w.Playback.Player!.Length >= 4500, "Video is longer than slide interval");
            await Until(() => w.FileTitle.Text == "05.png" && w.Picture.Source != null,
                "One second interval cuts off five second movie", 2200);
            Check(watch.ElapsedMilliseconds is >= 850 and < 2700, $"Movie timer elapsed {watch.ElapsedMilliseconds}ms");
            await w.Execute("Slide");
            var end = Require<CheckBox>(w, "WaitForVideoEnd");
            var sound = Require<CheckBox>(w, "StartWithSound");
            Check(end.IsChecked == false && sound.IsChecked == false, "Defaults are timed slides and sound off");
            SetCheckBox(w.AutoPlay, false);
            await w.OpenAsync(sample("04.mp4"));
            await Until(() => w.Playback.Player is { VoutCount: > 0, IsPlaying: false }, "Paused video ready");
            int pcm = _nonSilent;
            await w.Execute("Slide");
            await Until(() => w.Playback.Player?.IsPlaying == true, "F5 resumes paused movie");
            await Task.Delay(400);
            var player = w.Playback.Player!;
            Check(player.AudioTrackCount > 1 && player.AudioTrack == -1 && pcm == _nonSilent, "New video starts without audible PCM");
            await Until(() => w.FileTitle.Text == "05.png" && w.Picture.Source != null, "F5 on movie honors interval", 2500);
            await w.Execute("Slide");
            SetCheckBox(w.AutoPlay, true);
            SetCheckBox(sound, true);
            SetCheckBox(end, true);
            await Task.Delay(600);
            Check(!ViewerSettings.Load(out _).StartMuted, "Startup sound on persisted");
            await w.OpenAsync(sample("04.mp4"));
            var before = Volatile.Read(ref _nonSilent);
            await Until(() => w.Playback.Player?.VoutCount > 0 && Volatile.Read(ref _nonSilent) > before, "Audio samples");
            Check(w.Playback.Player!.AudioTrack >= 0, "New video plays with sound");
            await w.Execute("Mute");
            await Until(() => w.Playback.Player!.AudioTrack == -1, "Audio track deselected");
            Check(sound.IsChecked == true, "M only changes this playback");
            await w.Execute("Slide");
            await Task.Delay(1400);
            Check(w.FileTitle.Text == "04.mp4" && w.Playback.Player?.IsPlaying == true, "Play to end keeps movie past interval");
            await Until(() => w.FileTitle.Text == "05.png" && w.Picture.Source != null, "EOF advances with play to end", 6000);
            await w.Execute("Slide");
            await w.OpenAsync(sample("04.mp4"));
            await Until(() => w.Playback.Player?.VoutCount > 0, "Movie reopened");
            Check(w.Playback.Player!.AudioTrack >= 0, "Startup sound restored after temporary mute");
            SetCheckBox(sound, false);
            Check(w.Playback.Player!.AudioTrack >= 0, "Sound preference applies on next open");
            await w.Execute("Slide");
            SetCheckBox(end, false);
            await Until(() => w.FileTitle.Text == "05.png" && w.Picture.Source != null, "Live transition to timed mode", 2600);
            await w.Execute("Slide");
            await w.OpenAsync(sample("04.mp4"));
            await Until(() => w.Playback.Player?.VoutCount > 0, "Muted movie reopened");
            Check(w.Playback.Player!.AudioTrack == -1 && ViewerSettings.Load(out _).StartMuted, "Sound off persists across videos");
            int quiet = Volatile.Read(ref _nonSilent);
            await w.Execute("Mute");
            await Until(() => w.Playback.Player!.AudioTrack >= 0 && Volatile.Read(ref _nonSilent) > quiet, "M starts sound after muted open", 3000);
            Check(ViewerSettings.Load(out _).StartMuted, "Temporary unmute produces audio without changing defaults");
            w.SlideSeconds.Text = "6";
            await w.Execute("Slide");
            w.SlideSeconds.Text = "1";
            await Until(() => w.FileTitle.Text == "05.png" && w.Picture.Source != null, "Live interval change on video", 2600);
            await w.Execute("Slide");
            await w.OpenAsync(sample("04.mp4"));
            await w.Execute("Slide");
            await w.Execute("Slide");
            await Task.Delay(1300);
            Check(w.FileTitle.Text == "04.mp4", "Stopped slides cancel video timeout");
            w.SlideSeconds.Text = "10";
            await w.Execute("Slide");
            w.SeekBar.Value = 880;
            await Until(() => w.FileTitle.Text == "05.png", "Early EOF advances shorter clip", 3000);
            await w.Execute("Slide");
            w.VolumeSlider.Value = 0;
            SetCheckBox(sound, true);
            await w.OpenAsync(sample("04.mp4"));
            await Until(() => w.Playback.Player?.VoutCount > 0, "Sound with previously zero volume");
            Check(w.VolumeSlider.Value > 0, "Explicit sound-on restores an audible app volume");
            var pair = Directory.CreateDirectory(Path.Combine(Reports, "timed-" + Guid.NewGuid().ToString("N")));
            try
            {
                File.Copy(sample("04.mp4"), Path.Combine(pair.FullName, "a.mp4"));
                File.Copy(sample("04.mp4"), Path.Combine(pair.FullName, "b.mp4"));
                File.Copy(sample("01.jpg"), Path.Combine(pair.FullName, "c.jpg"));
                await w.OpenAsync(pair.FullName);
                w.SlideSeconds.Text = "1";
                await Until(() => w.Playback.Player is { VoutCount: > 0, Time: > 100 }, "First of two videos");
                await w.Execute("Loop");
                await Task.Delay(660);
                await w.Execute("Loop");
                await w.Execute("Slide");
                Check(w.LoopButton.Content as string == "A-B", "F5 removes A-B repetition");
                await Until(() => w.FileTitle.Text == "b.mp4", "Advance to consecutive movie", 2800);
                watch.Restart();
                await Until(() => w.Playback.Player?.VoutCount > 0, "Second consecutive movie produces output", 2200);
                await Until(() => w.FileTitle.Text == "c.jpg" && w.Picture.Source != null, "Second movie to photo", 2400);
                Check(watch.ElapsedMilliseconds is >= 800 and < 3200, "Consecutive videos each get one timer");
                await Until(() => w.SlideButton.Content.ToString() == "슬라이드쇼 시작", "Stop after final photo", 2600);
            }
            finally
            {
                await w.OpenAsync(sample("01.jpg"));
                pair.Delete(true);
            }
        }
        finally
        {
            if (w.SlideButton.Content.ToString() == "슬라이드쇼 중지") await w.Execute("Slide");
            w.SlideSeconds.Text = "5";
            if (w.FindName("WaitForVideoEnd") is CheckBox end) SetCheckBox(end, false);
            if (w.FindName("StartWithSound") is CheckBox sound) SetCheckBox(sound, false);
            w.VolumeSlider.Value = 55;
            SetCheckBox(w.AutoPlay, true);
        }
    }
}
