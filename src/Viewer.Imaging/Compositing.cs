using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.Imaging;

internal abstract class CompositeDecoder : PictureDecoder
{
    protected record struct Region(int X, int Y, int Width, int Height, int Delay, int Disposal, bool Over);
    protected abstract (Region Area, BitmapSource Source) Decode(int index);
    private int _next;
    private byte[]? _canvas;
    private byte[]? _previous;
    private Region _last;

    public override Frame Read(int index = 0, int maxEdge = 0)
    {
        if ((uint)index >= Info.Count) throw Invalid();
        if (_canvas == null || index < _next)
        {
            _next = 0;
            _last = default;
            _previous = null;
            _canvas = new byte[PixelLimits.Length(Info.Width, Info.Height)];
        }
        while (_next <= index)
        {
            if (_last.Disposal == 1)
                for (int y = 0; y < _last.Height; y++)
                    Array.Clear(_canvas, ((_last.Y + y) * Info.Width + _last.X) * 4, _last.Width * 4);
            else if (_last.Disposal == 2 && _previous != null) _canvas = _previous;
            var (area, source) = Decode(_next);
            Validate(area);
            _previous = area.Disposal == 2 ? (byte[])_canvas.Clone() : null;
            if (source.PixelWidth != area.Width || source.PixelHeight != area.Height) throw Invalid();
            byte[] pixels = Raster(source, Info, 0).Pixels;
            for (int y = 0; y < area.Height; y++)
            {
                var src = pixels.AsSpan(y * area.Width * 4, area.Width * 4);
                var dst = _canvas.AsSpan(((area.Y + y) * Info.Width + area.X) * 4, area.Width * 4);
                if (area.Over) Over(src, dst);
                else src.CopyTo(dst);
            }
            _last = area;
            _next++;
        }
        return Raster(_canvas, Info, maxEdge, _last.Delay, false);
    }

    protected void Validate(Region r)
    {
        if (r.Width <= 0 || r.Height <= 0 || r.X < 0 || r.Y < 0 || r.X > Info.Width - r.Width ||
            r.Y > Info.Height - r.Height || r.Disposal is < 0 or > 2) throw Invalid();
    }

    private static void Over(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        for (int p = 0; p < src.Length; p += 4)
        {
            int a = src[p + 3];
            if (a == 0) continue;
            if (a == 255 || dst[p + 3] == 0) { src.Slice(p, 4).CopyTo(dst.Slice(p, 4)); continue; }
            int back = dst[p + 3] * (255 - a);
            int alpha = a * 255 + back;
            for (int c = p; c < p + 3; c++) dst[c] = (byte)((src[c] * a * 255 + dst[c] * back + alpha / 2) / alpha);
            dst[p + 3] = (byte)((alpha + 127) / 255);
        }
    }
}

internal sealed class GifDecoder : CompositeDecoder
{
    private readonly GifBitmapDecoder _gif;
    public override PictureInfo Info { get; }
    public GifDecoder(byte[] data)
    {
        int w = BitConverter.ToUInt16(data, 6), h = BitConverter.ToUInt16(data, 8);
        PixelLimits.Length(w, h);
        _gif = new GifBitmapDecoder(new MemoryStream(data, false), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
        if (_gif.Frames.Count is 0 or > PixelLimits.MaxFrames) throw Invalid();
        int plays = 1;
        int loop = data.AsSpan().IndexOf("NETSCAPE2.0"u8);
        if (loop >= 0 && loop + 15 <= data.Length && data[loop + 11] == 3 && data[loop + 12] == 1)
        {
            int repeats = BitConverter.ToUInt16(data, loop + 13);
            plays = repeats == 0 ? 0 : repeats + 1;
        }
        Info = new PictureInfo("GIF", w, h, _gif.Frames.Count, plays);
    }

    protected override (Region, BitmapSource) Decode(int index)
    {
        var frame = _gif.Frames[index];
        var m = Metadata.Of(frame);
        int Number(string name) => Convert.ToInt32(Metadata.Query(m, name));
        int disposal = Number("/grctlext/Disposal") switch { 2 => 1, 3 => 2, _ => 0 };
        int delay = Number("/grctlext/Delay") * 10;
        var area = new Region(Number("/imgdesc/Left"), Number("/imgdesc/Top"), frame.PixelWidth, frame.PixelHeight,
            delay < 10 ? 100 : delay, disposal, true);
        return (area, frame);
    }
}
