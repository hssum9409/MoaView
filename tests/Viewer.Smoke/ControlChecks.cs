using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static T Require<T>(MainWindow window, string name) where T : FrameworkElement =>
        window.FindName(name) as T ?? throw new InvalidOperationException($"Missing {name} control");

    private static async Task VerifyFrames(MainWindow w)
    {
        await w.OpenAsync(Path.Combine(Samples, "loop.gif"));
        await w.Execute("Play");
        Check(w.PositionText.Text == "1 / 5", "Five-frame GIF paused");
        var firstFrame = w.Picture.Source;
        Press(w, Key.OemComma);
        await Until(() => w.PositionText.Text == "5 / 5", "Wrap backwards from first frame");
        await Task.Delay(320);
        Check(w.PositionText.Text == "5 / 5", "Stepping pauses playback");
        Press(w, Key.OemPeriod);
        await Until(() => w.PositionText.Text == "1 / 5", "Wrap forwards");
        Check(ReferenceEquals(firstFrame, w.Picture.Source), "Reuse the exact composited first frame on wrap");
        await Task.WhenAll(Enumerable.Range(0, 13).Select(_ => w.Execute("Step")));
        Check(w.PositionText.Text == "4 / 5", "Rapid steps accumulate");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => w.Execute("StepBack")));
        Check(w.PositionText.Text == "1 / 5", "Rapid reverse steps accumulate");
        w.SeekBar.Value = 3;
        await Until(() => w.PositionText.Text == "3 / 5", "Seek to a numbered frame");
        var before = w.Picture.Source;
        var button = Require<Button>(w, "StepBackButton");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        await Until(() => w.PositionText.Text == "2 / 5" && w.Picture.Source != before, "Back button");
        var frame = (BitmapSource)w.Picture.Source;
        using var reader = new Viewer.Core.DecoderClient();
        var expected = await reader.ReadAsync(Viewer.Core.FileStamp.Inspect(Path.Combine(Samples, "loop.gif")), 1, 0);
        var data = new byte[expected.Pixels.Length];
        frame.CopyPixels(data, frame.PixelWidth * 4, 0);
        Check(data.SequenceEqual(expected.Pixels), "Reverse reconstructs the correct GIF pixels");
        var recent = w.Picture.Source;
        await w.Execute("Step");
        await w.Execute("StepBack");
        Check(ReferenceEquals(recent, w.Picture.Source), "Reuse recently decoded frames while stepping backwards");
        Press(w, Key.OemOpenBrackets);
        Check(w.RateButton.Content.ToString() == "0.75×", "Slower hotkey");
        await w.Execute("Rate:0.25");
        await Capture(w, "gif-controls");
        async Task<long> advance()
        {
            string original = w.PositionText.Text;
            var timer = Stopwatch.StartNew();
            await w.Execute("Play");
            await Until(() => w.PositionText.Text != original, "Animated frame changed");
            await w.Execute("Play");
            return timer.ElapsedMilliseconds;
        }
        long slow = await advance();
        await w.Execute("Rate:2");
        Press(w, Key.OemCloseBrackets);
        Check(w.RateButton.Content.ToString() == "3×", "Faster hotkey");
        long fast = await advance();
        Check(slow >= 690 && fast < slow / 2, $"Measured GIF speeds {slow} vs {fast} ms");
        // Switch files as soon as a backwards step can start warming frame 2.
        await w.OpenAsync(Path.Combine(Samples, "loop.gif"));
        await w.Execute("StepBack");
        await w.Execute("StepBack");
        string webp = Path.Combine(Samples, "loop.webp");
        await w.OpenAsync(webp);
        await w.Execute("StepBack");
        await w.Execute("StepBack");
        await w.Execute("StepBack");
        var switched = await reader.ReadAsync(Viewer.Core.FileStamp.Inspect(webp), 2, 0);
        ((BitmapSource)w.Picture.Source).CopyPixels(data, switched.Width * 4, 0);
        Check(w.PositionText.Text == "3 / 5" && data.SequenceEqual(switched.Pixels),
            "An in-flight GIF warmup cannot replace the new file's frame");
        foreach (string name in new[] { "loop.avif", "loop.webp", "blend.apng" })
        {
            await w.OpenAsync(Path.Combine(Samples, name));
            await w.Execute("StepBack");
            Check(w.PositionText.Text.Split(' ')[0] == w.PositionText.Text.Split(' ')[2], "Reverse " + name);
            await w.Execute("Step");
            Check(!ReferenceEquals(firstFrame, w.Picture.Source), "Frame cache reset for " + name);
        }
        await w.OpenAsync(Path.Combine(Samples, "silent.mp4"));
        await Until(() => w.Playback.Session?.VoutCount > 0, "Video after animation");
        Check(button.IsVisible && !w.SlowerButton.IsVisible && !w.FasterButton.IsVisible &&
              w.SeekBar.Minimum == 0 && w.SeekBar.Maximum == 1000 &&
              w.RateButton.Content.ToString() == "1×", "Video has bidirectional frame controls and a time slider");
    }

    private static async Task VerifyOrder(MainWindow w)
    {
        bool wrap = ViewerSettings.Load(out _).LoopFolder;
        var input = Path.Combine(Samples, "한글 테스트", "01.jpg");
        await w.OpenAsync(input);
        var seen = new HashSet<string> { w.FileTitle.Text };
        for (int i = 0; i < 3; i++)
        {
            await w.Execute("RandomPhoto");
            Check(seen.Add(w.FileTitle.Text) && w.Picture.Source != null && !w.Playback.Initialized, "Different unvisited photo " + i);
        }
        string last = w.FileTitle.Text;
        Press(w, Key.S);
        await Until(() => w.FileTitle.Text != last && w.Picture.Source != null, "Next random round");
        await w.Execute("Settings");
        var random = Require<CheckBox>(w, "ShufflePhotos");
        var shuffle = Require<CheckBox>(w, "ShuffleSlides");
        var only = Require<CheckBox>(w, "PicturesOnly");
        var interval = Require<TextBox>(w, "SlideSeconds");
        try
        {
            SetCheckBox(w.WrapNavigation, false);
            SetCheckBox(random, true);
            var back = w.FileTitle.Text;
            await w.Execute("Next");
            var forward = w.FileTitle.Text;
            await w.Execute("Previous");
            Check(w.FileTitle.Text == back && back != forward, "Random photo history");
            await w.Execute("Next");
            Check(w.FileTitle.Text == forward, "Forward revisits history");
            SetCheckBox(random, false);
            SetCheckBox(shuffle, true);
            SetCheckBox(only, true);
            interval.Text = "7";
            await Task.Delay(600);
            Check(ViewerSettings.Load(out _).Interval == 7, "Custom slideshow interval persists");
            interval.Text = "1";
            await Task.Delay(550);
            await Capture(w, "slideshow-settings");
            var watch = Stopwatch.StartNew();
            await w.Execute("Slide");
            seen = [w.FileTitle.Text];
            for (int i = 0; i < 3; i++)
            {
                string old = w.FileTitle.Text;
                await Until(() => w.FileTitle.Text != old && w.Picture.Source != null, "Random slide " + i, 3200);
                Check(seen.Add(w.FileTitle.Text) && !w.Playback.Initialized, "Each slide once " + i);
            }
            await Until(() => w.SlideButton.Content.ToString() == "슬라이드쇼 시작", "Single pass stops", 2500);
            Check(watch.ElapsedMilliseconds >= 3600 && seen.Count == 4, "One second slideshow includes every photo");
            SetCheckBox(shuffle, false);
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "03.avif"));
            await w.Execute("Slide");
            await Until(() => w.FileTitle.Text == "05.png", "Skip video in photos-only slideshow", 2400);
            await w.Execute("Slide");
            await Task.Delay(1150);
            Check(w.FileTitle.Text == "05.png" && !w.Playback.Initialized, "Stop removes pending slide");
            SetCheckBox(w.WrapNavigation, true);
            await w.Execute("Slide");
            await Until(() => w.FileTitle.Text == "01.jpg" && w.Picture.Source != null, "Loop back to first slide", 3000);
            Check(w.SlideButton.Content.ToString() == "슬라이드쇼 중지", "Slideshow keeps running across the last file");
            await w.Execute("Slide");
            SetCheckBox(w.WrapNavigation, false);
            string folder = Directory.CreateDirectory(Path.Combine(Reports, "slides-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                string video = Path.Combine(folder, "last.mp4");
                File.Copy(input, Path.Combine(folder, "a.jpg"));
                File.Copy(Path.Combine(Samples, "color", "alpha.heic"), Path.Combine(folder, "b.heic"));
                File.Copy(Path.Combine(Samples, "silent.mp4"), video);
                await w.OpenAsync(video);
                await w.Execute("Slide");
                Check(w.FileTitle.Text == "a.jpg" && w.SlideButton.Content.ToString() == "슬라이드쇼 중지",
                    "Start photos-only slideshow when the last entry is video");
                await Until(() => w.FileTitle.Text == "b.heic", "HEIC in slideshow", 3000);
                await w.Execute("Slide");
                await w.OpenAsync(video);
                SetCheckBox(random, true);
                await w.Execute("Next");
                Check(w.Picture.Source != null && !w.PreviousButton.IsEnabled, "Random photo history excludes video");
                await w.Execute("Previous");
                Check(w.Picture.Source != null && w.FileTitle.Text != "last.mp4", "Going back cannot re-enter excluded video");
                interval.Text = "999";
                await w.Execute("Slide");
                Check(interval.Text == "120", "Clamp slide delay to two minutes");
                await w.Execute("Slide");
                interval.Text = "0";
                await w.Execute("Slide");
                Check(interval.Text == "1", "Clamp slide delay to one second");
                await w.Execute("Slide");
                SetCheckBox(random, false);
                SetCheckBox(only, false);
                SetCheckBox(w.WrapNavigation, true);
                await w.OpenAsync(video);
                await w.Execute("Repeat");
                await Until(() => w.Playback.HasEnded, "End before starting a slideshow");
                await w.Execute("Slide");
                await Until(() => w.FileTitle.Text == "a.jpg" && w.Picture.Source != null,
                    "Slide past already-ended video", 3200);
                await w.Execute("Slide");
                await w.OpenAsync(video);
                await w.Execute("Slide");
                await Until(() => w.Playback.Session?.VoutCount > 0, "Video playing during slides");
                SetCheckBox(only, true);
                await Until(() => w.FileTitle.Text == "a.jpg" && w.Picture.Source != null,
                    "Apply photo-only preference while in video", 1500);
                await w.Execute("Slide");
                Check(w.FileTitle.Text == "a.jpg", "Switching to photo-only immediately skips current video");
            }
            finally
            {
                await w.OpenAsync(input);
                Directory.Delete(folder, true);
            }
        }
        finally
        {
            if (w.SlideButton.Content.ToString() == "슬라이드쇼 중지") await w.Execute("Slide");
            SetCheckBox(random, false);
            SetCheckBox(shuffle, false);
            SetCheckBox(only, false);
            SetCheckBox(w.WrapNavigation, wrap);
            interval.Text = "5";
            await w.Execute("HidePanel");
        }
    }
}
