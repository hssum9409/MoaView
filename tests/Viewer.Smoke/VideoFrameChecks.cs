using System.Windows.Controls;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static int ReadStripes(BitmapSource bitmap)
    {
        var rgb = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var row = new byte[rgb.PixelWidth * 4];
        rgb.CopyPixels(new Int32Rect(0, rgb.PixelHeight / 2, rgb.PixelWidth, 1), row, rgb.PixelWidth * 4, 0);
        int code = 0;
        int width = Math.Min(rgb.PixelWidth, 2 * rgb.PixelHeight);
        int origin = (rgb.PixelWidth - width) / 2;
        for (int i = 0; i < 8; i++)
            if (row[4 * (origin + width * (2 * i + 1) / 16)] > 125) code |= 1 << i;
        return code;
    }

    private static int PaintedStripes(Grid grid)
    {
        grid.UpdateLayout();
        var painted = new RenderTargetBitmap((int)grid.ActualWidth, (int)grid.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        painted.Render(grid);
        return ReadStripes(painted);
    }

    // The numbered demonstration has one tall mark under its current number.
    // Its counter occupies a small part of a mostly static picture.
    private static async Task<int> CounterNumber(VideoPlayback playback)
    {
        var path = Path.Combine(Reports, $"counter-{Guid.NewGuid():N}.png");
        try
        {
            await playback.SaveFrameAsync(path);
            using var stream = File.OpenRead(path);
            var image = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            var rgb = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var row = new byte[960 * 4];
            rgb.CopyPixels(new Int32Rect(0, 445, 960, 1), row, row.Length, 0);
            return Enumerable.Range(0, 96).Single(i => row[(54 + 9 * i) * 4 + 1] > 150) + 1;
        }
        finally { File.Delete(path); }
    }

    private static async Task VerifyNumberedClip(MainWindow w)
    {
        await w.OpenAsync(Path.Combine(Reports, "frames", "counter.mp4"));
        await Until(() => w.Playback.Player is { IsPlaying: true, Time: > 650, VoutCount: > 0 }, "Numbered clip starts");
        await w.Execute("Play");
        await Until(() => w.Playback.Player!.State == VLCState.Paused, "Pause counter");
        await Task.Delay(265);
        int paused = await CounterNumber(w.Playback);
        await w.Execute("StepBack");
        int previous = await CounterNumber(w.Playback);
        await w.Execute("Step");
        int current = await CounterNumber(w.Playback);
        Check(previous == paused - 1 && current == paused, $"Numbered clip goes {paused} → {previous} → {current}");
        await w.Playback.StepAsync(49 - current);
        Check(await CounterNumber(w.Playback) == 49 && w.Playback.DisplayTime == 2000, "Numbered clip reaches frame 49 at two seconds");
        await Capture(w, "0.7.0/frame-numbered");
        var size = new Size(w.Width, w.Height);
        w.Width = w.MinWidth;
        w.Height = w.MinHeight;
        await Capture(w, "0.7.0/frame-minimum");
        Check(w.SeekBar.ActualWidth > 48 && w.StepBackButton.IsVisible && w.RepeatButton.IsVisible,
            $"Minimum window retains both directions, repeat and a {w.SeekBar.ActualWidth:0} px seek bar");
        w.Width = size.Width;
        w.Height = size.Height;
        await w.Execute("Play");
        // The player reports the requested seek time before it paints anything.
        // Wait for the playback clock to advance past that request.
        await Until(() => w.Playback.Player is { IsPlaying: true, VoutCount: > 0, Time: > 2200 }, "Playback resumes from chosen time");
        await w.Execute("Play");
        await Until(() => w.Playback.Player!.State == VLCState.Paused, "Re-pause after resuming");
        await Task.Delay(200);
        int resumed = await CounterNumber(w.Playback);
        Check(resumed is > 49 and < 90, $"Video resumes at the selected scene and advances to {resumed}");
        var budget = w.Playback.FrameTimeout;
        try
        {
            w.Playback.FrameTimeout = TimeSpan.FromMilliseconds(1);
            await w.Execute("StepBack");
            Check(!w.Playback.IsStepping && w.Playback.DisplayedFrame == null && w.ToastText.Text.Contains("프레임을 찾는 시간"),
                "A frame reader timeout leaves the player usable and shows its reason");
        }
        finally { w.Playback.FrameTimeout = budget; }
        await w.Execute("StepBack");
        Check(await CounterNumber(w.Playback) == resumed - 1, "Frame stepping recovers immediately after timeout");
    }

    private static async Task<int> StripeCode(VideoPlayback playback)
    {
        var capture = Path.Combine(Reports, $"step-{Guid.NewGuid():N}.png");
        try
        {
            var player = playback.Player!;
            await playback.SaveFrameAsync(capture);
            using var input = File.OpenRead(capture);
            var frame = new PngBitmapDecoder(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            int code = ReadStripes(frame);
            Console.WriteLine($"Rendered frame {code} at {playback.DisplayTime} ms, native {player.Time} ms, {player.State}");
            return code;
        }
        finally { File.Delete(capture); }
    }

    private static async Task VerifyVideoFrames(MainWindow w)
    {
        string path(string name) => Path.Combine(Reports, "frames", name);
        async Task<int> pause(string name)
        {
            await w.OpenAsync(path(name));
            long start = name.EndsWith(".ts", StringComparison.Ordinal) ? 1050 : 510;
            await Until(() => w.Playback.Player is { IsPlaying: true, VoutCount: > 0 } active && active.Time > start, "Start " + name);
            var p = w.Playback.Player!;
            using var media = p.Media!;
            var track = media.Tracks.First(t => t.TrackType == TrackType.Video).Data.Video;
            Console.WriteLine($"{name} fps={track.FrameRateNum}/{track.FrameRateDen} duration={p.Length}");
            await w.Execute("Play");
            await Until(() => p.State == VLCState.Paused, "Pause for checking actual pixels");
            // A native pause event can precede the last buffered output in a
            // program stream. Establish the baseline from two actual pictures.
            await Task.Delay(120);
            int before = await StripeCode(w.Playback);
            for (int i = 0; i < 12; i++)
            {
                await Task.Delay(95);
                int after = await StripeCode(w.Playback);
                if (before == after) return after;
                before = after;
            }
            throw new TimeoutException("Video did not settle after pause");
        }
        async Task step(VideoPlayback player, Key key, int expected)
        {
            Press(w, key);
            await Until(() => !player.IsStepping, "Frame reader idle");
            Check(player.DisplayedFrame != null, "A decoded frame is available");
            int actual = await StripeCode(player);
            if (player == w.Playback)
            {
                int painted = PaintedStripes(w.MovieArea);
                Check(painted == expected, $"Visible WPF frame {painted}, expected {expected}");
            }
            Check(actual == expected && player.Player!.State == VLCState.Paused, $"{key} renders {expected}, got {actual}, then remains paused");
        }
        foreach (var name in new[] { "frame-dvd.mpg", "frame-ts.ts", "frame-24.mp4", "frame-ntsc.mp4", "frame-25.webm",
                     "frame-60.mkv", "frame-variable.mp4", "frame-av1.mkv", "frame-hevc.m4v", "frame-mpeg4.mov",
                     "frame-mjpeg.avi", "frame-wmv.wmv" })
        {
            int index = await pause(name);
            Check(index is > 2 and < 89, "Known start frame");
            await step(w.Playback, Key.OemComma, index - 1);
            await step(w.Playback, Key.OemPeriod, index);
            await step(w.Playback, Key.OemPeriod, index + 1);
            await step(w.Playback, Key.OemComma, index);
            await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => w.Execute("Step")));
            Check(await StripeCode(w.Playback) == index + 5, "Five quick steps accumulate");
            await Task.WhenAll(Enumerable.Range(0, 7).Select(_ => w.Execute("StepBack")));
            Check(await StripeCode(w.Playback) == index - 2, "Seven quick reverse steps accumulate");
            await w.Execute("Play");
            await Until(() => w.Playback.Player!.IsPlaying, "Play after stepping");
            Check(w.Playback.DisplayedFrame == null, "Resume switches back to the video output");
            Press(w, Key.OemComma);
            await Until(() => w.Playback.Player!.State == VLCState.Paused && !w.Playback.IsStepping, "Step from playing pauses the movie");
            Check(w.Playback.DisplayedFrame != null, "Step while playing resolves to a visible frame");
            Check(w.StepBackButton.IsVisible && w.SeekBar.Maximum == 1000, "Video exposes previous frame and time seek together");
        }
        await VerifyNumberedClip(w);
        await w.OpenAsync(Path.Combine(Samples, "rotation.mp4"));
        await Until(() => w.Playback.Player is { IsPlaying: true, Time: > 300 }, "Rotated clip starts");
        await w.Execute("StepBack");
        Check(w.Playback.DisplayedFrame is { PixelWidth: 360, PixelHeight: 640 }, "Stepped frame respects movie rotation");
        await pause("frame-24.mp4");
        w.SeekBar.Value = 250;
        await Task.Delay(380);
        var current = await StripeCode(w.Playback);
        await step(w.Playback, Key.OemPeriod, current + 1);
        w.SeekBar.Value = 0;
        await Task.Delay(420);
        await step(w.Playback, Key.OemComma, 0);
        await step(w.Playback, Key.OemPeriod, 1);
        await Capture(w, "0.7.0/frame-controls");
        await w.Playback.StepAsync(120);
        Check(await StripeCode(w.Playback) == 95, "Last frame clamps at end");
        await step(w.Playback, Key.OemPeriod, 95);
        await step(w.Playback, Key.OemComma, 94);
        await w.Execute("Back5");
        Check(w.Playback.DisplayedFrame == null, "Ordinary seek clears the stepped image");
        await w.Execute("Split2");
        var split = (SplitView)w.Workspace!;
        var a = split.Panes[0];
        await a.Open(path("frame-ntsc.mp4"));
        await Until(() => a.Video.Player is { IsPlaying: true, VoutCount: > 0 }, "Other pane plays independently");
        var b = split.Panes[1];
        split.Activate(b);
        await b.Open(path("frame-24.mp4"));
        await Until(() => b.Video.Player is { IsPlaying: true, VoutCount: > 0, Time: > 350 }, "Video frame pane");
        await b.Command("Play");
        await Until(() => b.Video.Player!.State == VLCState.Paused, "Pause selected movie");
        await Task.Delay(160);
        current = await StripeCode(b.Video);
        await step(b.Video, Key.OemComma, current - 1);
        await step(b.Video, Key.OemPeriod, current);
        Check(PaintedStripes(b.Movie) == current && a.Video.Player?.IsPlaying == true, "Only the active pane pauses and paints a still");
        await w.Execute("Escape");
        await pause("frame-24.mp4");
        var pending = w.Playback.StepAsync(-1);
        await w.OpenAsync(Path.Combine(Samples, "reference.jpg"));
        await pending;
        Check(!w.Playback.IsStepping && w.Playback.DisplayedFrame == null && !w.MovieArea.IsVisible && w.Picture.Source != null,
            "Switching files cancels pending frames");
    }
}
