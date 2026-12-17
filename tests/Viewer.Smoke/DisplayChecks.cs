using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint h, int attribute, ref int value, int size);
    [DllImport("user32")]
    private static extern bool SetWindowPos(nint h, nint z, int x, int y, int w, int height, uint flags);
    [DllImport("user32")]
    private static extern bool GetWindowRect(nint h, out DesktopBounds rect);
    [DllImport("user32")]
    private static extern uint GetDpiForWindow(nint h);

    private static async Task VerifyDisplays(MainWindow w)
    {
        Point? pointer = null;
        w.PointerOverride = () => pointer;
        bool compact = w.UseCompact.IsChecked == true;
        bool autoHide = w.AutoHideFull.IsChecked == true;
        SetCheckBox(w.UseCompact, false);
        SetCheckBox(w.AutoHideFull, true);
        var hwnd = new WindowInteropHelper(w).Handle;
        // Keep this process' own window out of the user's workspace while exercising
        // the actual monitor coordinates. No changes to system DPI, HDR or profiles.
        int cloak = 1;
        Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(hwnd, 13, ref cloak, sizeof(int)));
        w.ConfigureAuxiliary = child => child.SourceInitialized += (_, _) =>
            Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(new WindowInteropHelper(child).Handle, 13, ref cloak, sizeof(int)));
        var monitors = new List<DesktopDisplay>();
        for (int i = 0; i < 32 && DesktopDisplay.Query(0, i) is { } output; i++)
        {
            monitors.Add(output);
            Console.WriteLine($"{output.Device} {output.Bounds} dpi={output.Dpi} bpc={output.Bits} main={output.Primary} " +
                $"advancedSupported={output.AdvancedSupported} advancedEnabled={output.AdvancedEnabled} HDR={output.HdrActive} ICC={Path.GetFileName(output.Profile)}");
        }
        Check(monitors.Count >= 2 && monitors.Select(m => m.Device).Distinct().Count() == monitors.Count, "Multiple active monitors");
        DesktopBounds Bounds() => GetWindowRect(hwnd, out var rect) ? rect : throw new InvalidOperationException();
        void CheckWorkArea(DesktopDisplay output)
        {
            w.UpdateLayout();
            Point first = w.Root.PointToScreen(new());
            Point last = w.Toolbar.PointToScreen(new(w.Toolbar.ActualWidth, w.Toolbar.ActualHeight));
            var work = output.Work;
            Console.WriteLine($"Max {output.Device} window {Bounds()} work {work} content {first} – {last}");
            Check(w.Toolbar.IsVisible && Math.Abs(first.X - work.Left) < .9 && Math.Abs(first.Y - work.Top) < .9 &&
                Math.Abs(last.X - work.Right) < .9 && Math.Abs(last.Y - work.Bottom) < .9, "Maximized title and bottom controls fit the exact work area");
        }
        void CheckFit()
        {
            w.UpdateLayout();
            var stage = w.Stage.RenderSize;
            var picture = w.Paper.RenderTransform.TransformBounds(new Rect(0, 0, w.Paper.Width, w.Paper.Height));
            Console.WriteLine($"Fit in {stage} = {picture}");
            Check(picture.Left >= -.51 && picture.Top >= -.51 && picture.Right <= stage.Width + .51 &&
                picture.Bottom <= stage.Height + .51 &&
                (Math.Abs(picture.Width - stage.Width) <= .51 || Math.Abs(picture.Height - stage.Height) <= .51),
                "Photo is fully visible and fills at least one axis in Fit");
        }
        async Task Move(DesktopDisplay output)
        {
            Check(SetWindowPos(hwnd, 1, output.Work.Left + 38, output.Work.Top + 46,
                Math.Min(output.Work.Width - 64, 900), Math.Min(output.Work.Height - 70, 610), 0x10), "Place window");
            await Until(() => w.CurrentDisplay?.Device == output.Device, "Detect monitor change");
            await Task.Delay(210);
            w.UpdateLayout();
            Check(w.CurrentDisplay == output && DesktopDisplay.Query(DesktopDisplay.Nearest(hwnd)) == output &&
                GetDpiForWindow(hwnd) == output.Dpi, $"Window on {output.Device} at {output.Dpi} dpi");
        }
        async Task FullScreen(DesktopDisplay output, bool video)
        {
            var before = Bounds();
            await w.Execute("Full");
            await Task.Delay(230);
            w.UpdateLayout();
            var full = Bounds();
            Console.WriteLine($"Full {output.Device} {(video ? "video" : "photo")} {full}");
            Check(full == output.Bounds && !w.TitleBar.IsVisible && !w.FullBarVisible && !w.Toolbar.IsVisible &&
                w.CurrentDisplay == output, "Full screen covers chosen monitor with controls hidden");
            Size area = w.Stage.RenderSize;
            pointer = new Point(120, w.Root.ActualHeight - 3);
            w.TrackPointer();
            w.UpdateLayout();
            Check(w.FullBarVisible && w.Toolbar.IsVisible && w.Stage.RenderSize == area && w.Toolbar.ActualWidth == w.Root.ActualWidth,
                "Bottom hover opens full controls without reducing photo or video area");
            if (video)
                Check(w.MovieArea.IsVisible && w.Transport.IsVisible && w.Playback.Player?.VoutCount > 0, "Video output in fullscreen");
            pointer = new Point(120, w.Root.ActualHeight / 2);
            w.TrackPointer();
            await Until(() => !w.Toolbar.IsVisible, "Dismiss WPF popup", 500);
            Check(!w.FullBarVisible && !w.Toolbar.IsVisible && area == w.Stage.RenderSize, "Move away to hide the toolbar");
            await w.Execute("Escape");
            await Task.Delay(230);
            w.UpdateLayout();
            Console.WriteLine($"Restore expected {before} actual {Bounds()}");
            Check(Bounds() == before && w.WindowState == WindowState.Normal && w.TitleBar.IsVisible &&
                w.CurrentDisplay == output, "Escape restores original bounds and display");
        }
        await w.OpenAsync(Path.Combine(Samples, "color", "pq.heic"));
        foreach (var screen in monitors.OrderBy(m => !m.Primary))
        {
            await Move(screen);
            await w.Execute("Actual");
            var m = w.Paper.RenderTransform.Value;
            Check(Math.Abs(m.M11 * VisualTreeHelper.GetDpi(w).DpiScaleX - 1) < .0001 && screen.HdrActive == w.HdrPresented,
                "Physical 1:1 and correct HDR/SDR choice");
            await FullScreen(screen, false);
            var normal = Bounds();
            w.WindowState = WindowState.Maximized;
            await Task.Delay(220);
            var maximized = Bounds();
            CheckWorkArea(screen);
            SetCheckBox(w.UseCompact, true);
            w.UpdateLayout();
            w.TrackPointer();
            Check(w.MiniVisible && !w.Toolbar.IsVisible && w.MiniBar.ActualWidth < 300 && w.MiniBar.ActualHeight <= 46,
                "Compact controls at bottom left instead of a reserved toolbar");
            var miniOrigin = w.MiniBar.PointToScreen(new());
            var relative = w.Root.PointFromScreen(miniOrigin);
            Check(Math.Abs(relative.X - 12) <= 1 && Math.Abs(relative.Y + w.MiniBar.ActualHeight - w.Root.ActualHeight + 12) <= 1,
                "Compact controls stay inside work area");
            pointer = new Point(116, w.Root.ActualHeight - 24);
            w.MiniMore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, w.MiniMore));
            Check(w.FullBarVisible && !w.MiniVisible, "Expand essential controls");
            pointer = new Point(260, 215);
            w.TrackPointer();
            Check(!w.FullBarVisible && w.MiniVisible, "Collapse back to essential controls");
            SetCheckBox(w.UseCompact, false);
            CheckWorkArea(screen);
            await w.Execute("Fit");
            CheckFit();
            await w.Execute("Full");
            await Task.Delay(220);
            Check(Bounds() == screen.Bounds && !w.TitleBar.IsVisible, "Enter fullscreen from maximized on same monitor");
            CheckFit();
            SetCheckBox(w.UseCompact, true);
            Check(!w.MiniVisible, "Compact bar also auto-hides in fullscreen");
            pointer = new Point(w.Root.ActualWidth - 9, w.Root.ActualHeight - 3);
            w.TrackPointer();
            Check(w.MiniVisible, "Approach anywhere along bottom edge");
            pointer = null;
            SetCheckBox(w.AutoHideFull, false);
            Check(w.MiniVisible, "Can keep fullscreen compact controls visible");
            SetCheckBox(w.AutoHideFull, true);
            SetCheckBox(w.UseCompact, false);
            CheckFit();
            await w.Execute("Escape");
            await Task.Delay(220);
            Check(w.WindowState == WindowState.Maximized && w.TitleBar.IsVisible && Bounds() == maximized,
                "Return to maximized work area");
            CheckWorkArea(screen);
            CheckFit();
            w.WindowState = WindowState.Normal;
            await Task.Delay(220);
            Check(Bounds() == normal, "Restore after maximized fullscreen");
            CheckFit();
        }
        int beforePcm = _audio;
        await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "04.mp4"));
        await Until(() => w.Playback.Player?.VoutCount > 0 && _audio > beforePcm, "Video and PCM");
        await w.Execute("Rate:0.5");
        foreach (var screen in monitors.OrderBy(m => m.Primary))
        {
            int audio = _audio;
            var time = w.Playback.Player!.Time;
            await Move(screen);
            await FullScreen(screen, true);
            await Until(() => _audio > audio && w.Playback.Player.Time > time, "Playback advances after monitor switch", 2200);
            Check(w.Playback.Player.IsPlaying && w.Playback.Player.VoutCount > 0, "Continuous audio and video while changing monitors");
        }
        await w.OpenAsync(Path.Combine(Samples, "color", "alpha.heic"));
        Check(w.Picture.Source != null && !w.MovieArea.IsVisible, "Resume photo after multi-monitor playback");
        await Move(monitors.First(m => m.Primary));
        await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "03.avif"));
        var original = Bounds();
        await w.Execute("Present");
        await Task.Delay(350);
        Check(Bounds() == monitors.First(m => !m.Primary).Bounds && !w.TitleBar.IsVisible && !w.Toolbar.IsVisible,
            "Presentation projects the current photo on the second screen");
        await w.Execute("Escape");
        await Task.Delay(280);
        Check(Bounds() == original, "Presentation returns to the original monitor");
        var saved = ViewerSettings.Load(out _);
        SetCheckBox(w.ShuffleSlides, false);
        SetCheckBox(w.PicturesOnly, false);
        SetCheckBox(w.WaitForVideoEnd, false);
        w.SlideSeconds.Text = "5";
        await w.Execute("Sort:Name");
        await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "02.webp"));
        await w.Execute("Maximize");
        await Task.Delay(180);
        await w.Execute("Present");
        var desk = w.Presenter ?? throw new InvalidOperationException("Presenter missing");
        await w.Execute("Slide");
        await Until(() => desk.Upcoming.Source != null && desk.Remaining.Text.Contains("남음"), "Next photo and slide time");
        Check(desk.NowName.Text == "02.webp" && desk.NextName.Text == "03.avif" && desk.Current.Source != null &&
            DesktopDisplay.Query(DesktopDisplay.Nearest(new WindowInteropHelper(desk).Handle))?.Primary == true,
            "Presenter stays on primary with current and upcoming files and a countdown");
        await CaptureElement(desk.Controls, "0.6.0/presenter");
        await w.Execute("Next");
        desk.Run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, desk.Run));
        await Until(() => desk.NextVideo.Text.Contains("동영상"), "Video next");
        await w.Execute("Next");
        await Until(() => w.Playback.Player?.VoutCount > 0 && desk.Mute.IsEnabled, "Projected movie");
        desk.Mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, desk.Mute));
        await Until(() => desk.Mute.Content.ToString() == "소리 켜기", "Muted from controller");
        Check(w.MovieArea.IsVisible && !w.Toolbar.IsVisible && w.Playback.Player!.IsPlaying, "Full bleed video controlled from presenter");
        await w.Execute("Slide");
        w.ValidatePresentation([monitors.First(m => m.Primary)]);
        await Task.Delay(320);
        Check(w.Presenter == null && w.WindowState == WindowState.Maximized && w.Toolbar.IsVisible &&
            w.SlideButton.Content.ToString() == "슬라이드쇼 시작" && w.Playback.Player?.IsPlaying == false,
            "Simulated disconnect closes presenter and stops playback");
        CheckWorkArea(monitors.First(m => m.Primary));
        w.SlideSeconds.Text = saved.Interval.ToString();
        SetCheckBox(w.ShuffleSlides, saved.ShuffleSlides);
        SetCheckBox(w.PicturesOnly, saved.PicturesOnly);
        SetCheckBox(w.WaitForVideoEnd, saved.WaitForVideoEnd);
        await w.Execute("Sort:" + saved.Sort);
        SetCheckBox(w.UseCompact, compact);
        SetCheckBox(w.AutoHideFull, autoHide);
    }

    private static async Task VerifyColor(MainWindow w)
    {
        static string Panel(MainWindow window) =>
            string.Join(" ", window.InfoRows.Children.OfType<TextBlock>().Select(t => t.Text));
        await w.OpenAsync(Path.Combine(Samples, "color", "pq.heic"));
        await w.Execute("Info");
        Check(Panel(w).Contains("BT.2020 · PQ") && Panel(w).Contains("내장 HEIC"), "HEIC color description");
        await Until(() => Panel(w).Contains("화면 "), "Monitor label");
        Check(Panel(w).Contains("HDR → SDR") || Panel(w).Contains("HDR · scRGB"), "Current HDR output mode");
        await Capture(w, "heic-color");
        await w.Execute("Settings");
        Check(Require<CheckBox>(w, "AutoHdr").IsChecked == true && Require<CheckBox>(w, "MonitorIcc").IsChecked == true,
            "HDR and monitor profiles enabled by default");
        await w.Execute("Info");
        await w.OpenAsync(Path.Combine(Samples, "color", "linear.jpg"));
        Check(Panel(w).Contains("ICC → sRGB"), "WIC source profile visible");
        var screen = w.CurrentDisplay!;
        var target = screen with { Profile = Path.Combine(Samples, "color", "linear.icc"), AdvancedEnabled = false, HdrActive = false };
        w.ApplyDisplay(target);
        await Until(() => Panel(w).Contains("linear.icc"), "Simulated custom monitor");
        int Red()
        {
            var pixel = new byte[4];
            ((BitmapSource)w.Picture.Source).CopyPixels(new Int32Rect(40, 22, 1, 1), pixel, 4, 0);
            return pixel[2];
        }
        Check(Red() is >= 124 and <= 132, "Source ICC and test monitor ICC round trip");
        SetCheckBox(w.MonitorIcc, false);
        Check(Red() is >= 183 and <= 194, "Disable monitor ICC immediately");
        SetCheckBox(w.MonitorIcc, true);
        w.ApplyDisplay(target with { AdvancedEnabled = true });
        await Task.Delay(90);
        Check(Red() is >= 183 and <= 194, "Advanced Color bypasses stale and double monitor conversion");
        await w.OpenAsync(Path.Combine(Samples, "color", "hlg.avif"));
        w.ApplyDisplay(target with { AdvancedEnabled = true, HdrActive = true });
        Check(w.HdrPresented && Panel(w).Contains("HDR · scRGB"), "Simulated HDR monitor selects real DXGI path");
        await w.Execute("Rotate");
        await w.Execute("Larger");
        Check(w.HdrPresented, "HDR surface survives rotation and zoom");
        SetCheckBox(w.AutoHdr, false);
        Check(!w.HdrPresented && Panel(w).Contains("HDR → SDR"), "Disable HDR without reopening");
        SetCheckBox(w.AutoHdr, true);
        Check(w.HdrPresented, "Re-enable HDR without reopening");
        w.ApplyDisplay(target);
        Check(!w.HdrPresented && Panel(w).Contains("HDR → SDR"), "Moving to simulated SDR removes DXGI overlay");
        w.ApplyDisplay(screen);
        await w.OpenAsync(Path.Combine(Samples, "color", "plain.heic"));
        Check(!w.HdrPresented && !Panel(w).Contains("HLG"), "SDR file discards old transfer metadata");
        await w.Execute("HidePanel");
        string large = Path.Combine(Samples, "4000x3000.heic");
        if (File.Exists(large))
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await w.OpenAsync(large);
            Check(w.Picture.Source is BitmapSource { PixelWidth: > 0 and < 4000 },
                $"12 MP HEIC preview {watch.ElapsedMilliseconds} ms");
            watch.Restart();
            await w.Execute("Actual");
            await Until(() => w.Picture.Source is BitmapSource { PixelWidth: 4000, PixelHeight: 3000 },
                "12 MP HEIC detail", 15000);
            Check(w.ZoomButton.Content.ToString() == "100%", $"HEIC 4000 x 3000 at 1:1 {watch.ElapsedMilliseconds} ms");
        }
    }

    private static async Task VerifySurface(MainWindow w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        using var worker = new DecoderClient();
        using var surface = new HdrSurface(hwnd);
        var sample = new ushort[4];
        foreach (var file in new[] { "pq.heic", "pq.avif", "pq.png", "hlg.heic", "hlg.avif", "hlg-limited.png" })
        {
            var f = await worker.ReadAsync(FileStamp.Inspect(Path.Combine(Samples, "color", file)), 0, 0, includeHdr: true);
            Check(f.ScRgb != null, $"FP16 source {file}");
            // Center on the top quarter of the gradient. Read the actual rendered pixel.
            var box = new DesktopBounds(0, 0, 96, 64);
            surface.Draw(f.ScRgb!, f.Width, f.Height, box, new Matrix(1, 0, 0, 1, -120, 0), true, sample);
            float red = (float)BitConverter.UInt16BitsToHalf(sample[0]);
            float alpha = (float)BitConverter.UInt16BitsToHalf(sample[3]);
            Console.WriteLine($"GPU {file} RGBA16F linear R={red:F4} A={alpha:F4}");
            Check(red > (file.StartsWith("pq") ? 10 : 2.3) && alpha == 1, "Swap chain preserves extended luminance");
            surface.Draw(f.ScRgb!, f.Width, f.Height, new DesktopBounds(7, 5, 139, 103),
                new Matrix(0, -1, 1, 0, 0, 64), false, sample);
            Check((float)BitConverter.UInt16BitsToHalf(sample[0]) < .01f, "Rotated and resized black sample");
        }
        var source = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 188, 188, 188, 255 }, 4);
        var profile = Path.Combine(Samples, "color", "linear.icc");
        var result = DesktopDisplay.ToProfile(source, profile);
        var pixel = new byte[4];
        result?.CopyPixels(pixel, 4, 0);
        Check(pixel[2] is >= 124 and <= 132 && pixel[3] == 255, $"Monitor ICC output {pixel[2]}");
        Check(DesktopDisplay.ToProfile(source, Path.Combine(Samples, "color", "bad-icc.webp")) == null, "Invalid display ICC falls back");
    }
}
