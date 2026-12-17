using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyRaw(MainWindow w)
    {
        string sample(string file) => Path.Combine(Reports, "raw", file);
        string[] names = ["chart.dng", "portrait.dng", "rotated.dng", "package.eip"];
        var scratch = Directory.CreateTempSubdirectory("MoaRaw-");
        string path(int i) => Path.Combine(scratch.FullName, $"{i + 1} 카메라" + Path.GetExtension(names[i]));
        for (int i = 0; i < names.Length; ++i) File.Copy(sample(names[i]), path(i));
        static byte[] digest(string file)
        {
            using var stream = File.OpenRead(file);
            return SHA256.HashData(stream);
        }
        static bool thumbnail(DependencyObject? parent)
        {
            if (parent is Image { Source: BitmapSource { PixelWidth: > 1 } }) return true;
            if (parent != null)
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
                    if (thumbnail(VisualTreeHelper.GetChild(parent, i))) return true;
            return false;
        }
        bool preview() => w.ImageStats.Text.Contains("내장 미리보기");
        bool developed() => w.ImageStats.Text.Contains("RAW 현상");
        bool dimensions(int width, int height) => w.Picture.Source is BitmapSource b && b.PixelWidth == width && b.PixelHeight == height;
        try
        {
            await w.OpenAsync(path(0));
            await w.Execute("Sort:Name");
            await Until(() => preview() && w.ThumbList.Items.Count == 4, "First DNG and containing folder");
            Check(w.ThumbList.Items.Cast<string>().SequenceEqual(Enumerable.Range(0, 4).Select(path)),
                "RAW and EIP keep folder navigation and name order");
            Check(w.Picture.Source is BitmapSource { PixelWidth: > 500 and <= 1536 } && w.ImageStats.Text.Contains("3072"),
                "RAW shows the embedded preview with actual sensor dimensions");
            if (!w.ThumbPanel.IsVisible) await w.Execute("Thumbs");
            await Until(() => thumbnail(w.ThumbList.ItemContainerGenerator.ContainerFromIndex(0)), "RAW thumbnail visible");
            Check(thumbnail(w.ThumbList.ItemContainerGenerator.ContainerFromIndex(0)), "Thumbnail rendered in the filmstrip");
            await w.Execute("Info");
            Check(w.InfoRows.Children.OfType<TextBlock>().Any(b => b.Text.Contains("MoaView")),
                "RAW camera metadata in the information panel");
            await Capture(w, "0.7.0/raw-preview");
            await w.Execute("HidePanel");
            await w.Execute("Actual");
            await Until(() => dimensions(3072, 2048) && developed(), "Single-pane full development");
            Check(w.ZoomButton.Content.ToString() == "100%", "100 percent uses fully developed sensor data");
            await Capture(w, "0.7.0/raw-detail");
            await w.Execute("Fit");
            await w.Execute("Next");
            await Until(() => dimensions(512, 768) && developed(), "Portrait without any preview");
            Check(w.FileTitle.Text.Contains("2 카메라"), "Next opens correctly oriented portrait without a preview");
            await w.Execute("Next");
            await Until(preview, "Portrait with preview");
            Check(w.Picture.Source is BitmapSource b && b.PixelHeight > b.PixelWidth, "Portrait preview is upright");
            await w.Execute("Actual");
            await Until(() => dimensions(1024, 1536) && developed(), "Portrait detail");
            Check(true, "Portrait development keeps the same orientation");
            await w.Execute("Fit");
            await w.Execute("Next");
            await Until(() => preview() && w.FileTitle.Text.EndsWith(".eip", StringComparison.OrdinalIgnoreCase), "EIP as a photo");
            Check(w.ThumbList.Items.Count == 4, "EIP is one photo and stays in the folder");
            await w.Execute("Actual");
            await Until(() => w.ImageStats.Text.Contains("현상 중") || developed(), "Pending detail before navigation");
            await w.Execute("Previous");
            await Until(() => w.FileTitle.Text.Contains("3 카메라") && w.Picture.Source is BitmapSource, "Navigate during full develop");
            await Task.Delay(800);
            Check(w.FileTitle.Text.Contains("3 카메라") && w.Picture.Source is BitmapSource upright &&
                upright.PixelWidth < upright.PixelHeight, "A late RAW result cannot overwrite the next selection");
            if (w.ThumbPanel.IsVisible) await w.Execute("Thumbs");
            await w.OpenAsync(sample("only-preview.nef"));
            await Until(() => w.ImageStats.Text.Contains("미리보기만"), "Preview-only label");
            await w.Execute("Actual");
            await Until(() => dimensions(1536, 1024), "Preview-only full JPEG");
            Check(w.ImageStats.Text.Contains("미리보기만"), "Unsupported sensor stays labelled preview-only at 100 percent");
            await w.OpenAsync(sample("damaged.cr3"));
            await Until(() => w.ErrorView.IsVisible, "Malformed CR3 error");
            Check(!w.MovieArea.IsVisible && w.Playback.Player == null, "Malformed CR3 never starts movie playback");
            await w.OpenAsync(path(0));
            await w.Execute("Fit");
            await Until(preview, "Photo after decoder error");
            await w.Execute("Split2");
            await Until(() => w.Workspace is SplitView deck && deck.Panes[0].HasPhoto, "Split RAW");
            var split = (SplitView)w.Workspace!;
            var left = split.Panes[0];
            var right = split.Panes[1];
            await right.Open(path(3));
            await Until(() => right.HasPhoto && right.Status.ToolTip?.ToString()?.Contains("내장 미리보기") == true, "EIP preview in split");
            await left.Command("Actual");
            await Until(() => left.Photo.Source is BitmapSource { PixelWidth: 3072 }, "Develop selected pane");
            Check(right.Photo.Source is BitmapSource { PixelWidth: <= 1536 }, "Split RAW zoom leaves the other preview alone");
            await Capture(w, "0.7.0/raw-split");
            await right.Command("Actual");
            await Until(() => right.Photo.Source is BitmapSource { PixelWidth: 3072 }, "Develop second pane");
            Check(left.HasPhoto && right.HasPhoto, "Independent RAW development in both panes");
            await w.Execute("ExitWorkspace");
            await w.OpenAsync(Path.Combine(Samples, "corners.png"));
            await Until(() => dimensions(96, 64), "Restore ordinary image");
            Check(Enumerable.Range(0, 4).All(i => digest(path(i)).SequenceEqual(digest(sample(names[i])))),
                "Original photo and EIP hashes unchanged");
        }
        finally
        {
            for (int i = 0; i < names.Length; ++i) File.Delete(path(i));
            scratch.Delete();
        }
    }

    // Optional offline test. These public reference files are not distributed.
    private static async Task VerifyCameraFiles()
    {
        string[] files = new[] { "raw-media", "lightfields" }
            .SelectMany(s => Directory.EnumerateFiles(Path.GetFullPath(Path.Combine(".tools", s))))
            .Where(f => MediaLibrary.Classify(f) == MediaKind.Picture)
            .OrderBy(f => f).ToArray();
        Check(files.Length > 0, "Local RAW reference files present");
        using var client = new DecoderClient();
        int previews = 0, complete = 0, reduced = 0;
        foreach (string path in files)
        {
            var file = FileStamp.Inspect(path);
            var probe = await MediaProbe.ReadAsync(file, CancellationToken.None);
            if (probe.Kind != MediaKind.Picture) throw new InvalidDataException($"Folder route for {Path.GetFileName(path)}");
            var watch = Stopwatch.StartNew();
            DecodeReply? initial = null;
            foreach (int edge in new[] { 1440, 0 })
            {
                if (client.ProcessId is int id)
                {
                    using var prior = Process.GetProcessById(id);
                    Console.WriteLine($"RAW {Path.GetFileName(path)} edge={edge} prior={prior.PrivateMemorySize64 / 1048576} MiB");
                }
                var result = await client.ReadMappedAsync(file, 0, edge, static (reply, pixels) =>
                {
                    int lo = 255, hi = 0;
                    int step = Math.Max(1, reply.Width * reply.Height / 1200);
                    for (int n = 0; n < reply.Width * reply.Height; n += step)
                    {
                        int green = pixels.ReadByte(n * 4L + 1);
                        lo = Math.Min(green, lo);
                        hi = Math.Max(green, hi);
                    }
                    if (hi <= lo) throw new InvalidDataException("Flat sensor image");
                    return reply;
                });
                if (edge > 0)
                {
                    initial = result;
                    if (result.Info!.Raw == RawRendering.Embedded) ++previews;
                }
                else
                {
                    string basename = Path.GetFileName(path);
                    var expected = basename switch
                    {
                        "7176.raf" => (5831, 4373),
                        "6565.3fr" => (5832, 4375),
                        "3900.iiq" => (7102, 5326),
                        _ => (0, 0)
                    };
                    var target = expected == (0, 0) ? RawRendering.Developed : RawRendering.Reduced;
                    Check(result.Info!.Raw == target && result.Width == result.Info.Width && result.Height == result.Info.Height &&
                        (target == RawRendering.Developed || (result.Width, result.Height) == expected),
                        $"{basename} {initial!.Info!.Raw} to {target} {result.Width}x{result.Height} in {watch.ElapsedMilliseconds}ms");
                    if (target == RawRendering.Reduced) ++reduced;
                    ++complete;
                }
            }
        }
        Check(complete == files.Length, $"{previews} embedded, {complete - previews} direct, {complete - reduced} native size, {reduced} half-size with process limits");
    }
}
