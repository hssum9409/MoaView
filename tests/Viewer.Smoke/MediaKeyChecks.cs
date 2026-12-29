using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyMediaKeys(MainWindow w)
    {
        if (AppStorage.Installed) throw new InvalidOperationException("Use a disposable portable profile");
        string mixed = Path.Combine(Samples, "한글 테스트");
        string photo = Path.Combine(mixed, "03.avif"), clip = Path.Combine(mixed, "04.mp4");
        var profile = ViewerSettings.Load(out _);
        string temp = Directory.CreateDirectory(Path.Combine(Reports, $"media-keys-{Guid.NewGuid():N}")).FullName;
        string wave = Path.Combine(temp, "01.wav"), next = Path.Combine(temp, "02.wav");
        string file = Path.Combine(temp, "profile.json");
        try
        {
            File.WriteAllText(file, """{"Volume":63,"Keys":{"Rotate":"Q"}}""");
            var legacy = ViewerSettings.Load(file, out var warning);
            Check(warning == null && legacy is { MediaArrows: MediaArrowMode.Auto, SeekSeconds: 10, FineSeekSeconds: 5,
                VolumeStep: 5, Volume: 63 } && legacy.Keys["Rotate"] == "Q", "Legacy shortcuts and volume survive new media defaults");
            File.WriteAllText(file, """{"MediaArrows":9,"SeekSeconds":3600,"FineSeekSeconds":0,"VolumeStep":-2}""");
            Check(ViewerSettings.Load(file, out _) is { MediaArrows: MediaArrowMode.Auto, SeekSeconds: 10,
                FineSeekSeconds: 5, VolumeStep: 5 }, "Invalid media options are restored independently");
            await w.Execute("ResetKeys");
            SetCheckBox(w.StartWithSound, false);
            SetCheckBox(w.AutoPlay, true);
            SetCheckBox(w.RepeatVideos, true);

            await w.OpenAsync(Path.Combine(mixed, "01.jpg"));
            await w.Execute("Actual");
            Press(w, Key.Up);
            Check(w.ZoomButton.Content.ToString() == "125%", "Up zooms a photo");
            Press(w, Key.Down);
            Check(w.ZoomButton.Content.ToString() == "100%", "Down zooms out");
            Press(w, Key.Space);
            Check(Equals(w.SlideButton.Content, "슬라이드쇼 중지"), "Space starts photo slides");
            Press(w, Key.Space);
            Check(Equals(w.SlideButton.Content, "슬라이드쇼 시작"), "Space stops photo slides");
            Press(w, Key.End);
            await Until(() => w.FileTitle.Text == "05.png" && w.Picture.Source != null, "End on photo");
            Press(w, Key.Home);
            await Until(() => w.FileTitle.Text == "01.jpg" && w.Picture.Source != null, "Home on photo");
            Check(w.ResolveShortcut("Ctrl+Right", false) == "NextFolder", "Ctrl+Right retains folder navigation");

            await w.OpenAsync(photo);
            Press(w, Key.Right);
            await Until(() => w.Playback.HasVideoOutput, "Video following photo", 16000);
            Check(w.ResolveShortcut("Right", true) == "Next", "Held arrow keeps browsing on arrival from a photo");
            Press(w, Key.Right);
            await Until(() => w.FileTitle.Text == "05.png" && w.Picture.Source != null, "Quick browsing past a video");
            Check(w.Playback.Session == null, "Right browses past the video before ten seconds");

            Press(w, Key.PageUp);
            await Until(() => w.Playback.HasVideoOutput && w.MediaFeedback.IsOpen && w.MediaAction.Text.Contains("파일 이동"),
                "File navigation hint", 16000);
            Press(w, Key.Space);
            await Until(() => w.Playback.Session?.Paused == true, "Pause on video");
            await Task.Delay(1300);
            Check(w.ResolveShortcut("Left", false) == "Previous", "Paused photo-origin video keeps file arrows");
            var watching = Stopwatch.StartNew();
            Press(w, Key.Space);
            await Until(() => !w.Playback.Arrows.Browsing, "Ten seconds of real playback including short-video loops", 21000);
            Check(watching.ElapsedMilliseconds >= 9400 && w.MediaFeedback.IsOpen && w.MediaAction.Text.Contains("10초 이동") &&
                w.MediaPosition.Text.Contains("PgUp"), "Arrow transition follows actual viewing and announces Page keys");
            Check(w.ResolveShortcut("Left", true) == "Ignore", "Holding a key cannot turn browsing into a seek");
            Check(w.ResolveShortcut("Left", false) == "SeekBack" && w.ResolveShortcut("Left", true) == "SeekBack",
                "A new press permits repeated seeks");
            Press(w, Key.Left);
            Check(w.FileTitle.Text == "04.mp4" && w.MediaAction.Text.Contains("10초"), "Left now seeks in the same video");
            Press(w, Key.PageUp);
            await Until(() => w.FileTitle.Text == "03.avif" && w.Picture.Source != null, "Page Up escapes playback");
            Check(!w.MediaFeedback.IsOpen, "A new file clears the prior overlay");

            await w.OpenAsync(clip);
            await Until(() => w.Playback.HasVideoOutput && w.Playback.Session is { Length: > 0, IsPlaying: true },
                "Video opened directly", 16000);
            Check(w.ResolveShortcut("Right", false) == "SeekForward", "Direct video starts with seek arrows");
            Press(w, Key.PageUp);
            await Until(() => w.Picture.Source != null && w.FileTitle.Text == "03.avif", "Photo in a video-first folder");
            Press(w, Key.Right);
            await Until(() => w.Playback.HasVideoOutput && w.Playback.Session is { IsPlaying: true, Length: > 0 }, "Reopen from photo", 16000);
            Check(w.ResolveShortcut("Right", true) == "Ignore", "A held file arrow stops before seeking a video-first item");
            Press(w, Key.End);
            await Until(() => w.Playback.Session?.Paused == true, "End pauses");
            Press(w, Key.Right);
            await Task.Delay(450);
            Check(w.FileTitle.Text == "04.mp4" && w.Playback.Session?.Paused == true && !w.Playback.HasEnded,
                "Seeking past End neither skips nor restarts a repeating video");
            Press(w, Key.Home);
            await Until(() => w.Playback.Session!.Time < 500, "Home seeks to the start");
            Check(w.Playback.Session!.Paused, "Home retains pause");
            Press(w, Key.PageDown);
            await Until(() => w.FileTitle.Text == "05.png" && w.Picture.Source != null, "Page Down after End");
            Press(w, Key.Left);
            await Until(() => w.Playback.HasVideoOutput, "Return to a video in video-first folder", 16000);
            Check(w.ResolveShortcut("Left", false) == "SeekBack", "Video-first folder keeps immediate seek after photos");

            await w.OpenAsync(Path.Combine(Reports, "frames", "navigation.mp4"));
            await Until(() => w.Playback.HasVideoOutput && w.Playback.Session is { Length: > 39000, IsPlaying: true },
                "Long video ready", 16000);
            Press(w, Key.Space);
            await Until(() => w.Playback.Session?.Paused == true, "Pause long video");
            Press(w, Key.Home);
            Press(w, Key.Right);
            await Until(() => Math.Abs(w.Playback.Session!.Time - 10000) < 500, "Video reaches ten seconds");
            Check(w.Playback.Session!.Paused && w.MediaPosition.Text == "00:10 / 00:40", "Ten-second seek with video paused");
            Press(w, Key.Home);
            Press(w, Key.Right);
            Press(w, Key.Right);
            Press(w, Key.Right);
            await Until(() => Math.Abs(w.Playback.Session!.Time - 30000) < 500, "Video reaches thirty seconds");
            Check(w.MediaAction.Text.Contains("30초") && w.MediaPosition.Text == "00:30 / 00:40",
                "Repeated video seeks match both the popup and the decoder");
            await CaptureElement((FrameworkElement)w.MediaFeedback.Child, "media-keys/seek");
            w.ReadModifiers = static () => ModifierKeys.Shift;
            Press(w, Key.Left);
            w.ReadModifiers = static () => ModifierKeys.None;
            await Until(() => Math.Abs(w.Playback.Session!.Time - 25000) < 500, "Video reaches twenty-five seconds");
            Check(w.Playback.Session!.Paused && w.MediaPosition.Text == "00:25 / 00:40", "Fine video seek is five seconds");
            Press(w, Key.Space);
            await Until(() => w.Playback.Session is { IsPlaying: true, Time: > 25200 }, "Video resumes from selected position");
            Press(w, Key.Left);
            await Until(() => w.Playback.Session is { IsPlaying: true, Time: >= 14500 and <= 18000 }, "Playing video rewinds ten seconds");
            Check(w.Playback.Session!.IsPlaying, "Seeking while playing keeps playing");
            Press(w, Key.End);
            await Until(() => w.Playback.Session is { Paused: true, Time: >= 39200 }, "End stops on last part of video");
            Press(w, Key.Left);
            await Until(() => w.Playback.Session is { Paused: true, Time: > 29400 and < 30600 }, "Rewind from the end");
            Check(!w.Playback.HasEnded, "End remains seekable without changing the current file");

            void SelectOption(int row, string value)
            {
                var grid = w.MediaKeyOptions.Children.OfType<UniformGrid>().ElementAt(row);
                var option = grid.Children.OfType<Button>().Single(b => Equals(b.Content, value));
                option.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, option));
            }

            Press(w, Key.F2);
            w.UpdateLayout();
            w.MediaKeyOptions.BringIntoView();
            await Capture(w, "media-keys/settings");
            var grids = w.MediaKeyOptions.Children.OfType<UniformGrid>().ToArray();
            Check(grids.Length == 4 && grids.All(g => g.Children.OfType<Button>().All(b => b.ActualWidth >= 29)),
                "Four media option rows fit the settings rail");
            SelectOption(0, "파일 이동");
            Check(w.ResolveShortcut("Right", false) == "Next" && !grids[1].IsEnabled, "Always browse setting and disabled regular step");
            SelectOption(0, "즉시 탐색");
            SelectOption(1, "15");
            SelectOption(2, "3");
            SelectOption(3, "2");
            await Until(() => ViewerSettings.Load(out _) is { MediaArrows: MediaArrowMode.Seek,
                SeekSeconds: 15, FineSeekSeconds: 3, VolumeStep: 2 }, "F2 media options saved");
            Check(grids[1].IsEnabled && Equals(w.SeekForwardButton.Content, "+3"), "Fine-seek labels follow the saved step");
            Press(w, Key.Escape);
            await w.OpenAsync(photo);
            Press(w, Key.Right);
            await Until(() => w.Playback.HasVideoOutput, "Immediate seek on photo entry", 16000);
            Check(w.ResolveShortcut("Right", false) == "SeekForward", "Immediate seek overrides photo-first delay");

            WriteSilentWave(wave);
            File.Copy(wave, next);
            await w.OpenAsync(wave);
            await Until(() => w.Playback.Session is { Length: >= 59000, IsPlaying: true } && w.Playback.HasAudioOutput,
                "One-minute silent audio ready", 16000);
            Press(w, Key.Space);
            await Until(() => w.Playback.Session?.Paused == true, "Pause audio");
            Press(w, Key.Home);
            Press(w, Key.Right);
            await Until(() => Math.Abs(w.Playback.Session!.Time - 15000) < 600, "Custom seek to 15 seconds");
            Check(w.MediaAction.Text.Contains("15초") && w.MediaPosition.Text.StartsWith("00:15"), "Custom seek feedback");
            w.ReadModifiers = static () => ModifierKeys.Shift;
            Press(w, Key.Left);
            w.ReadModifiers = static () => ModifierKeys.None;
            await Until(() => Math.Abs(w.Playback.Session!.Time - 12000) < 600, "Custom fine seek to 12 seconds");
            Check(w.Playback.Session!.Paused, "Shift+Left keeps audio paused");
            w.VolumeSlider.Value = 50;
            Press(w, Key.Up);
            Check(w.VolumeSlider.Value == 52 && w.MediaAction.Text.Contains("52%"), "Custom volume and feedback");
            await w.Execute("ResetKeys");
            Press(w, Key.Down);
            Check(w.VolumeSlider.Value == 47, "Default volume step is five percent");
            w.VolumeSlider.Value = 99;
            Press(w, Key.Up);
            Check(w.VolumeSlider.Value == 100, "Volume is capped at 100");
            w.VolumeSlider.Value = 1;
            Press(w, Key.Down);
            Check(w.VolumeSlider.Value == 0, "Volume cannot drop below zero");
            Press(w, Key.Home);
            Press(w, Key.Right);
            Press(w, Key.Right);
            Press(w, Key.Right);
            Check(w.MediaFeedback.IsOpen && w.MediaAction.Text.Contains("30초") && w.MediaPosition.Text.StartsWith("00:30"),
                "Fast taps accumulate to 30 seconds before the decoder clock catches up");
            await Until(() => Math.Abs(w.Playback.Session!.Time - 30000) < 600, "Three ten-second seeks actually reach 30 seconds");
            w.ReadModifiers = static () => ModifierKeys.Shift;
            Press(w, Key.Left);
            w.ReadModifiers = static () => ModifierKeys.None;
            await Until(() => Math.Abs(w.Playback.Session!.Time - 25000) < 600, "Fine seek reaches 25 seconds");
            Check(w.MediaAction.Text.Contains("5초") && w.Playback.Session!.Paused, "Opposite direction starts new feedback");
            await Until(() => !w.MediaFeedback.IsOpen, "Transient feedback closes");
            Press(w, Key.End);
            Press(w, Key.Right);
            await Task.Delay(400);
            Check(w.FileTitle.Text == "01.wav" && w.Playback.Session?.Paused == true, "Audio End does not auto-advance");
            Press(w, Key.PageDown);
            await Until(() => w.FileTitle.Text == "02.wav" && w.Playback.HasAudioOutput && w.Playback.Session != null, "Page Down changes songs");
            Check(w.ResolveShortcut("Left", false) == "SeekBack", "Music seeks immediately");

            await w.Execute("Split2");
            var deck = (SplitView)w.Workspace!;
            var left = deck.Panes[0];
            var right = deck.Panes[1];
            await right.Open(photo);
            deck.Activate(right);
            Press(w, Key.Right);
            await Until(() => right.Video.HasVideoOutput && right.Video.Session?.Time > 200, "Photo-to-video transition inside a split", 16000);
            Check(w.ResolveShortcut("Left", false) == "Previous", "Each pane has its own opening history");
            deck.Activate(left);
            int prior = left.Volume, other = right.Volume;
            Press(w, prior <= 95 ? Key.Up : Key.Down);
            Check(Math.Abs(left.Volume - prior) == 5 && right.Volume == other && w.MediaFeedback.PlacementTarget == left,
                "Volume feedback and sound changes stay in the selected pane");
            Press(w, Key.Home);
            Press(w, Key.Right);
            await Until(() => left.Video.Session?.Time is > 9300 and < 12000, "Seek selected audio pane");
            Check(right.Current == clip && right.Video.Session != null, "Seeking music leaves the neighboring video intact");
            deck.Activate(right);
            Press(w, Key.PageDown);
            await Until(() => right.HasPhoto && right.Current?.EndsWith("05.png") == true, "Page Down in second pane");
            Press(w, Key.Space);
            Check(right.Sliding && !left.Sliding, "Space on split photo affects its pane only");
            Press(w, Key.Space);
            await w.Execute("ExitWorkspace");
            w.VolumeSlider.Value = profile.TrackVolume;
        }
        finally
        {
            w.ReadModifiers = static () => ModifierKeys.None;
            if (w.Workspace != null) await w.Execute("ExitWorkspace");
            await w.OpenAsync(Path.Combine(mixed, "01.jpg"));
            await w.Execute("ResetKeys");
            SetCheckBox(w.AutoPlay, profile.AutoPlay);
            SetCheckBox(w.StartWithSound, !profile.StartMuted);
            SetCheckBox(w.RepeatVideos, profile.RepeatVideos);
            File.Delete(file);
            File.Delete(wave);
            File.Delete(next);
            Directory.Delete(temp);
        }
    }

    private static void WriteSilentWave(string path)
    {
        const int rate = 16000, size = rate * 2 * 60;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(size + 36);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(size);
        writer.Write(new byte[size]);
    }
}
