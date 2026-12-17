using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.Imaging;

// File-backed inputs are mapped read-only. Visiting a thumbnail need not read
// hundreds of MB of sensor data. ZIP entries stay pinned until the decoder closes.
internal sealed unsafe class RawDecoder : PictureDecoder
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Description
    {
        public int Width, Height, Flip, Bits;
        public float Iso, Aperture, Shutter, Focal;
        public long Time;
        public fixed byte Camera[160];
    }

    private const string Library = "MoaRaw.dll";
    [DllImport(Library)] private static extern nint MoaRaw_Open(nint input, ulong length, out Description info);
    [DllImport(Library)] private static extern nint MoaRaw_OpenBayer(nint input, int width, int height, int pattern, int bits, int black);
    [DllImport(Library)] private static extern nint MoaRaw_Preview(nint handle, int edge, out int size, out int width, out int height, out int type);
    [DllImport(Library)] private static extern int MoaRaw_Develop(nint handle, int half, out int width, out int height);
    [DllImport(Library)] private static extern int MoaRaw_Copy(nint handle, nint buffer, int length);
    [DllImport(Library)] private static extern void MoaRaw_Close(nint handle);

    private readonly MemoryMappedViewAccessor? _view;
    private readonly byte[]? _archive;
    private readonly nint _address;
    private readonly int _length;
    private readonly int _flip;
    private readonly LightField? _lightField;
    private PackedSensor? _sensor;
    private readonly bool _casio, _allowPreview, _reduced;
    private nint _handle;
    private bool _disposed;
    private PictureInfo _info;
    public override PictureInfo Info => _info;

    public static RawDecoder Map(FileStream input, string path)
    {
        // A Windows mapping can round its capacity to a page. CIFF, X3F and Pi
        // RAW store directories relative to the actual end of the file.
        long length = input.Length;
        if (length > PixelLimits.MaxRawBytes) throw new InvalidDataException("RAW 파일 크기가 512 MiB를 넘습니다.");
        using var map = MemoryMappedFile.CreateFromFile(input, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, true);
        var view = map.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
        try
        {
            return new(view.SafeMemoryMappedViewHandle.DangerousGetHandle() + checked((int)view.PointerOffset),
                checked((int)length), path, view, null);
        }
        catch { view.Dispose(); throw; }
    }

    public static RawDecoder OpenPinned(byte[] data, string path)
    {
        fixed (byte* address = data) return new((nint)address, data.Length, path, null, data);
    }

    private RawDecoder(nint address, int length, string path, MemoryMappedViewAccessor? view, byte[]? archive)
    {
        _view = view;
        _archive = archive;
        _address = address;
        _length = length;
        string format = MediaLibrary.IsRaw(path) ? Path.GetExtension(path)[1..].ToUpperInvariant() : "RAW";
        _allowPreview = MediaLibrary.IsRaw(path);
        var bytes = new ReadOnlySpan<byte>((void*)address, length);
        if (CasioCamera.Recognizes(bytes))
        {
            _casio = true;
            _info = new("CAM", 320, 240, Camera: "Casio QV", Details: "카메라 내장 압축 사진", Color: "sRGB");
            return;
        }
        _lightField = LightField.Inspect(bytes);
        if (_lightField is { } field)
        {
            _info = new(format, field.Width, field.Height, Depth: field.Bits, Camera: field.Camera, Details: LightField.Details);
            return;
        }
        _sensor = PackedSensor.TryRead(bytes);
        if (_sensor is { } sensor)
        {
            _info = new(format, sensor.Width, sensor.Height, Depth: sensor.Bits, Camera: sensor.Camera, Details: sensor.Details);
            return;
        }
        _info = new(format, 1, 1);
        _handle = MoaRaw_Open(address, (ulong)length, out var d);
        if (_handle == 0) return;
        try
        {
            _flip = d.Flip;
            var camera = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(d.Camera, 160)).Split('\0')[0].Trim();
            var exposure = new List<string>();
            if (d.Focal is > 0 and <= 20000) exposure.Add($"{d.Focal:0.#} mm");
            if (d.Aperture is > 0 and <= 256) exposure.Add($"f/{d.Aperture:0.#}");
            if (d.Shutter is >= 1 and < 86400) exposure.Add($"{d.Shutter:0.##}초");
            else if (d.Shutter is >= 0.0000001f and < 1) exposure.Add($"1/{1 / d.Shutter:0}초");
            if (d.Iso is > 0 and <= 10000000) exposure.Add($"ISO {d.Iso:0}");
            string? date = d.Time is > 0 and < 253402214400
                ? DateTimeOffset.FromUnixTimeSeconds(d.Time).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss") : null;
            // Preserve the 100 MP bitmap and process-memory ceilings. For larger Bayer
            // backs a 2x2 group can be developed directly into one RGB pixel.
            _reduced = (long)d.Width * d.Height is > PixelLimits.MaxPixels and <= 200_000_000;
            if (_reduced) exposure.Add($"센서 {d.Width:N0} × {d.Height:N0} · 가로·세로 ½ 현상");
            _info = new(format, _reduced ? (d.Width + 1) / 2 : d.Width, _reduced ? (d.Height + 1) / 2 : d.Height, Depth: d.Bits is > 0 and <= 32 ? d.Bits : 16,
                Camera: camera.Length == 0 ? null : string.Concat(camera.Where(c => !char.IsControl(c))),
                Date: date, Details: exposure.Count == 0 ? null : string.Join("  ·  ", exposure));
        }
        catch { Dispose(); throw; }
    }

    public override Frame Read(int index = 0, int maxEdge = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (index != 0) throw Invalid();
        try
        {
            if (_casio)
            {
                byte[] camera = CasioCamera.Read(new ReadOnlySpan<byte>((void*)_address, _length));
                var displayed = new TransformedBitmap(FromPixels(camera, 480, 240), new ScaleTransform(2d / 3, 1));
                _info = _info with { Raw = RawRendering.Developed };
                return Raster(displayed, _info, maxEdge);
            }
            if (_lightField is { } field)
            {
                var data = new ReadOnlySpan<byte>((void*)_address, _length);
                if (maxEdge > 0 && field.PreviewSize > 0)
                {
                    try { return ShowPreview(ReadJpeg(data.Slice(field.PreviewStart, field.PreviewSize), maxEdge), maxEdge, false); }
                    catch (Exception ex) when (PreviewError(ex)) { }
                }
                _sensor ??= field.ReadSensor(data);
            }
            // Development releases its scratch buffers immediately. A later Read
            // on this same instance reopens the still-mapped input, never a stale handle.
            if (_handle == 0 && _sensor == null && _info.Raw is RawRendering.Developed or RawRendering.Reduced)
                _handle = MoaRaw_Open(_address, (ulong)_length, out _);
            if (_sensor is { } sensor && _handle == 0)
            {
                fixed (ushort* samples = sensor.Samples)
                    _handle = MoaRaw_OpenBayer((nint)samples, sensor.Width, sensor.Height, sensor.Pattern, sensor.Bits, sensor.Black);
                if (_handle == 0) throw Invalid();
            }
            if (_handle != 0)
            {
                if (maxEdge > 0 && _sensor == null)
                {
                    try
                    {
                        var ptr = MoaRaw_Preview(_handle, maxEdge, out int length, out int width, out int height, out int type);
                        if (ptr != 0)
                        {
                            var bytes = new ReadOnlySpan<byte>((void*)ptr, length);
                            BitmapSource bitmap;
                            if (type == 0)
                            {
                                bitmap = ReadJpeg(bytes, maxEdge);
                                JpegSize(bytes, out width, out height, out _);
                            }
                            else
                            {
                                PixelLimits.Length(width, height);
                                bitmap = BitmapSource.Create(width, height, 96, 96, type == 1 ? PixelFormats.Gray8 : PixelFormats.Rgb24,
                                    null, ptr, length, checked(width * type));
                            }
                            return ShowPreview(bitmap, maxEdge, false, width, height);
                        }
                    }
                    catch (Exception ex) when (PreviewError(ex))
                    { /* The sensor image can be intact when a manufacturer's preview is damaged. */ }
                }
                bool half = _reduced || (maxEdge > 0 && Math.Max(_info.Width, _info.Height) >= maxEdge * 2);
                if ((long)_info.Width * _info.Height <= PixelLimits.MaxPixels &&
                    MoaRaw_Develop(_handle, half ? 1 : 0, out int w, out int h) != 0)
                {
                    var pixels = GC.AllocateUninitializedArray<byte>(PixelLimits.Length(w, h));
                    fixed (byte* p = pixels)
                        if (MoaRaw_Copy(_handle, (nint)p, pixels.Length) == 0) throw Invalid();
                    // Free the RAW working set before mapping the result back to WPF.
                    CloseDecoder();
                    int targetW = half && !_reduced ? _info.Width : w, targetH = half && !_reduced ? _info.Height : h;
                    PixelLimits.Length(targetW, targetH);
                    _info = _info with
                    {
                        Width = targetW,
                        Height = targetH,
                        Raw = _reduced ? RawRendering.Reduced : RawRendering.Developed,
                        Color = _sensor == null ? "sRGB" : "센서 RGB · 근사 색상"
                    };
                    if (maxEdge <= 0 || maxEdge >= Math.Max(w, h)) return new(_info, w, h, 0, pixels);
                    return Raster(FromPixels(pixels, w, h), _info, maxEdge);
                }
            }

            // Unsupported sensor compression can still leave a usable JPEG.
            // Report its own dimensions and explicitly mark it as preview-only.
            if (!_allowPreview && _handle == 0) throw Invalid();
            var embedded = FindJpeg(new ReadOnlySpan<byte>((void*)_address, _length));
            if (!embedded.IsEmpty && JpegSize(embedded, out int previewWidth, out int previewHeight, out _))
                return ShowPreview(ReadJpeg(embedded, maxEdge), maxEdge, true, previewWidth, previewHeight);
            throw new InvalidDataException("이 카메라 RAW를 현상할 수 없고 읽을 수 있는 미리보기도 없습니다.");
        }
        finally { GC.KeepAlive(this); }
    }

    private static bool PreviewError(Exception ex) => ex is ArgumentException or IOException or InvalidDataException or
        NotSupportedException or COMException or FormatException;

    private Frame ShowPreview(BitmapSource image, int edge, bool previewOnly, int originalWidth = 0, int originalHeight = 0)
    {
        int flip = _flip;
        if ((flip & 4) != 0 && (_info.Width > _info.Height) == (image.PixelWidth > image.PixelHeight) &&
            _info.Width != _info.Height) flip = 0; // already rotated by the camera
        if ((flip & 4) != 0) (originalWidth, originalHeight) = (originalHeight, originalWidth);
        image = flip switch
        {
            1 => Orient(image, 0, 1),
            2 => Orient(image, 0, 2),
            3 => Orient(image, 2, 0),
            4 => Orient(image, 1, 1),
            5 => Orient(image, 3, 0),
            6 => Orient(image, 1, 0),
            7 => Orient(image, 1, 2),
            _ => image
        };
        previewOnly |= _info.Width > PixelLimits.MaxDimension || _info.Height > PixelLimits.MaxDimension ||
            (long)_info.Width * _info.Height > PixelLimits.MaxPixels;
        _info = _info with
        {
            Width = previewOnly ? Math.Max(originalWidth, image.PixelWidth) : _info.Width,
            Height = previewOnly ? Math.Max(originalHeight, image.PixelHeight) : _info.Height,
            Raw = previewOnly ? RawRendering.PreviewOnly : RawRendering.Embedded,
            Color = "카메라 미리보기"
        };
        return Raster(image, _info, edge, 0);
    }

    private static BitmapSource ReadJpeg(ReadOnlySpan<byte> encoded, int edge)
    {
        if (!JpegSize(encoded, out int w, out int h, out _)) throw Invalid();
        PixelLimits.Length(w, h);
        using var input = new MemoryStream(encoded.ToArray(), false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = input;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        if (edge > 0 && Math.Max(w, h) > edge)
        {
            if (w >= h) bitmap.DecodePixelWidth = edge;
            else bitmap.DecodePixelHeight = edge;
        }
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    // Skip APP/EXIF sections before looking for the end of the main JPEG,
    // so a nested EXIF thumbnail cannot truncate the returned image.
    private static bool JpegSize(ReadOnlySpan<byte> data, out int width, out int height, out int scan)
    {
        width = height = scan = 0;
        if (data.Length < 12 || data[0] != 255 || data[1] != 216) return false;
        for (int offset = 2, markers = 0; markers < 512 && offset <= data.Length - 4; markers++)
        {
            if (data[offset++] != 255) return false;
            while (offset < data.Length - 2 && data[offset] == 255) offset++;
            if (offset > data.Length - 3) return false;
            int id = data[offset++];
            int size = BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
            if (size < 2 || size > data.Length - offset) return false;
            if (id is 0xc0 or 0xc1 or 0xc2 && size >= 8)
            {
                height = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 3)..]);
                width = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 5)..]);
            }
            if (id == 0xda)
            {
                scan = offset + size;
                return width > 0 && height > 0 && (long)width * height <= PixelLimits.MaxPixels;
            }
            offset += size;
        }
        return false;
    }

    private static ReadOnlySpan<byte> FindJpeg(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> best = default;
        long largest = 0;
        for (int i = 0; i < 256 && data.Length > 12; i++)
        {
            int start = data.IndexOf(new byte[] { 255, 216, 255 });
            if (start < 0) break;
            data = data[start..];
            var candidate = data[..Math.Min(data.Length, 64 << 20)];
            if (JpegSize(candidate, out var w, out var h, out int scan) && (long)w * h > largest)
            {
                int end = candidate[scan..].IndexOf(new byte[] { 255, 217 });
                if (end >= 0)
                {
                    best = candidate[..(scan + end + 2)];
                    largest = (long)w * h;
                    data = data[best.Length..];
                    continue;
                }
            }
            data = data[3..];
        }
        return best;
    }

    private void CloseDecoder()
    {
        if (_handle != 0) MoaRaw_Close(_handle);
        _handle = 0;
        GC.KeepAlive(_archive);
        GC.KeepAlive(_sensor);
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CloseDecoder();
        _sensor = null;
        _view?.Dispose();
    }
}
