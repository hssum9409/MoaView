using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using Viewer.Core;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Viewer.App;

internal static class VideoSnapshot
{
    public static VideoOrientation Orientation(MediaPlayer player)
    {
        using var media = player.Media;
        if (media != null)
            foreach (var track in media.Tracks)
                if (track.TrackType == TrackType.Video) return track.Data.Video.Orientation;
        return VideoOrientation.TopLeft;
    }

    public static bool SwapsAxes(VideoOrientation orientation) =>
        orientation is VideoOrientation.LeftTop or VideoOrientation.LeftBottom or VideoOrientation.RightTop or VideoOrientation.RightBottom;

    public static async Task SaveAsync(MediaPlayer? player, string path, BitmapSource? preview = null)
    {
        if (File.Exists(path)) throw new IOException("이미 존재하는 파일입니다.");
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var raw = Path.Combine(folder, $".moaview-{Guid.NewGuid():N}.tmp");
        try
        {
            // LibVLC emits the unrotated video pixels. Never hand the user's
            // destination to the native library, which could overwrite it.
            if (preview != null)
            {
                await Task.Run(() => Encode(raw, preview));
                File.Move(raw, path, overwrite: false);
                return;
            }
            ArgumentNullException.ThrowIfNull(player);
            var orientation = Orientation(player);
            if (!player.TakeSnapshot(0, raw, 0, 0)) throw new IOException("캡처를 시작할 수 없습니다.");
            await Task.Run(async () =>
            {
                for (int attempt = 0; attempt < 120; attempt++)
                {
                    if (Complete(raw))
                    {
                        if (orientation != VideoOrientation.TopLeft) Encode(raw, Orient(Read(raw), orientation));
                        File.Move(raw, path, overwrite: false);
                        return;
                    }
                    await Task.Delay(25);
                }
                throw new IOException("동영상 프레임이 준비되지 않았습니다.");
            });
        }
        finally
        {
            try { File.Delete(raw); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool Complete(string file)
    {
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
            if (stream.Length < 32) return false;
            stream.Seek(-8, SeekOrigin.End);
            Span<byte> end = stackalloc byte[8];
            stream.ReadExactly(end);
            return end[..4].SequenceEqual("IEND"u8);
        }
        catch (IOException) { return false; }
    }

    // libvlc's clock can lag behind a paused frame. Capture a tiny unrotated
    // fingerprint once per pause so that the first step starts at the visible frame.
    public static async Task<byte[]?> SampleAsync(MediaPlayer player, CancellationToken token)
    {
        const int w = VideoFrameReader.SampleWidth, h = VideoFrameReader.SampleHeight;
        var path = Path.Combine(Path.GetTempPath(), $"moaview-sample-{Guid.NewGuid():N}.png");
        try
        {
            if (!player.TakeSnapshot(0, path, w, h)) return null;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                if (Complete(path))
                {
                    BitmapSource frame = Read(path);
                    if (frame.PixelWidth != w || frame.PixelHeight != h)
                        frame = new TransformedBitmap(frame, new ScaleTransform((double)w / frame.PixelWidth, (double)h / frame.PixelHeight));
                    var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                    var pixels = new byte[w * h * 4];
                    bgra.CopyPixels(pixels, w * 4, 0);
                    return pixels;
                }
                await Task.Delay(15, token);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
        finally
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static BitmapSource Read(string temp)
    {
        using var input = File.OpenRead(temp);
        return new PngBitmapDecoder(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
    }

    public static BitmapSource Orient(BitmapSource frame, VideoOrientation orientation)
    {
        var (angle, x, y) = orientation switch
        {
            VideoOrientation.TopRight => (0, -1, 1),
            VideoOrientation.BottomLeft => (0, 1, -1),
            VideoOrientation.BottomRight => (180, 1, 1),
            VideoOrientation.LeftTop => (90, -1, 1),
            VideoOrientation.LeftBottom => (-90, 1, 1),
            VideoOrientation.RightTop => (90, 1, 1),
            VideoOrientation.RightBottom => (90, 1, -1),
            _ => (0, 1, 1)
        };
        if (angle != 0) frame = new TransformedBitmap(frame, new RotateTransform(angle));
        if (x < 0 || y < 0) frame = new TransformedBitmap(frame, new ScaleTransform(x, y));
        frame.Freeze();
        return frame;
    }

    private static void Encode(string temp, BitmapSource frame)
    {
        var output = new PngBitmapEncoder();
        output.Frames.Add(BitmapFrame.Create(frame));
        using var target = File.Create(temp);
        output.Save(target);
    }
}
