using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    // One process per scenario. Include awaited work, exclude setup, verification and presentation by DWM.
    private readonly struct Interval()
    {
        private readonly long _bytes = GC.GetTotalAllocatedBytes(precise: true);
        private readonly long _start = Stopwatch.GetTimestamp();

        internal void End(string name, int i, int batch = 1, long? stop = null)
        {
            double ms = Stopwatch.GetElapsedTime(_start, stop ?? Stopwatch.GetTimestamp()).TotalMilliseconds / batch;
            long bytes = (GC.GetTotalAllocatedBytes(precise: true) - _bytes) / batch;
            Console.WriteLine(FormattableString.Invariant($"PERF,{name},{i},{ms:F6},{bytes}"));
        }
    }

    private static void Evidence(string name, int i, string value) =>
        Console.WriteLine($"CHECK,{name},{i},{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))}");

    private static async Task MeasureInteractions(MainWindow w, string inputs, string task, int runs)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (task == "reading" && runs > 14) throw new ArgumentOutOfRangeException(nameof(runs));
        switch (task)
        {
            case "shelf":
                await ShelfActions(w, inputs, runs);
                break;
            case "archive":
                await ArchiveActions(w, Path.Combine(inputs, "tracks.zip"), runs);
                break;
            case "comic":
                await ComicActions(w, Path.Combine(inputs, "pages.cbz"), runs);
                break;
            case "reading":
                await ReaderActions(w, Path.Combine(inputs, "novel.epub"), runs);
                break;
            case "turns":
                await OpeningTurns(w, Path.Combine(inputs, "novel.epub"));
                break;
        }
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"PROCESS,{process.PeakWorkingSet64},{process.PrivateMemorySize64},{process.TotalProcessorTime.Ticks}");
    }

    private static async Task ShelfActions(MainWindow w, string inputs, int runs)
    {
        string db = Path.Combine(inputs, Guid.NewGuid().ToString("N") + ".sqlite");
        File.Copy(Path.Combine(inputs, "shelf.sqlite"), db);
        try
        {
            w.LibraryData = new LibraryStore(db);
            await w.Execute("Sort:Name");
            await w.OpenAsync(Path.Combine(inputs, "album", "000.jpg"));
            string[] all = Enumerable.Range(0, 200).Select(i => Path.Combine(inputs, "album", $"{i:000}.jpg")).ToArray();
            string[] filtered = all.Where((_, i) => i % 5 < 3).ToArray();
            for (int i = -2; i < runs; i++)
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var watch = new Interval();
                await w.Execute("Organize");
                watch.End("panel", i);
                await Until(() => w.OrganizePanel.IsVisible, "Organizer mounted");
                if (!w.ThumbList.Items.Cast<string>().SequenceEqual(all))
                    throw new Exception($"Unexpected order ({w.ThumbList.Items.Count} items, first {w.ThumbList.Items[0]}).");
                await w.Execute("Minimum3");
                watch = new();
                await w.Execute("ApplyFilter");
                watch.End("stars", i);
                if (!w.ThumbList.Items.Cast<string>().SequenceEqual(filtered))
                    throw new Exception("Incorrect star filter.");
                await w.Execute("HidePanel");
                watch = new();
                await w.Execute("Favorite");
                watch.End("favorite-filtered", i);
                if (!w.ThumbList.Items.Cast<string>().SequenceEqual(filtered))
                    throw new Exception("Favorite changed the star filter.");
                using (var c = LocalData.Open(db, readOnly: true))
                using (var cmd = c.CreateCommand())
                {
                    cmd.CommandText = "SELECT favorite FROM marks WHERE path=$path AND stars=5 AND held=1";
                    cmd.Parameters.AddWithValue("$path", all[0].ToUpperInvariant());
                    if (cmd.ExecuteScalar() is not long value || value != 1 - (i & 1))
                        throw new Exception("Mark update was lost.");
                    Evidence("album", i, $"{value}|{string.Join('|', filtered)}");
                }
                await w.Execute("ClearFilter");
            }
            foreach (string size in new[] { "small", "nested" })
            {
                File.Copy(Path.Combine(inputs, size + ".sqlite"), db, overwrite: true);
                for (int i = -2; i < runs; i++)
                {
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var watch = new Interval();
                    await w.Execute("Organize");
                    watch.End("panel-" + size, i);
                    await Until(() => w.OrganizePanel.IsVisible, "Organizer mounted");
                    await w.Execute("Minimum3");
                    await w.Execute("ApplyFilter");
                    if (!w.ThumbList.Items.Cast<string>().SequenceEqual(filtered))
                        throw new Exception("The folder filter included another folder.");
                    await w.Execute("HidePanel");
                    await w.Execute("ClearFilter");
                }
            }
        }
        finally { File.Delete(db); }
    }

    private static async Task ArchiveActions(MainWindow w, string path, int runs)
    {
        var file = FileStamp.Inspect(path);
        for (int i = -2; i < runs; i++)
        {
            var watch = new Interval();
            var catalog = PhotoArchive.Inspect(file);
            watch.End("zip-catalog", i);
            if (catalog.Tracks.Length != 4000 || catalog.Items.Length != 8000) throw new Exception("Bad ZIP catalog.");
            Evidence("catalog", i, string.Join('|', catalog.Items.Select(m => $"{m.Ordinal}:{m.Name}")));
        }
        var opening = new Interval();
        await w.OpenAsync(path);
        opening.End("zip-open", 0);
        var browser = (ArchiveBrowser)w.Workspace!;
        var contents = browser.Contents!;
        const int batch = 32;
        var matched = new ArchiveMember?[batch];
        for (int i = -2; i < runs * 3; i++)
        {
            int offset = (i + 2) * 37;
            var movies = Enumerable.Range(0, batch).Select(n => contents.Tracks[(offset + n * 127) % 4000]).ToArray();
            var watch = new Interval();
            for (int n = 0; n < batch; n++) matched[n] = contents.SubtitleFor(movies[n]);
            watch.End("subtitle", i, batch);
            for (int n = 0; n < batch; n++)
                if (matched[n]?.Name != Path.ChangeExtension(movies[n].Name, ".srt"))
                    throw new Exception("Subtitle path or folder mismatch.");

            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            // Select both an SRT and a video. Virtualized rows are not forced into view here.
            int row = 2 * ((i + 2) * 1597 % 4000);
            watch = new();
            browser.Rows.SelectedIndex = row + 1;
            bool playable = browser.Open.IsEnabled;
            browser.Rows.SelectedIndex = row;
            watch.End("zip-selection", i, 2);
            if (!playable || !browser.Open.IsEnabled || !browser.Note.Text.EndsWith(Path.GetFileName(Path.ChangeExtension(
                    contents.Items[row].Name, ".srt")), StringComparison.Ordinal))
                throw new Exception("Wrong playback action.");
            Evidence("selection", i, browser.Note.Text + string.Join('|', matched.Select(m => m!.Name)));
        }
    }

    private static async Task ComicActions(MainWindow w, string path, int runs)
    {
        var file = FileStamp.Inspect(path);
        var pages = PhotoArchive.Inspect(file).Pictures;
        using (var decoder = new DecoderClient())
        {
            foreach (bool archived in new[] { true, false })
            {
                var source = archived ? file : FileStamp.Inspect(Path.ChangeExtension(path, ".jpg"));
                string name = archived ? "cbz-decode" : "jpeg-decode";
                for (int i = -4; i < runs * 5; i++)
                {
                    int index = (i + 4) * 137 % pages.Length;
                    var interval = new Interval();
                    var frame = await decoder.ReadAsync(source, 0, 1280, archiveIndex: archived ? pages[index].Ordinal : -1);
                    interval.End(name, i);
                    if (frame.Width != 768 || frame.Height != 1080 || frame.Pixels.Length != 768 * 1080 * 4)
                        throw new Exception("Invalid decoded page.");
                    Evidence(name, i, $"{frame.Info}:{Convert.ToHexString(SHA256.HashData(frame.Pixels))}");
                }
            }
        }
        var opening = new Interval();
        await w.OpenAsync(path);
        opening.End("cbz-open", 0);
        var album = (BookView)w.Workspace!;
        var switching = new Interval();
        await album.Command("Spread");
        switching.End("cbz-switch", 0);
        var reader = (ReadingView)w.Workspace!;
        if (!reader.Rendered || reader.Index != 0 || reader.Surface.Paired) throw new Exception("Wrong cover.");
        Evidence("cover", 0, RasterHash(reader.Surface));
        await reader.Command("Film");
        await reader.Command("Instant");
        reader.HideTools(true);
        for (int i = -2; i < runs * 2; i++)
        {
            int page = 1 + (i + 2) * 2;
            var watch = new Interval();
            await reader.Go(page);
            watch.End("cbz-pair", i);
            if (!reader.Rendered || !reader.Surface.Paired || reader.Spread.First != page || reader.Spread.Last != page + 1)
                throw new Exception("Incorrect comic spread.");
            Evidence("pair", i, $"{reader.Spread}|{RasterHash(reader.Surface)}");
        }
        await reader.Command("SeparateWide");
        // Visit the same deep spreads before and after discovering a panorama.
        await Cached("cbz-cached");
        await reader.Go(6000);
        if (reader.Surface.Paired || reader.Spread.First != 6000 ||
            reader.Surface.FirstRect.Width <= reader.Surface.FirstRect.Height) throw new Exception("Missing panorama.");
        Evidence("panorama", 0, RasterHash(reader.Surface));
        await Cached("cbz-mixed");

        async Task Cached(string name)
        {
            for (int i = -3; i < runs * 3; i++)
            {
                int page = 7501 + 2 * ((i + 3) % 3);
                var watch = new Interval();
                await reader.Go(page);
                watch.End(name, i);
                if (!reader.Surface.Paired || reader.Spread.First != page || reader.Spread.Last != page + 1)
                    throw new Exception("Wrong cached spread.");
                Evidence(name, i, $"{reader.Spread}|{RasterHash(reader.Surface)}");
            }
        }

        // In the default filmstrip mode the foreground and the complete strip
        // are distinct milestones. Include strip work before the next turn.
        reader.ShowTools();
        await reader.Command("Film");
        for (int i = -2; i < runs * 2; i++)
        {
            reader.ShowTools();
            int page = reader.Spread.Next;
            var watch = new Interval();
            await reader.Go(page);
            watch.End("cbz-turn", i);
            await Until(() => reader.Strip.Children.Count > 0 && reader.Strip.Children.OfType<Button>()
                .All(b => b.Content is Image { Source: not null }), "Complete filmstrip");
            watch.End("cbz-with-strip", i);
            if (reader.Spread.First != page || !reader.Surface.Paired) throw new Exception("Unexpected spread.");
            Evidence("strip", i, $"{reader.Spread}|{RasterHash(reader.Surface)}|" +
                string.Join('|', reader.Strip.Children.OfType<Button>().Select(b => b.Tag)));
        }

        // After the toolbar disappears, a reader can pause on the current
        // spread or flip quickly. Include the fixed dwell in a second metric.
        reader.HideTools(true);
        await reader.Go(1001);
        foreach (bool dwell in new[] { false, true })
        {
            string key = dwell ? "cbz-paused" : "cbz-burst";
            for (int i = -2; i < runs; i++)
            {
                int page = reader.Spread.Next;
                var cycle = new Interval();
                if (dwell) await Task.Delay(350);
                var watch = new Interval();
                await reader.Go(page);
                watch.End(key, i);
                if (dwell) cycle.End("cbz-cycle", i);
                if (reader.Chrome.IsVisible || reader.Spread.First != page || !reader.Surface.Paired)
                    throw new Exception("Wrong spread with the toolbar hidden.");
                Evidence(key, i, $"{reader.Spread}|{RasterHash(reader.Surface)}");
            }
        }

        int selected = reader.Index;
        var restoring = new Interval();
        await w.Execute("Escape");
        restoring.End("cbz-restore", 0);
        if (w.Workspace != album || album.Index != selected || album.Photo.Source is not BitmapSource bitmap)
            throw new Exception("Failed to restore the selected photo.");
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        Evidence("restore", 0, $"{selected}|{Convert.ToHexString(SHA256.HashData(pixels))}");
    }

    private static string RasterHash(FrameworkElement surface)
    {
        surface.UpdateLayout();
        int width = (int)surface.ActualWidth, height = (int)surface.ActualHeight;
        var raster = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        raster.Render(surface);
        var pixels = new byte[width * height * 4];
        raster.CopyPixels(pixels, width * 4, 0);
        return Convert.ToHexString(SHA256.HashData(pixels));
    }

    private static string SheetHash(DrawingImage drawing)
    {
        var sample = new Image { Source = drawing, Width = drawing.Width, Height = drawing.Height };
        sample.Measure(new Size(drawing.Width, drawing.Height));
        sample.Arrange(new Rect(0, 0, drawing.Width, drawing.Height));
        return RasterHash(sample);
    }

    // In a fresh process issue one PageDown as soon as the first sheet
    // appears. A cover that drops the command must fail the measurement.
    private static async Task OpeningTurns(MainWindow w, string path)
    {
        static async Task FirstSheet(ReadingView view, Task opening)
        {
            var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Ready(object sender, DependencyPropertyChangedEventArgs e)
            {
                if (!view.Status.IsVisible) first.TrySetResult();
            }
            view.Status.IsVisibleChanged += Ready;
            await Task.WhenAny(opening, first.Task);
            view.Status.IsVisibleChanged -= Ready;
            if (view.Status.IsVisible) throw new Exception("No first sheet.");
        }

        var watch = new Interval();
        var load = w.OpenAsync(path);
        var reader = (ReadingView)w.Workspace!;
        await FirstSheet(reader, load);
        var input = new Interval();
        await w.Execute("PageNext");
        long stop = Stopwatch.GetTimestamp();
        watch.End("epub-open-turn", 0, stop: stop);
        input.End("epub-press", 0, stop: stop);

        string Snapshot()
        {
            // Compare both leaves after the curl, outside the timed section.
            reader.Surface.Stop();
            var drawing = (DrawingImage)reader.Surface.Children.OfType<Image>().Single().Source;
            return $"{reader.Index}|{reader.CursorPoint}|{reader.Surface.Paired}|" +
                $"{string.Join('|', reader.Surface.Links)}|{SheetHash(drawing)}";
        }
        int[] expected = [1, 3, 1, 0, 1, 3, 5];
        for (int i = 0; i < expected.Length; i++)
        {
            if (i > 0) await w.Execute(i is 2 or 3 ? "PageBack" : "PageNext");
            if (reader.Index != expected[i] || reader.Surface.Paired != (reader.Index > 0))
                throw new Exception($"Opening turn {i} went to {reader.Index}, expected {expected[i]}.");
            Evidence("opening-turn", i, Snapshot());
        }
        Console.WriteLine($"PAGINATING,{reader.Count == 0}");
        await load;
        if (!reader.Rendered || reader.Count < 100 || reader.Index != expected[^1] ||
            reader.CursorPoint != reader.StartOf(reader.Index))
            throw new Exception("Position changed at layout completion.");
        Evidence("opening-done", 0, Snapshot() + "|" + string.Join('|', Enumerable.Range(0, reader.Count).Select(reader.StartOf)));

        // Resume inside the second leaf. The first visible pixels must be
        // those of the saved spread, not a cover or an approximate page.
        int page = reader.Spread.Last;
        var at = reader.StartOf(page);
        var passage = at with { Offset = at.Offset + 1 };
        if (reader.PageOf(passage) != page) throw new Exception("Invalid passage for this fixture.");
        await reader.Go(page, anchor: passage);
        string saved = Snapshot();
        await w.Execute("Escape");
        var resume = new Interval();
        load = w.OpenAsync(path);
        reader = (ReadingView)w.Workspace!;
        await FirstSheet(reader, load);
        resume.End("epub-resume", 0);
        if (reader.Index != page || reader.CursorPoint != passage || Snapshot() != saved)
            throw new Exception("First view on reopening is not the saved passage.");
        await load;
        if (!reader.Rendered || Snapshot() != saved) throw new Exception("Reopening lost the reading anchor.");
        Evidence("resume", 0, saved);
    }

    private static async Task ReaderActions(MainWindow w, string path, int runs)
    {
        // Whole-book typography can take seconds. Record process CPU separately
        // to distinguish work from contention on a shared test machine.
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var watch = new Interval();
        var load = w.OpenAsync(path);
        var reader = (ReadingView)w.Workspace!;
        DrawingImage? first = null;
        reader.Status.IsVisibleChanged += FirstSheet;
        await load;
        reader.Status.IsVisibleChanged -= FirstSheet;
        watch.End("epub-open", 0);
        Console.WriteLine($"CPU,epub-open,0,{(process.TotalProcessorTime - cpu).Ticks}");
        if (!reader.Rendered || reader.Count < 100) throw new Exception("Missing EPUB text.");
        if (first == null) throw new Exception("First sheet was not presented.");
        Evidence("first", 0, SheetHash(first));
        Verify("open", 0);
        await reader.Command("Instant");
        await reader.Go(reader.Count / 2);
        for (int i = -2; i < runs; i++)
        {
            bool even = (i & 1) == 0;
            await Change("paper", even ? "Black" : "Ivory", i);
            await Change("spacing", even ? "Looser" : "Tighter", i);
            await Change("direction", even ? "Reverse" : "Forward", i);
            // New font metrics and returning to the last size must never be pooled.
            await Change("font-new", "Larger", i);
            await Change("font-undo", "Smaller", i);
            await Change("font-redo", "Larger", i);
            int current = reader.Index;
            await Turn("epub-next", current + 2, i);
            await Turn("epub-back", current, i);
            await Turn("epub-return", current + 2, i);
        }

        void FirstSheet(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (first != null || reader.Status.IsVisible) return;
            first = reader.Surface.Children.OfType<Image>().Single().Source as DrawingImage;
            watch.End("epub-first", 0);
        }

        async Task Turn(string name, int page, int i)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var interval = new Interval();
            await reader.Go(page);
            interval.End(name, i);
            if (reader.Index != page) throw new Exception("Wrong page.");
            Verify(name, i);
        }

        async Task Change(string name, string action, int i)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var start = name == "font-new" ? process.TotalProcessorTime : default;
            var interval = new Interval();
            await reader.Command(action);
            interval.End(name, i);
            if (name == "font-new") Console.WriteLine($"CPU,{name},{i},{(process.TotalProcessorTime - start).Ticks}");
            Verify(name, i);
        }

        void Verify(string name, int i)
        {
            if (!reader.Rendered || reader.Status.IsVisible) throw new Exception("EPUB render failed.");
            var starts = Enumerable.Range(0, reader.Count).Select(reader.StartOf);
            Evidence(name, i, $"{reader.Index}|{reader.CursorPoint}|{reader.Spread}|{string.Join('|', starts)}|" +
                $"{string.Join('|', reader.Surface.Links)}|{RasterHash(reader.Surface)}");
        }
    }
}
