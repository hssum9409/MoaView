using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static (int MiB, int Handles) Footprint()
    {
        using var process = Process.GetCurrentProcess();
        long total = process.PrivateMemorySize64;
        int handles = process.HandleCount;
        foreach (var child in Process.GetProcessesByName("MoaView.DecodeHost"))
        {
            using (child)
            {
                try
                {
                    if (child.MainModule?.FileName.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        total += child.PrivateMemorySize64;
                        handles += child.HandleCount;
                    }
                }
                catch (InvalidOperationException) { }
            }
        }
        return ((int)(total / 1048576), handles);
    }

    private static async Task Soak(MainWindow w, int duration, bool gif = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(duration, 3600);
        if (w.ShowStrip.IsChecked == true) await w.Execute("Thumbs");
        var folder = Directory.CreateDirectory(Path.Combine(Reports, "soak-" + Guid.NewGuid().ToString("N")));
        try
        {
            string extension = gif ? "gif" : "webp";
            string path = Path.Combine(folder.FullName, $"animation.{extension}");
            File.Copy(Path.Combine(Samples, $"loop.{extension}"), path);
            await w.OpenAsync(path);
            await Until(() => w.PositionText.Text.StartsWith("2 /"), "Animation failed to start");
            var timer = Stopwatch.StartNew();
            var previous = w.Picture.Source;
            var lastChange = TimeSpan.Zero;
            int changes = 0, step = Math.Min(60, duration), next = step;
            (int MiB, int Handles) baseUsage = default;
            do
            {
                await Task.Delay(73);
                if (w.Picture.Source != previous && w.Picture.Source != null)
                {
                    lastChange = timer.Elapsed;
                    previous = w.Picture.Source;
                    changes++;
                }
                if (timer.Elapsed - lastChange > TimeSpan.FromSeconds(5)) throw new TimeoutException("Animation stopped advancing");
                if (timer.Elapsed.TotalSeconds >= next)
                {
                    var memory = Footprint();
                    if (baseUsage == default) baseUsage = memory;
                    Console.WriteLine($"{extension} animation  {timer.Elapsed.TotalSeconds:F0}s  {changes} changes  {memory.MiB} MiB  {memory.Handles} handles");
                    next += step;
                }
            } while (timer.Elapsed.TotalSeconds < duration);
            Check(changes > duration * 3 && Footprint().MiB - baseUsage.MiB <= 100, "Animation advances with bounded memory");
            await w.OpenAsync(Path.Combine(Samples, "reference.jpg"));
            File.Delete(path);
            var names = new[] { "corners.png", "reference.jpg", "lossless.webp", "depth10.avif",
                "color/principal.heic", "color/pq.heic", "color/hlg.avif", "color/pq.png", "color/linear.webp", "color/tiles.heif" };
            for (int i = 0; i < 100; i++)
            {
                var item = names[i % names.Length];
                File.Copy(Path.Combine(Samples, item), Path.Combine(folder.FullName, $"{i:D3}{Path.GetExtension(item)}"));
            }
            await w.OpenAsync(folder.FullName);
            int reference = 0;
            for (int round = 1; round <= 10; round++)
            {
                await w.Execute("First");
                for (int i = 0; i < 100; i++)
                {
                    if (i > 0) await w.Navigate(1);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    if (w.Picture.Source == null || !w.FileTitle.Text.StartsWith(i.ToString("D3")))
                        throw new InvalidOperationException("Unexpected selection at " + i);
                }
                await Task.Delay(TimeSpan.FromSeconds(10));
                var memory = Footprint();
                Console.WriteLine($"Still pictures  {round * 100} files  {memory.MiB} MiB  {memory.Handles} handles");
                if (round == 2) reference = memory.MiB;
                if (round == 10) Check(memory.MiB - reference <= 100, "1000 stills, growth from pass 2 within 100 MiB");
            }
            Check(!w.Playback.Initialized, "Video engine stayed unloaded during soak");
            await w.OpenAsync(Path.Combine(Samples, "reference.jpg"));
        }
        finally
        {
            if (folder.Parent?.FullName == Reports && folder.Name.StartsWith("soak-", StringComparison.Ordinal))
                folder.Delete(recursive: true);
        }
    }
}
