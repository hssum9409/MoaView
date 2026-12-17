using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.Imaging;

internal sealed unsafe class AvifDecoder : PictureDecoder
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public int Width, Height, Depth, Frames, Plays, Rotation, Mirror, Left, Top, CropWidth, CropHeight, Transfer, Primaries, IccSize;
    }

    [DllImport("MoaAvif", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint moa_open(byte* data, nuint length, out Header header);
    [DllImport("MoaAvif", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_read(nint decoder, uint index, byte* output, int w, int h, nuint length, out double seconds, int high);
    [DllImport("MoaAvif", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_avif_profile(nint decoder, byte* bytes, nuint size);
    [DllImport("MoaAvif", CallingConvention = CallingConvention.Cdecl)]
    private static extern void moa_close(nint decoder);

    private readonly byte[] _input;
    private readonly Header _header;
    private readonly byte[]? _icc;
    private nint _decoder;
    public override PictureInfo Info { get; }

    public AvifDecoder(byte[] pinned)
    {
        _input = pinned;
        fixed (byte* data = pinned) _decoder = moa_open(data, (nuint)pinned.Length, out _header);
        if (_decoder == 0) throw Invalid();
        try
        {
            var h = _header;
            PixelLimits.Length(h.Width, h.Height);
            PixelLimits.Length(h.CropWidth, h.CropHeight);
            bool rotate = h.Rotation % 2 != 0;
            if (h.IccSize is > 0 and <= 4194304)
            {
                var bytes = new byte[h.IccSize];
                fixed (byte* profile = bytes)
                    if (moa_avif_profile(_decoder, profile, (nuint)bytes.Length) != 0) _icc = bytes;
            }
            Info = new PictureInfo("AVIF", rotate ? h.CropHeight : h.CropWidth, rotate ? h.CropWidth : h.CropHeight,
                h.Frames, h.Plays, h.Depth, Color: NativeColor.Describe(h.Primaries, h.Transfer, _icc), Transfer: h.Transfer);
        }
        catch { Dispose(); throw; }
    }

    public override Frame Read(int index = 0, int maxEdge = 0)
    {
        var h = _header;
        if (_decoder == 0 || (uint)index >= h.Frames) throw Invalid();
        bool high = h.Depth > 8 || Info.Hdr;
        byte[] pixels = GC.AllocateUninitializedArray<byte>(PixelLimits.Length(h.Width, h.Height) * (high ? 2 : 1));
        double seconds;
        fixed (byte* output = pixels)
            if (moa_read(_decoder, (uint)index, output, h.Width, h.Height, (nuint)pixels.Length, out seconds, high ? 1 : 0) == 0) throw Invalid();
        GC.KeepAlive(_input);
        int delay = Info.Animated ? Math.Clamp((int)Math.Round(seconds * 1000), 10, 60000) : 0;
        var crop = new Int32Rect(h.Left, h.Top, h.CropWidth, h.CropHeight);
        if (high) return NativeColor.HighPrecision(Info, pixels, h.Width, h.Height, h.Primaries, _icc, delay,
            IncludeHdr, maxEdge, crop, h.Rotation, h.Mirror);
        Frame frame;
        if (h.Width == h.CropWidth && h.Height == h.CropHeight && h.Mirror == 0 && h.Rotation == 0)
            frame = Raster(pixels, Info, maxEdge, delay, true);
        else
        {
            BitmapSource image = FromPixels(pixels, h.Width, h.Height);
            if (h.CropWidth != h.Width || h.CropHeight != h.Height) image = new CroppedBitmap(image, crop);
            frame = Raster(Orient(image, h.Rotation, h.Mirror), Info, maxEdge, delay);
        }
        return NativeColor.Convert(Info, frame.Width, frame.Height, delay, frame.Pixels, false, h.Primaries, _icc, IncludeHdr);
    }

    public override void Dispose()
    {
        if (_decoder != 0) moa_close(_decoder);
        _decoder = 0;
        GC.KeepAlive(_input);
    }
}

internal sealed unsafe class WebpDecoder : PictureDecoder
{
    [DllImport("MoaWebp", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint moa_webp_open(byte* data, nuint length, uint* info);
    [DllImport("MoaWebp", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_webp_next(nint decoder, out nint pixels, out int timestamp);
    [DllImport("MoaWebp", CallingConvention = CallingConvention.Cdecl)]
    private static extern void moa_webp_close(nint decoder);
    [DllImport("MoaWebp", CallingConvention = CallingConvention.Cdecl)]
    private static extern void moa_webp_reset(nint decoder);

    private readonly byte[] _input;
    private nint _decoder;
    private int _next, _lastTime;
    private readonly byte[]? _icc;
    public override PictureInfo Info { get; }

    public WebpDecoder(byte[] pinned)
    {
        _input = pinned;
        fixed (byte* data = pinned)
        {
            uint* header = stackalloc uint[4];
            _decoder = moa_webp_open(data, (nuint)pinned.Length, header);
            if (_decoder == 0) throw Invalid();
            _icc = NativeColor.WebpProfile(pinned);
            Info = new PictureInfo("WebP", (int)header[0], (int)header[1], (int)header[2], (int)header[3],
                Color: NativeColor.Describe(0, 0, _icc));
        }
    }

    public override Frame Read(int index = 0, int maxEdge = 0)
    {
        if (_decoder == 0 || (uint)index >= Info.Count) throw Invalid();
        if (_next > index)
        {
            moa_webp_reset(_decoder);
            _next = _lastTime = 0;
        }
        int delay = 0;
        nint pixels = 0;
        while (_next <= index)
        {
            if (moa_webp_next(_decoder, out pixels, out int stamp) == 0 || pixels == 0) throw Invalid();
            delay = Math.Clamp(stamp - _lastTime, 10, 60000);
            _lastTime = stamp;
            _next++;
        }
        var bytes = GC.AllocateUninitializedArray<byte>(PixelLimits.Length(Info.Width, Info.Height));
        Marshal.Copy(pixels, bytes, 0, bytes.Length);
        GC.KeepAlive(_input);
        var frame = Raster(bytes, Info, maxEdge, Info.Animated ? delay : 0, true);
        return NativeColor.Convert(Info, frame.Width, frame.Height, frame.DelayMs, frame.Pixels, false, 0, _icc, false);
    }

    public override void Dispose()
    {
        if (_decoder != 0) moa_webp_close(_decoder);
        _decoder = 0;
        GC.KeepAlive(_input);
    }
}
