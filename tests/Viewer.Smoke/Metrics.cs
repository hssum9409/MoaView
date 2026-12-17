using System.Diagnostics;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyFirstPhoto(MainWindow w)
    {
        await Until(() => w.Picture?.Source != null && w.NextButton.IsEnabled, "Command-line JPEG controls");
        Check(w.Picture.IsVisible && !w.Welcome.IsVisible && w.FileTitle.Text == "01.jpg" && w.Counter.Text.Contains('5')
            && !w.Playback.Initialized, "Command-line JPEG handed off to main view");
        await Capture(w, "startup-loaded");
        w.NextButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent, w.NextButton));
        await Until(() => w.ImageStats.Text.Contains("WebP") && w.FileTitle.Text == "02.webp", "Next from startup");
        Press(w, System.Windows.Input.Key.Left);
        await Until(() => w.ImageStats.Text.Contains("JPEG") && w.FileTitle.Text == "01.jpg", "Back to startup");
        Check(w.Picture.IsVisible && !w.Playback.Initialized, "Buttons and keyboard after initial preview");
    }

    private static async Task MeasureStartup(MainWindow w, long start, Func<long> firstFrame)
    {
        await Until(() => w.Picture?.Source != null || w.ErrorView?.IsVisible == true, "Command line JPEG");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (w.Picture.Source == null || w.Playback.Initialized) throw new Exception("Expected a JPEG and a dormant video engine.");
        var ready = Stopwatch.GetTimestamp();
        var first = firstFrame();
        // If the preview missed the first render, report the full view time conservatively.
        var jpeg = Stopwatch.GetElapsedTime(start, first != 0 ? first : ready).TotalMilliseconds;
        var interactive = Stopwatch.GetElapsedTime(start, ready).TotalMilliseconds;
        var timer = Stopwatch.StartNew();
        await w.OpenAsync(Path.Combine(Samples, "fullhd.mp4"));
        await Until(() => w.Playback.Player?.VoutCount > 0 && Volatile.Read(ref _audio) > 0, "Full HD output");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        timer.Stop();
        int previous = Volatile.Read(ref _nonSilent);
        if (w.StartWithSound.IsChecked != true) await w.Execute("Mute");
        await Until(() => Volatile.Read(ref _nonSilent) > previous, "Nonzero PCM after unmuting");
        Console.WriteLine($"first JPEG={jpeg:F0} video={timer.ElapsedMilliseconds} interactive={interactive:F0} preview={first != 0}");
    }

    private static async Task Bench(MainWindow w, int samples)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(samples, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(samples, 100);
        var values = new List<string> { "case,sample,milliseconds" };
        var root = Directory.CreateDirectory(Path.Combine(Reports, "bench-" + Guid.NewGuid().ToString("N")));
        string folder(string name) => Directory.CreateDirectory(Path.Combine(root.FullName, name)).FullName;
        string copy(string name, string dest)
        {
            File.Copy(Path.Combine(Samples, name), dest);
            return dest;
        }
        async Task Measure(string name, Func<int, Task> action)
        {
            List<double> runs = [];
            for (int i = 0; i < samples; i++)
            {
                var sw = Stopwatch.StartNew();
                await action(i);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                double t = sw.Elapsed.TotalMilliseconds;
                if (w.ErrorView.IsVisible || w.Picture.Source == null) throw new Exception(name + " failed " + w.ErrorText.Text);
                values.Add(FormattableString.Invariant($"{name},{i + 1},{t:0.00}"));
                runs.Add(t);
            }
            runs.Sort();
            Console.WriteLine($"{name}  n={runs.Count}  p50={runs[(runs.Count - 1) / 2]:F1} ms  p95={runs[(int)Math.Ceiling(0.95 * runs.Count) - 1]:F1} ms");
        }
        try
        {
            if (w.ShowStrip.IsChecked == true) await w.Execute("Thumbs");
            Console.WriteLine($"WPF stage {w.Stage.ActualWidth:0} × {w.Stage.ActualHeight:0}, DPI {VisualTreeHelper.GetDpi(w).PixelsPerInchX}, rendering tier {RenderCapability.Tier >> 16}");
            var hot = folder("hot");
            var first = copy("4000x3000.jpg", Path.Combine(hot, "1.jpg"));
            copy("4000x3000.jpg", Path.Combine(hot, "2.jpg"));
            var start = Stopwatch.StartNew();
            await w.OpenAsync(first);
            Check(w.Picture.Source != null, $"First 12 MP with worker startup {start.ElapsedMilliseconds} ms");
            await w.Navigate(1);
            await w.Navigate(-1);
            await Measure("Cached-12MP", i => w.Navigate(i % 2 == 0 ? 1 : -1));
            foreach (var ext in new[] { "jpg", "webp", "avif", "heic" })
            {
                // Separate folders keep neighbour preloads out of these measurements.
                var paths = Enumerable.Range(0, samples)
                    .Select(i => copy("4000x3000." + ext, Path.Combine(folder($"{ext}-{i}"), $"{i}.{ext}"))).ToList();
                await Measure("Uncached-12MP-" + ext, i => w.OpenAsync(paths[i]));
            }

            var slow = copy("4000x3000.avif", Path.Combine(folder("superseded"), "slow.avif"));
            var pending = w.OpenAsync(slow);
            await Task.Delay(30);
            await w.OpenAsync(first);
            await pending;
            await Task.Delay(350);
            Check(w.FileTitle.Text == "1.jpg" && w.ImageStats.Text.Contains("JPEG") && w.Picture.Source != null &&
                !w.Opening.IsVisible, "Slow AVIF cannot replace subsequent JPEG");
            var photos = folder("zoom");
            for (int i = 0; i < 10; i++) copy("8000x6000.jpg", Path.Combine(photos, $"{i}.jpg"));
            using var app = Process.GetCurrentProcess();
            long peak = 0;
            int sampledWorkers = 0, unavailableWorkers = 0;
            void SamplePrivateBytes()
            {
                app.Refresh();
                long bytes = app.PrivateMemorySize64;
                foreach (var worker in Process.GetProcessesByName("MoaView.DecodeHost"))
                {
                    using (worker)
                    {
                        try
                        {
                            if (worker.MainModule?.FileName.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) == true)
                            {
                                bytes += worker.PrivateMemorySize64;
                                sampledWorkers++;
                            }
                        }
                        // A cancelled decode can exit between enumeration and the
                        // module lookup. Only this sample is missing in that case.
                        catch (InvalidOperationException) { unavailableWorkers++; }
                        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 299)
                        { unavailableWorkers++; } // ERROR_PARTIAL_COPY
                    }
                }
                peak = Math.Max(peak, bytes);
            }
            using var sampler = new CancellationTokenSource();
            var measure = Task.Run(async () =>
            {
                while (!sampler.IsCancellationRequested) { SamplePrivateBytes(); await Task.Delay(60); }
            });
            try
            {
                for (int i = 0; i < 10; i++)
                {
                    if (i == 0) await w.OpenAsync(Path.Combine(photos, "0.jpg"));
                    else await w.Navigate(1);
                    if (w.Picture.Source is not BitmapSource { PixelWidth: < 8000 }) throw new Exception("Expected 48 MP preview.");
                    await w.Execute("Actual");
                    await Until(() => w.Picture.Source is BitmapSource { PixelWidth: 8000, PixelHeight: 6000 }, "48 MP original " + i, 16000);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    await w.Execute("Fit");
                }
            }
            finally { sampler.Cancel(); await measure; }
            Check(sampledWorkers > 0, $"Decoder memory samples {sampledWorkers}, unavailable {unavailableWorkers}");
            Console.WriteLine($"48 MP preview and actual 10/10, peak private bytes (60 ms samples) {peak / 1048576.0:F1} MiB");
            var many = folder("many");
            var file = copy("4000x3000.jpg", Path.Combine(many, "photo-5000.jpg"));
            await Task.Run(() =>
            {
                for (int i = 1; i <= 10000; i++)
                    if (i != 5000) File.Create(Path.Combine(many, $"photo-{i}.jpg")).Dispose();
            });
            await Measure("Directory-10000", async _ =>
            {
                await w.OpenAsync(file);
                if (w.ThumbList.Items.Count != 10000 || !w.Counter.Text.Contains("5,000")) throw new Exception("Folder order " + w.Counter.Text);
            });
            await w.Execute("Thumbs");
            await Task.Delay(450);
            Check(w.ThumbList.ItemContainerGenerator.ContainerFromIndex(4999) != null &&
                  w.ThumbList.ItemContainerGenerator.ContainerFromIndex(0) == null, "10k strip virtualized around current");
            await w.Execute("Thumbs");
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
            var sw = Stopwatch.StartNew();
            await w.OpenAsync(Path.Combine(Samples, "fullhd.mp4"));
            await Until(() => w.Playback.Player?.VoutCount > 0 && Volatile.Read(ref _audio) > 0, "1080p playback");
            Console.WriteLine($"1080p first output and PCM including engine startup {sw.ElapsedMilliseconds} ms");
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "05.png"));
        }
        finally
        {
            File.WriteAllLines(Path.Combine(Reports, "metrics.csv"), values);
            if (root.Parent?.FullName == Reports && root.Name.StartsWith("bench-", StringComparison.Ordinal))
                root.Delete(recursive: true);
        }
    }
}
