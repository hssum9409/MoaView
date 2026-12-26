using System.Buffers.Binary;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.Imaging;

public abstract class PictureDecoder : IDisposable
{
    public bool IncludeHdr { get; set; }
    public abstract PictureInfo Info { get; }
    public abstract Frame Read(int index = 0, int maxEdge = 0);

    // Only the single-request decode host may borrow pixels. It copies them
    // into the mapping before the next read. Public Read always owns its result.
    internal virtual Frame ReadForTransfer(int index, int maxEdge) => Read(index, maxEdge);

    public virtual void Dispose() { }

    public static PictureDecoder Open(string path)
    {
        if (Path.GetExtension(path).Equals(".eip", StringComparison.OrdinalIgnoreCase))
        {
            var stamp = FileStamp.Inspect(path);
            var entry = PhotoArchive.List(stamp).FirstOrDefault(p => MediaLibrary.IsRaw(p.Name) &&
                !Path.GetExtension(p.Name).Equals(".eip", StringComparison.OrdinalIgnoreCase));
            if (entry == null) throw new InvalidDataException("EIP에 읽을 수 있는 RAW 원본이 없습니다.");
            return OpenArchivePicture(stamp, entry.Ordinal);
        }
        byte[] data;
        using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (input.Length < 8) throw Invalid();
            if (MediaLibrary.IsRaw(path) || MediaLibrary.Classify(path) == MediaKind.Audio)
            {
                Span<byte> header = stackalloc byte[4096];
                int n = input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
                var probe = MediaProbe.Identify(header[..n], path);
                if (probe.Format == "RAW") return RawDecoder.Map(input, path);
                input.Position = 0;
                if (probe.Kind == MediaKind.Audio) return AlbumCover.Open(input);
            }
            if (input.Length > PixelLimits.MaxBytes) throw new InvalidDataException("이미지 파일 크기가 256 MiB를 넘습니다.");
            data = GC.AllocateUninitializedArray<byte>(checked((int)input.Length), pinned: true);
            input.ReadExactly(data);
        }

        return FromPinnedData(data, path);
    }

    public static PictureDecoder OpenArchivePicture(FileStamp stamp, int ordinal)
    {
        var data = PhotoArchive.ReadPhoto(stamp, ordinal, out var name);
        return FromPinnedData(data, name);
    }

    internal static PictureDecoder FromPinnedData(byte[] data, string path)
    {
        var probe = MediaProbe.Identify(data, path);
        if (probe.Kind != MediaKind.Picture) throw Invalid();
        switch (probe.Format)
        {
            case "RAW": return RawDecoder.OpenPinned(data, path);
            case "WebP": return new WebpDecoder(data);
            case "AVIF": return new AvifDecoder(data);
            case "HEIC":
                if (!PlaybackComponents.Windows) return new HeifDecoder(data);
                try { return new WicDecoder(data, "HEIC"); }
                catch (Exception ex) when (ex is NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException)
                {
                    throw new InvalidDataException("Windows HEIF·HEVC 확장 또는 F2의 확장 미디어 구성 요소가 필요합니다.", ex);
                }
            case "GIF": return new GifDecoder(data);
            case "PNG":
                if (data.Length < 33) throw Invalid();
                PixelLimits.Length(BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20)));
                if (AnimatedPng.IsAnimated(data, out var signal)) return new AnimatedPng(data);
                return new WicDecoder(data, probe.Format, signal);
        }
        try { return new WicDecoder(data, probe.Format); }
        catch (Exception ex) when (probe.Format == "TIFF" &&
            ex is NotSupportedException or IOException or FileFormatException or InvalidDataException or ArgumentException)
        {
            // Some older Kodak cameras store sensor planes in TIFF SubIFDs.
            return RawDecoder.OpenPinned(data, path);
        }
    }

    protected static InvalidDataException Invalid() => new("지원하지 않는 형식이거나 손상된 이미지입니다.");

    protected static BitmapSource FromPixels(byte[] data, int w, int h) =>
        BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, data, checked(w * 4));

    protected static Frame Raster(BitmapSource image, PictureInfo info, int edge, int delay = 0)
    {
        PixelLimits.Length(image.PixelWidth, image.PixelHeight);
        int longest = Math.Max(image.PixelWidth, image.PixelHeight);
        if (edge > 0 && edge < longest)
        {
            double scale = (double)edge / longest;
            image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        }
        if (image.Format != PixelFormats.Bgra32)
            image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int width = image.PixelWidth, height = image.PixelHeight;
        byte[] data = GC.AllocateUninitializedArray<byte>(PixelLimits.Length(width, height));
        image.CopyPixels(data, width * 4, 0);
        return new Frame(info, width, height, delay, data);
    }

    protected static Frame Raster(byte[] bgra, PictureInfo info, int edge, int delay, bool owned)
    {
        if (edge == 0 || edge >= Math.Max(info.Width, info.Height))
            return new Frame(info, info.Width, info.Height, delay, owned ? bgra : (byte[])bgra.Clone());
        return Raster(FromPixels(bgra, info.Width, info.Height), info, edge, delay);
    }

    protected static BitmapSource Orient(BitmapSource image, int turns, int mirror)
    {
        if (turns != 0) image = new TransformedBitmap(image, new RotateTransform(90 * turns));
        if (mirror != 0) image = new TransformedBitmap(image, new ScaleTransform(mirror == 1 ? -1 : 1, mirror == 2 ? -1 : 1));
        return image;
    }
}
