using System.IO.Compression;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyBooks(MainWindow w)
    {
        var root = Directory.CreateDirectory(Path.Combine(Reports, "reader-" + Guid.NewGuid().ToString("N")));
        var file = Path.Combine(root.FullName, "테스트 사진.cbz");
        try
        {
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(Path.Combine(Samples, "한글 테스트", "03.avif"), "2권/10.avif");
                zip.CreateEntryFromFile(Path.Combine(Samples, "한글 테스트", "01.jpg"), "2권/2.jpg");
                zip.CreateEntryFromFile(Path.Combine(Samples, "broken.avif"), "2권/6.avif");
                zip.CreateEntryFromFile(Path.Combine(Samples, "한글 테스트", "04.mp4"), "clip.mp4");
                zip.CreateEntryFromFile(Path.Combine(Samples, "한글 테스트", "02.webp"), "../skip.webp");
                zip.CreateEntryFromFile(Path.Combine(Samples, "한글 테스트", "02.webp"), "/skip.webp");
                zip.CreateEntryFromFile(Path.Combine(Samples, "loop.gif"), "10권/표지.gif");
                for (int i = 0; i < 100; i++) zip.CreateEntryFromFile(Path.Combine(Samples, "corners.png"), $"20권/사진 {i}.png");
            }
            await w.OpenAsync(file);
            w.UpdateLayout();
            Check(w.WorkspaceHost.IsVisible, "CBZ opens directly from Explorer");
            var book = (BookView)w.Workspace!;
            Check(book.Entries.Length == 104 && book.Photo.Source != null && book.Entries[0].Name == "2권/2.jpg" &&
                book.Entries[2].Name == "2권/10.avif" && book.Entries[3].Name == "10권/표지.gif",
                "Filter unsafe and non-photo entries, natural folder and picture order");
            await Capture(w, "0.6.0/cbz");
            await w.Execute("Next");
            Check(book.Photo.Source == null && book.Notice.Text.Length > 0, "Broken entry has an error");
            await w.Execute("Next");
            Check(book.Photo.Source != null && book.Index == 2 && book.Notice.Text == "", "Continue reading after a corrupt entry");
            await w.Execute("NextFolder");
            var frame = book.Photo.Source;
            await Until(() => book.Photo.Source != frame, "GIF frame inside CBZ");
            await w.Execute("NextFolder");
            await w.Execute("Continuous");
            await Until(() => book.LoadedImages > 0, "Vertical reading in archive");
            await Capture(w, "0.6.0/continuous");
            Check(book.Vertical && book.MountedImages < 20 && book.LoadedImages < 20, "Windowed decoding keeps only nearby images");
            int last = book.Entries.Length - 1;
            bool LastPageVisible()
            {
                if (book.Index != last || book.LoadedImages == 0 || book.LoadedImages != book.MountedImages ||
                    book.Pages.ItemContainerGenerator.ContainerFromIndex(last) is not FrameworkElement item ||
                    !book.Pages.IsAncestorOf(item)) return false;
                double y = item.TranslatePoint(new Point(), book.Pages).Y;
                return y < book.Pages.ActualHeight && y + item.ActualHeight > 0;
            }
            await w.Execute("Last");
            await Until(LastPageVisible, "Final picture is visible after page heights settle");
            await w.Execute("PageBack");
            await Until(() => book.Index < last, "Manual scrolling leaves the end of the list");
            await w.Execute("Last");
            await Until(LastPageVisible, "Return to the final picture");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(LastPageVisible(), "Last page stays in view after layout");
            await w.Execute("Single");
            Check(book.Photo.Source != null && book.Index == last, "Long list returns to the exact final image");
            await w.Execute("Escape");
            Check(root.GetFileSystemInfos().Length == 1, "No extracted image files on disk");
            var copy = Path.ChangeExtension(file, ".zip");
            File.Copy(file, copy);
            await w.OpenAsync(copy);
            Check(w.Workspace is BookView { Photo.Source: not null }, "ZIP uses the same worker path");
            await w.Execute("Escape");
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "03.avif"));
            await w.Execute("Vertical");
            book = (BookView)w.Workspace!;
            await Until(() => book.LoadedImages > 0, "Directory in continuous view");
            Check(book.Entries.Length == 4 && book.Vertical && book.Entries.All(x => x.Ordinal == -1), "Continuous view of local folder skips video");
            await w.Execute("Escape");
            Check(w.FileTitle.Text == "03.avif" && w.Picture.Source != null, "Leave reader at original photo");
        }
        finally { await w.Execute("Escape"); root.Delete(true); }
    }

    private static async Task VerifyPhotoTools(MainWindow w)
    {
        var root = Directory.CreateDirectory(Path.Combine(Reports, "photos-" + Guid.NewGuid().ToString("N")));
        string Add(string filename, string sample)
        {
            var target = Path.Combine(root.FullName, filename);
            File.Copy(Path.Combine(Samples, sample), target);
            return target;
        }
        string one = Add("a.jpg", "reference.jpg");
        string same = Add("b.jpg", "reference.jpg");
        string near = Add("c.jpg", "reference.jpg");
        using (var stream = File.Open(near, FileMode.Append)) stream.WriteByte(0);
        string png = Add("d.png", "corners.png");
        string other = Add("different.png", Path.Combine("한글 테스트", "05.png"));
        string bad = Add("e.avif", "broken.avif");
        var sources = new[] { one, same, near, png, other, bad };
        var before = sources.Select(FileStamp.Inspect).ToArray();
        try
        {
            await w.OpenAsync(one);
            await w.Execute("Duplicates");
            w.UpdateLayout();
            Check(w.WorkspaceHost.IsVisible, "Find exact and similar photos in this list");
            var search = (DuplicateView)w.Workspace!;
            await Until(() => search.Completed && search.Comparison.Panes.All(p => p.HasPhoto), "Search and comparison");
            foreach (var match in search.Matches) Console.WriteLine(match.Label + "   " + match.Names);
            Check(search.Matches.Count == 3 && search.Matches.Count(m => m.Exact) == 1 && search.Matches.Count(m => !m.Exact) == 2 &&
                search.Matches.All(m => m.First != other && m.Second != other), "Same pixels in different files are separated from exact copies");
            await Capture(w, "0.6.0/duplicates");
            search.Similar.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent, search.Similar));
            await Until(() => search.Results.Items.Count == 2 && search.Comparison.Panes[1].Current == near, "Filter to similar results");
            await w.Execute("Escape");
            Check(sources.Select(FileStamp.Inspect).SequenceEqual(before), "Duplicate search is read-only");
            await w.Execute("Export");
            w.UpdateLayout();
            Check(w.WorkspaceHost.IsVisible, "Preview batch export before creating any output");
            var export = (ExportView)w.Workspace!;
            export.Destination(root.FullName);
            export.NewFolder.Text = "사본";
            export.Prefix.Text = "나들이";
            await w.Execute("All");
            export.Edge.Text = "48";
            await w.Execute("Png");
            Check(export.Plan?.Items.Length == sources.Length && export.Plan.Items[0].Output == "나들이_0001.png" &&
                !Directory.Exists(Path.Combine(root.FullName, "사본")), "Plan shows output names before any writes");
            await Capture(w, "0.6.0/export");
            await w.Execute("Run");
            Check(export.Result is { Saved: 5, Failures.Count: 1 } && !export.Run.IsEnabled,
                "Batch continues past a corrupt file and blocks a second write to the same directory: " + export.Status.Text);
            export.Edge.Text = "66";
            Check(!export.Run.IsEnabled && export.Status.Text.Contains("이미"), "Collisions block existing output folders");
            string resized = Path.Combine(export.Result!.Target, "나들이_0001.png");
            using var worker = new DecoderClient();
            var pixels = await worker.ReadAsync(FileStamp.Inspect(resized), 0, 0);
            Check(pixels is { Width: 48, Height: 32, Info.Format: "PNG" }, "Saved PNG is the requested size and aspect ratio");
            await w.Execute("Escape");
            string heic = Path.Combine(Samples, "color", "alpha.heic");
            string avif = Path.Combine(Samples, "한글 테스트", "03.avif");
            string rotated = Path.Combine(Samples, "ori6.jpg");
            var originals = new[] { heic, avif, rotated };
            var jpg = CopyPlan.Create(originals, CopyFormat.Jpeg, 0, 94, "다른 형식", "사진");
            var result = await Task.Run(() => PhotoExporter.Run(jpg, root.FullName, new Progress<int>(), CancellationToken.None));
            Check(result.Saved == 3 && result.Failures.Count == 0 && Directory.GetFiles(result.Target).Length == 3, "HEIC, AVIF and rotated JPEG batch");
            var decoded = await worker.ReadAsync(FileStamp.Inspect(Path.Combine(result.Target, "사진_0003.jpg")), 0, 0);
            Check(decoded.Info is { Format: "JPEG", Location: null } && decoded.Height > decoded.Width, "JPEG retains upright pixels without source metadata");
            var transparent = CopyPlan.Create([heic], CopyFormat.Png, 0, 92, "투명", "");
            var pngResult = await Task.Run(() => PhotoExporter.Run(transparent, root.FullName, new Progress<int>(), CancellationToken.None));
            decoded = await worker.ReadAsync(FileStamp.Inspect(Path.Combine(pngResult.Target, "alpha.png")), 0, 0);
            Check(decoded.Pixels[(115 * decoded.Width + 181) * 4 + 3] is >= 86 and <= 95, "HEIC alpha survives PNG export");
            var copy = CopyPlan.Create(originals, CopyFormat.Original, 0, 92, "원본 유지", "원본");
            var copied = await Task.Run(() => PhotoExporter.Run(copy, root.FullName, new Progress<int>(), CancellationToken.None));
            Check(File.ReadAllBytes(Path.Combine(copied.Target, "원본_0001.heic")).SequenceEqual(File.ReadAllBytes(heic)), "Rename-only output is byte-identical");
            Check(sources.Select(FileStamp.Inspect).SequenceEqual(before), "Batch never changes source files or timestamps");
            using var cancel = new CancellationTokenSource();
            var pending = CopyPlan.Create(Enumerable.Repeat(avif, 50).ToArray(), CopyFormat.Png, 0, 92, "중지", "");
            var partial = await Task.Run(() => PhotoExporter.Run(pending, root.FullName,
                new ImmediateProgress(n => { if (n == 2) cancel.Cancel(); }), cancel.Token));
            Check(partial is { Saved: 2, Cancelled: true } && Directory.GetFiles(partial.Target).Length == 2,
                "Cancel keeps only completed copies and clears temporary files");
        }
        finally
        {
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
            root.Delete(true);
        }
    }

    private sealed class ImmediateProgress(Action<int> handler) : IProgress<int>
    {
        public void Report(int value) => handler(value);
    }
}
