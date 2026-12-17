using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.Imaging;

public interface IOriginalRaster
{
    void CopyOriginal(nint destination, int capacity);
}

internal sealed class WicDecoder : PictureDecoder, IOriginalRaster
{
    private readonly byte[] _data;
    private readonly BitmapDecoder _decoder;
    private readonly BitmapFrame _first;
    private readonly string _format;
    private readonly PngSignal? _signal;
    public override PictureInfo Info { get; }

    public WicDecoder(byte[] data, string format, PngSignal? signal = null)
    {
        _signal = signal;
        _data = data;
        _format = format;
        var source = new MemoryStream(data, writable: false);
        const BitmapCreateOptions options = BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreImageCache;
        const BitmapCacheOption cache = BitmapCacheOption.None;
        _decoder = format switch
        {
            "JPEG" => new JpegBitmapDecoder(source, options, cache),
            "BMP" => new BmpBitmapDecoder(source, options, cache),
            "PNG" => new PngBitmapDecoder(source, options, cache),
            "ICO" => new IconBitmapDecoder(source, options, cache),
            "TIFF" => new TiffBitmapDecoder(source, options, cache),
            "HEIC" => BitmapDecoder.Create(source, options, cache),
            _ => throw Invalid()
        };
        if (_decoder.Frames.Count is 0 or > PixelLimits.MaxFrames) throw Invalid();
        _first = format == "ICO" ? _decoder.Frames.MaxBy(f => (long)f.PixelWidth * f.PixelHeight * 64 + f.Format.BitsPerPixel)! : _decoder.Frames[0];
        Info = Describe(_first);
    }

    private PictureInfo Describe(BitmapFrame frame)
    {
        int w = frame.PixelWidth, h = frame.PixelHeight;
        PixelLimits.Length(w, h);
        var meta = Metadata.Of(frame);
        if (Metadata.Orientation(meta) is >= 5 and <= 8) (w, h) = (h, w);
        string? color = null;
        try
        {
            if (frame.ColorContexts is { Count: > 0 }) color = "ICC → sRGB";
        }
        catch (Exception ex) when (Metadata.IsUnsupported(ex)) { color = "ICC를 읽지 못해 기본 색상 적용"; }
        if (_signal is { } png) color = NativeColor.Describe(png.Primaries, png.Transfer, null);
        return new PictureInfo(_format, w, h, _format == "TIFF" ? _decoder.Frames.Count : 1, 1,
            frame.Format.BitsPerPixel is 48 or 64 ? 16 : 8,
            Metadata.Text(() => meta?.CameraModel), Metadata.Text(() => meta?.DateTaken),
            Metadata.Exposure(meta), Metadata.Location(meta), Color: color, Transfer: _signal?.Transfer ?? 0);
    }

    public override Frame Read(int index = 0, int maxEdge = 0)
    {
        if ((uint)index >= Info.Count) throw Invalid();
        var frame = index == 0 ? _first : _decoder.Frames[index];
        var info = index == 0 ? Info : Describe(frame);
        var decoded = Prepare(frame, maxEdge);
        if (_signal is not { } signal) return Raster(decoded, info, maxEdge);
        if (decoded.Format != PixelFormats.Rgba64)
            decoded = new FormatConvertedBitmap(decoded, PixelFormats.Rgba64, null, 0);
        int w = decoded.PixelWidth, h = decoded.PixelHeight;
        var data = GC.AllocateUninitializedArray<byte>(PixelLimits.Length(w, h) * 2);
        decoded.CopyPixels(data, w * 8, 0);
        if (signal.Narrow)
        {
            var samples = MemoryMarshal.Cast<byte, ushort>(data.AsSpan());
            int step = info.Depth == 16 ? 256 : 257;
            for (int i = 0; i < samples.Length; i += 4)
                for (int c = 0; c < 3; c++)
                {
                    long code = Math.Clamp(samples[i + c] - 16 * step, 0, 219 * step);
                    samples[i + c] = (ushort)((code * 65535 + 219 * step / 2) / (219 * step));
                }
        }
        return NativeColor.HighPrecision(info, data, w, h, signal.Primaries, null, 0, IncludeHdr, maxEdge,
            new System.Windows.Int32Rect(0, 0, w, h));
    }

    public void CopyOriginal(nint destination, int capacity)
    {
        var image = Prepare(_first, 0);
        if (image.PixelWidth != Info.Width || image.PixelHeight != Info.Height ||
            capacity != PixelLimits.Length(Info.Width, Info.Height)) throw Invalid();
        if (image.Format != PixelFormats.Bgra32)
            image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        image.CopyPixels(System.Windows.Int32Rect.Empty, destination, capacity, Info.Width * 4);
    }

    private BitmapSource Prepare(BitmapFrame frame, int maxEdge)
    {
        BitmapSource decoded = frame;
        if (_format == "JPEG" && maxEdge > 0 && maxEdge < Math.Max(frame.PixelWidth, frame.PixelHeight))
        {
            using var stream = new MemoryStream(_data, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            if (frame.PixelWidth >= frame.PixelHeight) image.DecodePixelWidth = maxEdge;
            else image.DecodePixelHeight = maxEdge;
            image.EndInit();
            image.Freeze();
            decoded = image;
        }
        else if (_signal == null)
        {
            try
            {
                if (frame.ColorContexts is { Count: > 0 } colors)
                    decoded = new ColorConvertedBitmap(frame, colors[0], new ColorContext(PixelFormats.Bgra32), PixelFormats.Bgra32);
            }
            catch (Exception ex) when (Metadata.IsUnsupported(ex)) { decoded = frame; }
        }
        var (turns, mirror) = Metadata.Orientation(Metadata.Of(frame)) switch
        {
            2 => (0, 1),
            3 => (2, 0),
            4 => (0, 2),
            5 => (1, 1),
            6 => (1, 0),
            7 => (1, 2),
            8 => (3, 0),
            _ => (0, 0)
        };
        return Orient(decoded, turns, mirror);
    }
}

internal static class Metadata
{
    internal static bool IsUnsupported(Exception ex) => ex is ArgumentException or InvalidOperationException or NotSupportedException
        or COMException or IOException or FormatException or OverflowException;
    public static BitmapMetadata? Of(BitmapFrame frame)
    {
        try { return frame.Metadata as BitmapMetadata; }
        catch (Exception ex) when (IsUnsupported(ex)) { return null; }
    }

    public static object? Query(BitmapMetadata? meta, string name)
    {
        try { return meta?.GetQuery(name); }
        catch (Exception ex) when (IsUnsupported(ex)) { return null; }
    }

    public static string? Text(Func<string?> read)
    {
        try { return read()?.Trim() is { Length: > 0 } s ? s[..Math.Min(s.Length, 160)] : null; }
        catch (Exception ex) when (IsUnsupported(ex)) { return null; }
    }

    private static object? Tag(BitmapMetadata? m, string path) =>
        Query(m, "/app1/ifd/" + path) ?? Query(m, "/ifd/" + path);
    public static int Orientation(BitmapMetadata? m) => Tag(m, "{ushort=274}") is ushort n ? n : 1;
    private static double Value(ulong r) => r >> 32 == 0 ? 0 : (double)(uint)r / (r >> 32);

    public static string? Exposure(BitmapMetadata? meta)
    {
        var details = new List<string>();
        if (Tag(meta, "exif/{ushort=33437}") is ulong f && Value(f) > 0) details.Add($"ƒ/{Value(f):0.#}");
        if (Tag(meta, "exif/{ushort=33434}") is ulong t && Value(t) > 0)
            details.Add(Value(t) < 1 ? $"1/{1 / Value(t):0} s" : $"{Value(t):0.##} s");
        if (Tag(meta, "exif/{ushort=34855}") is ushort iso) details.Add($"ISO {iso}");
        return details.Count == 0 ? null : string.Join(" · ", details);
    }

    public static string? Location(BitmapMetadata? meta)
    {
        if (Tag(meta, "gps/{ushort=2}") is not ulong[] { Length: 3 } lat ||
            Tag(meta, "gps/{ushort=4}") is not ulong[] { Length: 3 } lon) return null;
        double Coordinate(ulong[] parts) => Value(parts[0]) + Value(parts[1]) / 60 + Value(parts[2]) / 3600;
        var ns = Tag(meta, "gps/{ushort=1}") as string;
        var ew = Tag(meta, "gps/{ushort=3}") as string;
        if (ns is not ("N" or "S") || ew is not ("W" or "E")) return null;
        return string.Create(CultureInfo.InvariantCulture, $"{Coordinate(lat):F5}° {ns}, {Coordinate(lon):F5}° {ew}");
    }
}
