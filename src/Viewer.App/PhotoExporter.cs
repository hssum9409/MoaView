using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.App;

internal sealed record CopyResult(string Target, int Saved, IReadOnlyList<string> Failures, bool Cancelled);

internal static class PhotoExporter
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CreateDirectoryW(string path, nint attributes);

    internal static async Task<CopyResult> Run(CopyPlan plan, string parent, IProgress<int> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string target = plan.Destination(parent);
        // Reserve a fresh output folder as one operation, including when two
        // exports race between preview and the user's click.
        if (!CreateDirectoryW(target, 0)) throw new InvalidDataException("새 출력 폴더를 만들 수 없습니다. 이름과 쓰기 권한을 확인하세요.");
        var failed = new List<string>();
        int saved = 0;
        using var decoder = new DecoderClient();
        foreach (var item in plan.Items)
        {
            if (token.IsCancellationRequested) break;
            try
            {
                CopyPlan.ValidateName(item.Output);
                if (MediaLibrary.LocalPath(item.Source) is not { } path) throw new InvalidDataException();
                var stamp = FileStamp.Inspect(path);
                string pending = Path.Combine(target, $".moaview-{Guid.NewGuid():N}.tmp");
                bool created = false;
                try
                {
                    var pixels = plan.Format == CopyFormat.Original ? null : await decoder.ReadAsync(stamp, 0, plan.Edge, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        if (pixels != null) Encode(file, pixels, plan);
                        else
                        {
                            using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                            await source.CopyToAsync(file, token).ConfigureAwait(false);
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    if (FileStamp.Inspect(path) != stamp) throw new IOException("입력 파일이 변경되었습니다.");
                    File.Move(pending, Path.Combine(target, item.Output), overwrite: false);
                    created = false;
                    saved++;
                }
                finally { if (created) File.Delete(pending); }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                TimeoutException or COMException or InvalidOperationException or NotSupportedException or ArgumentException)
            { failed.Add(item.Source + "  ·  " + MainWindow.ErrorReason(ex)); }
            progress.Report(saved + failed.Count);
        }
        return new(target, saved, failed, token.IsCancellationRequested);
    }

    private static void Encode(Stream output, Frame frame, CopyPlan plan)
    {
        bool jpeg = plan.Format == CopyFormat.Jpeg;
        if (jpeg)
        {
            // JPEG has no alpha channel. Flatten straight BGRA onto white.
            var pixels = frame.Pixels;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int a = pixels[i + 3];
                if (a == 255) continue;
                for (int c = 0; c < 3; c++)
                    pixels[i + c] = (byte)((pixels[i + c] * a + 127) / 255 + 255 - a);
                pixels[i + 3] = 255;
            }
        }
        var image = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Pixels, frame.Width * 4);
        BitmapEncoder encoder = jpeg ? new JpegBitmapEncoder { QualityLevel = plan.Quality } : new PngBitmapEncoder();
        // The isolated decoder already applied source orientation and produced
        // SDR pixels. Creating a fresh frame drops embedded GPS and EXIF.
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(output);
    }
}
