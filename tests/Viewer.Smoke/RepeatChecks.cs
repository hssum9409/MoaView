using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyRepeatDefaults(MainWindow w)
    {
        static bool on(Button button) => AutomationProperties.GetItemStatus(button) == "반복 켜짐";
        string sample(string name) => Path.Combine(Samples, name);
        var root = Directory.CreateDirectory(Path.Combine(Reports, "repeat-" + Guid.NewGuid().ToString("N")));
        string finite = Path.Combine(root.FullName, "once.gif");
        string clip = Path.Combine(root.FullName, "movie.mp4");
        try
        {
            string profile = Path.Combine(root.FullName, "settings.json");
            Check(ViewerSettings.Load(profile, out _).LoopFolder, "A new profile wraps to the first file");
            File.WriteAllText(profile, "{}");
            Check(ViewerSettings.Load(profile, out _).LoopFolder, "Profiles without a wrap preference use the new default");
            File.WriteAllText(profile, """{"LoopFolder":false}""");
            Check(!ViewerSettings.Load(profile, out _).LoopFolder, "Explicitly disabled wrapping stays off on upgrade");
            Check(w.WrapNavigation.IsChecked == ViewerSettings.Load(out _).LoopFolder, "Wrap checkbox reflects the saved or default setting");
            // Remove the NETSCAPE loop extension without touching any picture data.
            byte[] gif = File.ReadAllBytes(sample("loop.gif"));
            int start = gif.AsSpan().IndexOf("NETSCAPE2.0"u8) - 3;
            if (start < 0 || gif[start] != 0x21 || gif[start + 18] != 0) throw new InvalidDataException();
            File.WriteAllBytes(finite, [.. gif[..start], .. gif[(start + 19)..]]);
            File.Copy(sample("silent.mp4"), clip);
            await w.OpenAsync(clip);
            await Until(() => w.Playback.Session is { IsPlaying: true, Time: > 220 }, "Start movie");
            Check(on(w.RepeatButton), "Fresh video defaults to repeat");
            var first = w.Playback.Session;
            await Until(() => w.Playback.Session is { IsPlaying: true, Time: > 100 } p && p != first, "Automatic movie restart", 5200);
            Check(on(w.RepeatButton), "Movie loops with no extra click");
            Press(w, Key.L);
            await Until(() => w.Playback.HasEnded && w.Playback.Session?.IsPlaying == false, "L disables auto repeat", 4600);
            Check(!on(w.RepeatButton), "Current video can stop at its end");
            await w.OpenAsync(finite);
            Check(w.RepeatButton.IsVisible && on(w.RepeatButton), "GIF repeat visible even for a one-play file");
            await Until(() => w.PositionText.Text == "5 / 5", "Last GIF frame");
            await Until(() => w.PositionText.Text == "1 / 5", "One-play GIF wraps by default", 2200);
            Press(w, Key.L);
            await Until(() => w.PositionText.Text == "5 / 5", "Last GIF frame without repeat");
            await Task.Delay(600);
            Check(!on(w.RepeatButton) && w.PositionText.Text == "5 / 5", "GIF repeat toggle stops on the last frame");
            await w.Execute("Play");
            await Until(() => w.PositionText.Text == "1 / 5", "Restart one-play GIF from last frame");
            Check(!on(w.RepeatButton), "Space replays a stopped GIF without forcing repeat");
            await w.OpenAsync(clip);
            Check(on(w.RepeatButton), "Per-file toggle does not change the next file default");
            await w.Execute("Slide");
            Check(!on(w.RepeatButton) && w.SlideButton.Content?.ToString() == "슬라이드쇼 중지", "Slideshow takes priority over video repeat");
            await w.Execute("Slide");
            Check(on(w.RepeatButton), "Ending slideshow restores the current repeat selection");
            Check(w.Playback.Session?.WantsPlayback == true, "Leaving a slideshow while opening retains play intent");
            await w.Execute("Split2");
            var deck = (SplitView)w.Workspace!;
            var a = deck.Panes[0];
            var b = deck.Panes[1];
            await b.Open(finite);
            await Until(() => a.Video.Session is { IsPlaying: true, Time: > 150 } && b.Playing, "Movie alongside GIF");
            var initial = a.Video.Session;
            await Until(() => a.Video.Session is { IsPlaying: true, Time: > 100 } p && initial != p, "Split movie replay", 4500);
            await Task.Delay(1100);
            Check(b.Playing && on(a.Repeat) && on(b.Repeat), "Movie and a one-play GIF keep looping in separate panes");
            deck.Activate(b);
            Press(w, Key.L);
            await Until(() => !b.Playing, "GIF reaches end in pane", 2500);
            Check(on(a.Repeat) && !on(b.Repeat), "L changes only the active pane");
            await Until(() => a.Video.Session is { IsPlaying: true, Time: > 120 } running &&
                running.Time + 500 < running.Length, "Other video is outside the repeat boundary");
            var final = b.Photo.Source;
            await w.Execute("StepBack");
            Check(b.Photo.Source != final && !b.Playing && b.Status.ToolTip?.ToString()?.Contains("4 / 5") == true,
                $"Step backwards on stopped GIF, now {b.Status.ToolTip}");
            Check(a.Playing, "Other pane keeps playing while stepping a GIF");
            await w.Execute("Step");
            Check(b.Status.ToolTip?.ToString()?.Contains("5 / 5") == true && !b.Playing,
                "Split GIF steps forward to the same last frame");
            await w.Execute("Escape");
            var videoDefault = Require<CheckBox>(w, "RepeatVideos");
            var gifDefault = Require<CheckBox>(w, "RepeatGifs");
            Check(videoDefault.IsChecked == true && gifDefault.IsChecked == true, "New repeat preferences default on");
            SetCheckBox(videoDefault, false);
            SetCheckBox(gifDefault, false);
            await Until(() => ViewerSettings.Load(out _) is { RepeatVideos: false, RepeatGifs: false },
                "Save both repeat preferences");
            await w.OpenAsync(sample("loop.gif"));
            await Until(() => w.PositionText.Text == "5 / 5", "Originally infinite GIF reaches its last frame");
            await Task.Delay(560);
            Check(!on(w.RepeatButton) && w.PositionText.Text == "5 / 5", "Disabling GIF repeat overrides a file loop");
            await w.OpenAsync(clip);
            Check(!on(w.RepeatButton), "Disabling movie repeat applies to a fresh file");
            SetCheckBox(videoDefault, true);
            SetCheckBox(gifDefault, true);
            await Until(() => ViewerSettings.Load(out _) is { RepeatVideos: true, RepeatGifs: true },
                "Restore and reload repeat defaults");
            Check(on(w.RepeatButton), "Persisted repeat preference also updates the current video");
            await Capture(w, "0.7.0/repeat-video");
        }
        finally
        {
            if (w.Workspace != null) await w.Execute("Escape");
            await w.OpenAsync(sample("reference.jpg"));
            root.Delete(true);
        }
    }
}
