using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    // OpenAsync can finish after autoplay has advanced, even with one file.
    // Pause on the first position update, ahead of the render-priority GIF timer.
    private static async Task OpenPausedGif(MainWindow w, string path, int count)
    {
        var position = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        Task? pause = null;
        void FrameChanged(object? sender, EventArgs args)
        {
            if (pause == null && w.PositionText.Text == $"1 / {count}")
                pause = w.Dispatcher.InvokeAsync(() => w.Execute("Play"), DispatcherPriority.Send).Task.Unwrap();
        }
        position.AddValueChanged(w.PositionText, FrameChanged);
        try
        {
            await w.OpenAsync(path);
            await (pause ?? throw new Exception("The first GIF frame was never displayed."));
        }
        finally { position.RemoveValueChanged(w.PositionText, FrameChanged); }
    }

    // The same harness runs against both versions. Setup, warmups and assertions
    // are outside each interval. Action timings end at command completion, not vsync.
    private static async Task MeasurePerformance(MainWindow w, string inputs, string task, int runs)
    {
        if (runs is < 1 or > 100 || AppStorage.Installed) throw new ArgumentException();
        if (task is "shelf" or "archive" or "comic" or "reading" or "turns")
        {
            await MeasureInteractions(w, inputs, task, runs);
            return;
        }
        const int warmups = 5;
        static void Sample(string name, int index, long start, long? bytes = null)
        {
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long? allocated = bytes.HasValue ? GC.GetAllocatedBytesForCurrentThread() - bytes.Value : null;
            Console.WriteLine(FormattableString.Invariant($"PERF,{name},{index},{ms:F6},{allocated}"));
        }

        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (task is "all" or "folder")
        {
            string root = Path.Combine(inputs, "photos");
            string[] expected = File.ReadAllLines(Path.Combine(inputs, "order.txt")).Select(p => Path.Combine(root, p)).ToArray();
            string[] roots = [root];
            // Let the JIT tier up the sort comparer before collecting steady-state samples.
            for (int i = -16; i < runs; i++)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                var catalog = FolderCatalog.Read(roots, false, MediaSort.Name, default);
                Sample("folder", i, start, bytes);
                if (catalog.Sections.Length != 1 || catalog.Sections[0] != new FolderSection(root, root, 0, expected.Length) ||
                    catalog.Unreadable.Length != 0 || !catalog.Files.SequenceEqual(expected))
                    throw new Exception("Catalog does not match expected order.");
            }
        }
        if (task is "all" or "favorite" or "filtered")
        {
            string path = Path.Combine(inputs, "single", "표시.jpg");
            string db = Path.Combine(inputs, Guid.NewGuid().ToString("N") + ".sqlite");
            File.Copy(Path.Combine(inputs, "seed.sqlite"), db);
            try
            {
                w.LibraryData = new LibraryStore(db);
                await w.OpenAsync(path);
                if (task == "filtered")
                {
                    await w.Execute("Organize");
                    await w.Execute("KindPicture");
                    await w.Execute("ApplyFilter");
                    await w.Execute("HidePanel");
                    if (!w.Counter.Text.Contains("필터")) throw new Exception("Expected a picture filter.");
                }
                if (w.Picture.Source == null || w.OrganizePanel.IsVisible) throw new Exception("Expected ordinary viewing.");
                bool favorite = false;
                for (int i = -warmups; i < runs; i++)
                {
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    await w.Execute("Favorite");
                    Sample(task == "filtered" ? "filtered" : "favorite", i, start, bytes);
                    favorite = !favorite;
                    using var connection = LocalData.Open(db, readOnly: true);
                    using var cmd = connection.CreateCommand();
                    cmd.CommandText = "SELECT stars,favorite,held FROM marks WHERE path=$path";
                    cmd.Parameters.AddWithValue("$path", path.ToUpperInvariant());
                    using var row = cmd.ExecuteReader();
                    if (!row.Read() || row.GetInt32(0) != 4 || row.GetBoolean(1) != favorite || !row.GetBoolean(2))
                        throw new Exception("Favorite was not committed or another field changed.");
                }
            }
            finally { File.Delete(db); }
        }
        if (task is "all" or "reverse" or "forward" or "burst" or "paced" or "dense")
        {
            if (task == "dense") inputs = Path.Combine(inputs, "dense");
            var reference = File.ReadAllLines(Path.Combine(inputs, "frames.txt"));
            bool reverse = task != "forward";
            await OpenPausedGif(w, Path.Combine(inputs, "motion", "loop.gif"), reference.Length);
            if (w.Picture.Source is not BitmapSource first) throw new Exception("Missing first frame.");
            int width = first.PixelWidth, height = first.PixelHeight;
            byte[] pixels = new byte[PixelLimits.Length(width, height)];
            void Verify(int index)
            {
                if (w.PositionText.Text != $"{index + 1} / {reference.Length}" ||
                    w.Picture.Source is not BitmapSource bitmap || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
                    throw new Exception($"{task}: expected frame {index + 1} / {reference.Length}, " +
                        $"got {w.PositionText.Text} ({w.Picture.Source?.Width} × {w.Picture.Source?.Height}).");
                bitmap.CopyPixels(pixels, width * 4, 0);
                if (Convert.ToHexString(SHA256.HashData(pixels)) != reference[index])
                    throw new Exception("Decoded pixels differ at frame " + index);
            }
            Verify(0);
            if (reverse)
            {
                long start = Stopwatch.GetTimestamp();
                await w.Execute("StepBack");
                if (task is "all" or "reverse" or "dense") Sample(task == "dense" ? "dense-wrap" : "wrap", 0, start);
                Verify(reference.Length - 1);
            }
            if (task == "burst")
            {
                long begin = Stopwatch.GetTimestamp();
                for (int i = 0; i < runs; i++) await w.Execute("StepBack");
                Sample("burst", 0, begin);
                Verify(reference.Length - 1 - runs);
                return;
            }
            for (int i = -warmups; i < runs; i++)
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if (task == "paced") await Task.Delay(33);
                long start = Stopwatch.GetTimestamp();
                await w.Execute(reverse ? "StepBack" : "Step");
                Sample(task == "all" ? "reverse" : task, i, start);
                int offset = i + warmups + 1;
                Verify(reverse ? reference.Length - 1 - offset : offset);
            }
        }
    }
}
