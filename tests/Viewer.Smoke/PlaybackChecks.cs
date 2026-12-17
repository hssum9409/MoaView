using System.Windows;
using System.Windows.Controls;
using LibVLCSharp.Shared;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyMoveAfterPlayback(MainWindow w, string source)
    {
        string temp = Path.Combine(Reports, "move-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string video = Path.Combine(temp, "04.mp4");
        string next = Path.Combine(temp, "05.png");
        string moved = Path.Combine(temp, "moved.mp4");
        try
        {
            File.Copy(Path.Combine(source, "04.mp4"), video);
            File.Copy(Path.Combine(source, "05.png"), next);
            int before = Volatile.Read(ref _audio);
            await w.OpenAsync(video);
            await Until(() => w.Playback.Player?.VoutCount > 0 && Volatile.Read(ref _audio) > before, "Playback before move");
            await w.Navigate(1);
            File.Move(video, moved);
            Check(w.Picture.Source != null && w.Playback.Player == null && File.Exists(moved),
                "Move video immediately after switching to PNG");
        }
        finally
        {
            await w.OpenAsync(Path.Combine(source, "01.jpg"));
            foreach (string file in new[] { video, next, moved }) File.Delete(file);
            Directory.Delete(temp);
        }
    }

    private static void SetCheckBox(CheckBox box, bool value)
    {
        box.IsChecked = value;
        box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent, box));
    }

    private static async Task VerifyPlayback(MainWindow w)
    {
        string sample(string name) => Path.Combine(Samples, name);
        await w.OpenAsync(sample("한글 테스트/01.jpg"));
        SetCheckBox(w.UseGpu, false);
        SetCheckBox(w.AutoPlay, false);
        try
        {
            await w.OpenAsync(sample("한글 테스트/04.mp4"));
            await Until(() => w.Playback.Player?.State == VLCState.Paused && w.Playback.Player.VoutCount > 0, "Paused first frame");
            Check(!w.Playback.HardwareRequested, "Explicit software decoder and autoplay off");
            var player = w.Playback.Player!;
            await w.Execute("Play");
            await Until(() => player.IsPlaying && player.Time >= 230, "Start playback");
            w.VolumeSlider.Value = 42;
            Check(player.AddSlave(MediaSlaveType.Subtitle, new Uri(sample("자막.srt")).AbsoluteUri, true), "SRT accepted");
            await Until(() => player.SpuCount >= 2 && player.Spu >= 0, "Subtitle activation");
            await w.Execute("Loop");
            long a = player.Time;
            await Until(() => player.Time > a + 550, "Loop start");
            await w.Execute("Loop");
            Check(w.LoopButton.Content.ToString() == "A ↔ B", "A-B section set");
            await Task.Delay(1600);
            Check(player.Time < a + 1320, "Loop at selected position");
            await w.Execute("Loop");
            await w.Execute("Step");
            await Until(() => !player.IsPlaying, "Step pauses playback");
            await w.Execute("Play");
            await Until(() => player.IsPlaying, "Play after step");
            await w.Execute("Back5");
            await Until(() => player.Time < 680, "Seek to zero");
        }
        finally
        {
            w.VolumeSlider.Value = 55;
            SetCheckBox(w.AutoPlay, true);
            SetCheckBox(w.UseGpu, true);
        }
        foreach (var file in new[] { "rotation.mp4", "sample.mov", "motion.avi", "hevc.mp4", "av1.mkv" })
        {
            int pcm = _audio;
            await w.OpenAsync(sample(file));
            await Until(() => w.Playback.Player?.VoutCount > 0 && w.Playback.Player.Time >= 290 && _audio > pcm, "decode " + file);
            var player = w.Playback.Player!;
            string frame = Path.Combine(Reports, file + ".png");
            if (File.Exists(frame)) File.Delete(frame);
            await VideoSnapshot.SaveAsync(player, frame);
            Check(player.VideoTrackCount > 0 && new FileInfo(frame).Length > 64, file + " audio and video");
            if (file == "rotation.mp4")
            {
                using var input = File.OpenRead(frame);
                var image = new System.Windows.Media.Imaging.PngBitmapDecoder(input,
                    System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
                Check(image.PixelWidth == 360 && image.PixelHeight == 640 && w.ImageStats.Text.Contains("360 × 640"), "Rotated capture and displayed resolution");
                try { await VideoSnapshot.SaveAsync(player, frame); throw new Exception("Overwrote existing capture"); }
                catch (IOException) { Check(true, "Capture refuses existing target"); }
            }
        }
        await w.OpenAsync(sample("silent.mp4"));
        Check(System.Windows.Automation.AutomationProperties.GetItemStatus(w.RepeatButton) == "반복 켜짐", "Movie repeat initially enabled");
        await w.Execute("Repeat");
        await Until(() => w.Playback.HasEnded, "silent video end");
        Check(w.Playback.HasEnded, "End reached");
        await w.Execute("Play");
        await Until(() => w.Playback.Player?.IsPlaying == true && w.Playback.Player.Time >= 250, "Replay");
        Check(!w.Playback.HasEnded, "Replay after end");
        var original = w.Playback.Player;
        await w.Execute("Rate");
        Press(w, System.Windows.Input.Key.L);
        await Until(() => w.Playback.Player is { IsPlaying: true, Time: > 220 } current &&
            !ReferenceEquals(current, original), "Repeat video after end", 4800);
        Check(Math.Abs(w.Playback.Player!.Rate - 1.25f) < 0.01, "Repeat preserves playback rate");
        await Capture(w, "repeat-controls");
        var width = w.Width;
        w.Width = w.MinWidth;
        await Capture(w, "compact-player");
        Check(w.SeekBar.ActualWidth > 48 && w.RepeatButton.IsVisible, "Seek and repeat at minimum window width");
        w.Width = width;
        Press(w, System.Windows.Input.Key.L);
        await Until(() => w.Playback.HasEnded, "Stop repeating");
        Check(w.Playback.HasEnded, "Disable full-video repeat");
        Press(w, System.Windows.Input.Key.L);
        await Until(() => w.Playback.Player is { IsPlaying: true, Time: > 200 }, "Enable repeat after end");
        await w.OpenAsync(sample("reference.jpg"));
        Check(w.Playback.Player == null && System.Windows.Automation.AutomationProperties.GetItemStatus(w.RepeatButton) == "반복 꺼짐",
            "Switching to a photo cancels video repeat");
        await w.OpenAsync(sample("broken.mp4"));
        await Until(() => w.ErrorView.IsVisible, "Damaged video message", 22000);
        await w.OpenAsync(sample("reference.jpg"));
        Check(!w.ErrorView.IsVisible && w.Playback.Player == null && w.Picture.Source != null, "Recover after invalid video");
        foreach (var name in new[] { "loop.webp", "loop.avif", "loop.gif", "blend.apng" })
        {
            await w.OpenAsync(sample(name));
            await Until(() => w.PositionText.Text.StartsWith("2 /"), "Frame change in " + name);
            await w.Execute("Play");
            var atPause = w.Picture.Source;
            await Task.Delay(330);
            Check(atPause == w.Picture.Source, "Animation pause " + name);
            await w.Execute("Step");
            Check(w.PositionText.Text.StartsWith("3 /"), "Single animation step " + name);
        }
        await w.OpenAsync(sample("poster.apng"));
        await Task.Delay(950);
        Check(w.PositionText.Text == "2 / 2", "Finite APNG stops at last frame");
        await w.OpenAsync(sample("한글 테스트/01.jpg"));
        await w.Execute("Slide");
        await Until(() => w.FileTitle.Text == "02.webp" && w.ImageStats.Text.Contains("WebP"), "Slide advance", 7000);
        await w.Execute("Slide");
        Check(w.SlideButton.Content.ToString() == "슬라이드쇼 시작", "Start, advance and stop slideshow");
    }
}
