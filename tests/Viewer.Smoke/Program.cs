using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Viewer.App;
using VlcPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static readonly string Samples = Path.GetFullPath("artifacts/samples");
    private static readonly string Reports = Path.GetFullPath("artifacts/checks");
    private static int _audio, _nonSilent;
    private static int _result = 1;

    [STAThread]
    private static int Main(string[] args)
    {
        return args is ["--controller-focus" or "--media-keys", ..]
            ? RunOnFocusDesktop(args[0], args.ElementAtOrDefault(1)) : Run(args);
    }

    private static int Run(string[] args)
    {
        // A hidden Windows process can inherit the OEM code page instead of
        // the caller's UTF-8 console. Keep Korean paths and messages intact.
        if (Console.IsOutputRedirected) Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        if (args is ["--setup-data"]) return VerifySetupData();
        if (args is ["--ebook-samples", var destination]) return WriteReadingSamples(destination);
        if (args is ["--update-feed"]) return VerifyUpdateFeed().GetAwaiter().GetResult();
        var update = args is ["--update-ui", var setup, "now" or "exit"] ? new UpdateFixture(setup) : null;
        if (args is ["--install-playback"] or ["--disable-playback"]) return SwitchPlayback(args[0]);
        if (args is ["--shell-associations", var exe]) return VerifyShellRegistration(exe);
        bool measure = args.Length == 1 && args[0].StartsWith("--startup=", StringComparison.Ordinal);
        long start = measure ? long.Parse(args[0][10..]) : 0;
        string? initialFile = args switch
        {
            ["--track"] => Path.Combine(Reports, "music", "02 산책.mp3"),
            ["--initial"] => Path.Combine(Samples, "한글 테스트", "01.jpg"),
            ["--initial-broken"] => Path.Combine(Samples, "broken.avif"),
            ["--early-close"] => Path.Combine(Samples, "4000x3000.avif"),
            _ when measure => Path.Combine(Samples, "4000x3000.jpg"),
            _ => null
        };
        var first = MainWindow.StartupPhoto.Begin(initialFile);
        if (args is ["--cache", var root])
        {
            string lib = Path.GetFullPath(Path.Combine(root, "libvlc", "win-x64"));
            LibVLCSharp.Shared.Core.Initialize(lib);
            using var engine = new LibVLCSharp.Shared.LibVLC("--reset-plugins-cache", "--quiet");
            Console.WriteLine("Generated " + Path.Combine(lib, "plugins", "plugins.dat"));
            return File.Exists(Path.Combine(lib, "plugins", "plugins.dat")) ? 0 : 1;
        }
        Directory.CreateDirectory(Reports);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/MoaView;component/Theme.xaml") });
        if (args is ["--icon"])
        {
            WriteIcon((DrawingImage)app.FindResource("Mark"));
            return 0;
        }
        app.DispatcherUnhandledException += (_, e) => { Console.Error.WriteLine(e.Exception); e.Handled = true; app.Shutdown(1); };
        app.Startup += async (_, _) =>
        {
            MainWindow? window = null;
            bool? priorSound = null;
            try
            {
                window = new MainWindow(initialFile, first)
                {
                    UpdateClient = update == null ? null : update.CreateClient,
                    CurrentVersion = update == null ? typeof(MainWindow).Assembly.GetName().Version! : new Version(0, 0, 0),
                    WebImportEnabled = args is ["--web-fixtures"],
                    // Synthesized PreviewKeyDown must not inherit a physical Ctrl/Alt key from the desktop.
                    ReadModifiers = static () => ModifierKeys.None,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = args is ["--controller-focus" or "--media-keys"] ? 20 : -16000,
                    Top = 50,
                    ShowActivated = args is ["--controller-focus" or "--media-keys"],
                    ShowInTaskbar = false,
                    Width = 1100,
                    Height = 720
                };
                window.Playback.ConfiguringAudio += CaptureAudio;
                long firstFrame = 0;
                if (measure)
                {
                    window.ContentRendered += (_, _) =>
                    {
                        if (firstFrame == 0 && window.Content is Image { Source: BitmapSource, ActualWidth: > 0 })
                            firstFrame = Stopwatch.GetTimestamp();
                    };
                }
                window.Show();
                // Tests measuring PCM need an active track. Audio never leaves CaptureAudio.
                if (measure || args is ["--media"] or ["--bench", _] or ["--displays"] or [] ||
                    (args.Length == 1 && int.TryParse(args[0], out _)))
                {
                    await Until(() => window.StartWithSound != null, "Playback controls ready");
                    priorSound = window.StartWithSound.IsChecked;
                    SetCheckBox(window.StartWithSound, true);
                }
                if (measure)
                    await MeasureStartup(window, start, () => firstFrame);
                else if (update != null) await VerifyUpdateUi(window, update, args[2] == "now");
                else if (args is ["--installed-ui"]) await VerifyInstalledUi(window);
                else if (args is ["--installed-background"]) await VerifyBackgroundMedia(window);
                else if (args is ["--public-windows"] or ["--public-extended"]) await VerifyPublic(window, args[0] == "--public-windows");
                else if (args is ["--initial"]) await VerifyFirstPhoto(window);
                else if (args is ["--initial-broken"])
                {
                    await Until(() => window.ErrorView?.IsVisible == true, "Error on command-line AVIF");
                    await window.OpenAsync(Path.Combine(Samples, "한글 테스트", "02.webp"));
                    Check(window.Picture.Source != null && !window.ErrorView.IsVisible, "Broken first file recovers to WebP");
                }
                else if (args is ["--early-close"]) Check(!window.Playback.Initialized, "Close during startup");
                else if (args is ["--library"]) await VerifyLibrary(window);
                else if (args is ["--controller-focus"]) await VerifyControllerFocus(window);
                else if (args is ["--media-keys"]) await VerifyMediaKeys(window);
                else if (args is ["--folders"]) await VerifyFolders(window);
                else if (args is ["--split"]) await VerifySplit(window);
                else if (args is ["--music"]) await VerifyMusic(window);
                else if (args is ["--track"]) await VerifyTrack(window);
                else if (args is ["--track-art", var folder]) await VerifyEmbeddedArt(window, folder);
                else if (args is ["--web"]) await VerifyPasteOffline(window);
                else if (args is ["--raw"]) await VerifyRaw(window);
                else if (args is ["--camera-raw"]) await VerifyCameraFiles();
                else if (args is ["--repeat-defaults"]) await VerifyRepeatDefaults(window);
                else if (args is ["--video-frames"]) await VerifyVideoFrames(window);
                else if (args is ["--counter"]) await VerifyNumberedClip(window);
                else if (args is ["--web-fixtures"]) await VerifyWeb(window);
                else if (args is ["--organize"]) await VerifyOrganizer(window);
                else if (args is ["--books"]) await VerifyBooks(window);
                else if (args is ["--ebooks"]) await VerifyEbooks(window);
                else if (args is ["--pdf-scroll"]) await VerifyPdfScrolling(window);
                else if (args is ["--photos"]) await VerifyPhotoTools(window);
                else if (args is ["--associations"]) await VerifyAssociations(window);
                else if (args is ["--association-audit"]) await VerifyAssociationStatus(window);
                else if (args is ["--media"]) await VerifyPlayback(window);
                else if (args is ["--frames"]) await VerifyFrames(window);
                else if (args is ["--timing"]) await VerifyTiming(window);
                else if (args is ["--order"]) await VerifyOrder(window);
                else if (args is ["--surface"]) await VerifySurface(window);
                else if (args is ["--color"]) await VerifyColor(window);
                else if (args is ["--displays"]) await VerifyDisplays(window);
                else if (args is ["--performance", var inputs, var task, var runs])
                    await MeasurePerformance(window, inputs, task, int.Parse(runs));
                else if (args is ["--bench", var count]) await Bench(window, int.Parse(count));
                else if (args is ["--soak", var duration]) await Soak(window, int.Parse(duration));
                else if (args is ["--soak-gif", var seconds]) await Soak(window, int.Parse(seconds), gif: true);
                else await Verify(window, args.Length > 0 ? int.Parse(args[0]) : 2);
                _result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally
            {
                if (window is { IsVisible: true })
                {
                    if (priorSound.HasValue) SetCheckBox(window.StartWithSound, priorSound.Value);
                    var done = new TaskCompletionSource();
                    window.Closed += (_, _) => done.TrySetResult();
                    window.Close();
                    if (await Task.WhenAny(done.Task, Task.Delay(5000)) != done.Task) { _result = 1; Console.WriteLine("Close timeout"); }
                }
                app.Shutdown(_result);
            }
        };
        return app.Run();
    }

    private static void WriteIcon(DrawingImage mark)
    {
        // Reuse the original vector artwork from Theme.xaml for Windows Explorer.
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        using var file = File.Create("src/Viewer.App/MoaView.ico");
        using var writer = new BinaryWriter(file);
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        var parts = new List<byte[]>();
        foreach (var size in sizes)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawImage(mark, new Rect(0, 0, size, size));
            var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            var bytes = buffer.ToArray();
            writer.Write((byte)size); writer.Write((byte)size); writer.Write((ushort)0);
            writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(bytes.Length); writer.Write(offset);
            parts.Add(bytes);
            offset += bytes.Length;
        }
        foreach (var part in parts) writer.Write(part);
    }

    private static void CaptureAudio(VlcPlayer player)
    {
        // Observe actual PCM delivery without sending sound to the user's speakers.
        player.SetAudioFormat("S16N", 44100, 2);
        player.SetAudioCallbacks((_, samples, count, _) =>
        {
            Interlocked.Increment(ref _audio);
            for (int i = 0; i < Math.Min(256, count); i++)
                if (Marshal.ReadInt16(samples, 2 * i) != 0) { Interlocked.Increment(ref _nonSilent); break; }
        }, null, null, null, null);
    }

    private static void Check(bool ok, string operation)
    {
        if (!ok) throw new InvalidOperationException("Failed: " + operation);
        Console.WriteLine("PASS  " + operation);
    }
    private static async Task Until(Func<bool> condition, string message, int timeout = 8000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > timeout) throw new TimeoutException(message);
            await Task.Delay(25);
        }
    }
    private static Task Capture(MainWindow w, string name) => CaptureElement(w.Root, name);

    private static async Task CaptureElement(FrameworkElement visual, string name)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(90);
        visual.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var output = new PngBitmapEncoder();
        output.Frames.Add(BitmapFrame.Create(bmp));
        if (Viewer.Core.PlaybackComponents.PublicBuild)
            name = Path.Combine("public-exe", Viewer.Core.PlaybackComponents.Windows ? "windows" : "extended", name);
        string path = Path.Combine(Reports, name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        output.Save(file);
    }

    private static async Task Verify(MainWindow w, int loops)
    {
        string sample(string file) => Path.Combine(Samples, file);
        string mixed = sample("한글 테스트");
        await Capture(w, "welcome");
        Check(w.Welcome.IsVisible, "Welcome surface");
        var sw = Stopwatch.StartNew();
        await w.OpenAsync(Path.Combine(mixed, "01.jpg"));
        Console.WriteLine($"First JPEG with worker startup {sw.ElapsedMilliseconds} ms");
        Check(w.Picture.Source != null && w.Counter.Text.Contains('5'), "Korean path, JPEG and folder enumeration " + w.ErrorText.Text);
        Check(!w.Playback.Initialized, "No video engine during photo browsing");
        await w.Execute("Actual");
        await w.Execute("Larger");
        Check(w.ZoomButton.Content.ToString() == "125%", "Zoom from original");
        await w.Execute("Fit");
        await Capture(w, "photo");
        await w.Navigate(1);
        Check(w.ImageStats.Text.Contains("WebP"), "WebP opened");
        await w.Navigate(1);
        Check(w.ImageStats.Text.Contains("AVIF"), "AVIF opened");
        await w.Execute("Info");
        await Capture(w, "metadata");
        await w.Execute("HidePanel");
        void Photo(string name, string type)
        {
            if (w.FileTitle.Text != name || !w.ImageStats.Text.Contains(type) ||
                w.Picture.Source == null || w.Playback.Player != null || w.MovieArea.IsVisible)
                throw new InvalidOperationException("Wrong active item at " + name);
        }
        int before = _audio;
        for (int i = 0; i < loops; i++)
        {
            sw.Restart();
            await w.Navigate(1);
            await Until(() => w.Playback.Player?.VoutCount > 0 && _audio > before, "No output: " + w.ErrorText.Text);
            if (i == 0)
            {
                Console.WriteLine($"First video with engine startup {sw.ElapsedMilliseconds} ms");
                await Until(() => w.Playback.Player?.Time >= 250, "video clock");
                var p = w.Playback.Player!;
                string shot = Path.Combine(Reports, "native-frame.png");
                if (File.Exists(shot)) File.Delete(shot);
                Check(p.TakeSnapshot(0, shot, 0, 0), "Snapshot requested");
                await Until(() => File.Exists(shot) && new FileInfo(shot).Length > 64, "No rendered frame");
                await w.Execute("Play");
                await Until(() => !p.IsPlaying, "pause");
                await w.Execute("Play");
                await Until(() => p.IsPlaying, "resume");
                w.SeekBar.Value = 430;
                await Until(() => p.Time >= 1800 && p.Time < 4000, "seek to 43 percent");
                Check(p.Time >= 1800, "Seek to middle");
                await w.Execute("Rate");
                Check(Math.Abs(p.Rate - 1.25f) < 0.01, "Rate change");
                int silentBefore = Volatile.Read(ref _nonSilent);
                if (w.StartWithSound.IsChecked != true) await w.Execute("Mute");
                await Until(() => Volatile.Read(ref _nonSilent) > silentBefore, "Audio after unmute");
                await w.Execute("Mute");
                await w.Execute("Info");
                await Capture(w, "player-controls");
                await w.Execute("HidePanel");
            }
            await w.Navigate(1);
            int stopped = _audio;
            await Task.Delay(80);
            if (stopped != _audio || w.Playback.Player != null || w.Picture.Source == null || !w.ImageStats.Text.Contains("PNG"))
                throw new InvalidOperationException("Stale session after movie at " + i);
            using (var handle = File.Open(Path.Combine(mixed, "04.mp4"), FileMode.Open, FileAccess.Read, FileShare.None)) { }
            Photo("05.png", "PNG");
            before = stopped;
            await w.Navigate(-1);
            await Until(() => w.Playback.Player?.VoutCount > 0 && _audio > before, "Reverse video output");
            await w.Execute("Mute");
            await w.Navigate(-1);
            before = _audio;
            await Task.Delay(80);
            Photo("03.avif", "AVIF");
            if (_audio != before) throw new InvalidOperationException("Reverse audio still active");
            using (var handle = File.Open(Path.Combine(mixed, "04.mp4"), FileMode.Open, FileAccess.Read, FileShare.None)) { }
            await w.Navigate(-1);
            Photo("02.webp", "WebP");
            await w.Navigate(-1);
            Photo("01.jpg", "JPEG");
            if (i + 1 < loops)
            {
                await w.Navigate(1);
                Photo("02.webp", "WebP");
                await w.Navigate(1);
                Photo("03.avif", "AVIF");
            }
            if ((i + 1) % 10 == 0) Console.WriteLine($"  {i + 1} cycles complete");
        }
        Check(_nonSilent > 0, $"{loops} mixed round trips, decoded PCM stopped, exclusive handles available");
        await VerifyMoveAfterPlayback(w, mixed);
        foreach (string file in new[] { "sample.webm", "sample.mkv", "silent.mp4" })
        {
            before = _audio;
            await w.OpenAsync(sample(file));
            await Until(() => w.Playback.Player?.VoutCount > 0 && (file == "silent.mp4" || _audio > before), file);
            await Until(() => w.Playback.Player?.Time > 300, file + " playback clock");
            string decoded = Path.Combine(Reports, file + ".png");
            if (File.Exists(decoded)) File.Delete(decoded);
            var actual = w.Playback.Player!;
            Check(actual.VideoTrackCount > 0 && actual.TakeSnapshot(0, decoded, 0, 0), file + " decoded");
            await Until(() => File.Exists(decoded) && new FileInfo(decoded).Length > 64, "No video frame in " + file);
            await Task.Delay(90);
            if (file == "sample.webm" && loops == 1)
            {
                await w.Execute("Repeat");
                await Until(() => w.Playback.HasEnded, "VP9 end-of-stream");
                Check(w.Playback.HasEnded, "VP9 reached end of file");
            }
        }
        await w.OpenAsync(sample("broken.avif"));
        Check(w.ErrorView.IsVisible, "Corrupt image reported");
        await w.OpenAsync(sample("loop.gif"));
        await Until(() => w.PositionText.Text.StartsWith("2 /"), "gif frames");
        await w.Execute("Play");
        Check(w.Paper.IsVisible, "Animation with pause");
        await w.OpenAsync(sample("pages.tiff"));
        Press(w, Key.PageDown);
        await Until(() => w.PageNumber.Text == "2 / 2" && w.Picture.Source is BitmapSource { PixelWidth: 4, PixelHeight: 8 }, "second TIFF page");
        Press(w, Key.PageUp);
        await Until(() => w.PageNumber.Text == "1 / 2" && w.Picture.Source is BitmapSource { PixelWidth: 8, PixelHeight: 4 }, "first TIFF page");
        Check(w.Pages.IsVisible, "Multipage TIFF navigation");
        await w.OpenAsync(sample("detail.tiff"));
        await w.Execute("Actual");
        await Until(() => w.Picture.Source is BitmapSource { PixelWidth: 2000, PixelHeight: 1000 }, "TIFF full-resolution detail");
        Check(w.PageNumber.Text == "1 / 2", "Full resolution on a multipage TIFF");
        await w.OpenAsync(Path.Combine(mixed, "01.jpg"));
        await Task.WhenAll(Enumerable.Range(0, 100).Select(i => w.Execute(i % 2 == 0 ? "Next" : "Previous")));
        Check(w.FileTitle.Text == "01.jpg" && w.ImageStats.Text.Contains("JPEG"), "100 rapid key commands settle on latest");
        if (w.ShowStrip.IsChecked != true) await w.Execute("Thumbs");
        await Task.Delay(900);
        await Capture(w, "filmstrip");
        Check(w.ThumbList.Items.Count == 5, "Thumbnails active");
        await w.Execute("Settings");
        await Capture(w, "settings");
        w.Width = 650;
        w.Height = 460;
        await Capture(w, "compact");
        await w.Execute("HidePanel");
        await w.Execute("Thumbs");
        Console.WriteLine("UI smoke complete");
    }
}
