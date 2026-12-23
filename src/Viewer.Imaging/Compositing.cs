using System.Runtime.InteropServices;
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
    private sealed record Patch(Region Area, byte[] Pixels);
    private const int HistoryBytes = 8 * 1024 * 1024;
    private readonly ImageCache<int, Patch> _history = new(HistoryBytes);

    private void CopyRegion(Region area, byte[] pixels, bool save)
    {
        int stride = area.Width * 4;
        for (int y = 0; y < area.Height; y++)
        {
            var canvas = _canvas.AsSpan(((area.Y + y) * Info.Width + area.X) * 4, stride);
            var row = pixels.AsSpan(y * stride, stride);
            if (save) canvas.CopyTo(row);
            else row.CopyTo(canvas);
        }
    }

    private Patch ReadPatch(int index)
    {
        var (area, source) = Decode(index);
        Validate(area);
        if (source.PixelWidth != area.Width || source.PixelHeight != area.Height) throw Invalid();
        byte[] pixels = Raster(source, Info, 0).Pixels;
        // In little-endian BGRA the high byte is alpha. An opaque patch
        // replaces its entire rectangle, even with the "over" blend mode.
        if (area.Over && !MemoryMarshal.Cast<byte, uint>(pixels).ContainsAnyExceptInRange(0xff000000u, uint.MaxValue))
            area.Over = false;
        return new(area, pixels);
    }

    private void Rewind(int index)
    {
        // Drawing a frame and disposing it both affect only its rectangle.
        // Undo through the target, then draw it once to recover its delay
        // and restore-previous state even when the preceding frame cleared.
        while (_next > index && index != 0 && _history.Get(_next - 1) is { } patch)
        {
            CopyRegion(patch.Area, patch.Pixels, save: false);
            _next--;
        }
        if (_next != index)
        {
            Array.Clear(_canvas!);
            _next = 0;
        }
        _last = default;
        _previous = null;
    }

    public override Frame Read(int index = 0, int maxEdge = 0) => Compose(index, maxEdge, borrow: false);
    internal override Frame ReadForTransfer(int index, int maxEdge) => Compose(index, maxEdge, borrow: true);

    private Frame Compose(int index, int maxEdge, bool borrow)
    {
        if ((uint)index >= Info.Count) throw Invalid();
        if (_canvas != null && index == _next - 1)
            return Raster(_canvas, Info, maxEdge, _last.Delay, borrow);

        int length = PixelLimits.Length(Info.Width, Info.Height);
        bool seeking = index != _next && index > 0;
        // Don't hold a second large raster while replaying dependent frames.
        var target = seeking && length <= HistoryBytes ? ReadPatch(index) : null;
        if (target is { Area: { Over: false, Disposal: not 2 } } full && full.Pixels.Length == length)
        {
            // No earlier pixel can contribute to this frame or its successor.
            _canvas = full.Pixels;
            _last = full.Area;
            _previous = null;
            _next = index + 1;
            return Raster(_canvas, Info, maxEdge, _last.Delay, borrow);
        }

        _canvas ??= new byte[length];
        if (index < _next) Rewind(index);
        while (_next <= index)
        {
            // Leave the current frame intact if the next one is damaged.
            var (area, pixels) = _next == index && target != null ? target : ReadPatch(_next);
            if (_last.Disposal == 1)
                for (int y = 0; y < _last.Height; y++)
                    Array.Clear(_canvas, ((_last.Y + y) * Info.Width + _last.X) * 4, _last.Width * 4);
            else if (_last.Disposal == 2 && _previous != null) CopyRegion(_last, _previous, save: false);
            // Save a bounded tail of the seek, never an entire playback.
            // Charge tiny rectangles at least 8 KiB to cap history at 1,024 entries.
            int cost = Math.Max(pixels.Length, 8192);
            bool remember = seeking && _next > 0 && cost <= HistoryBytes / (index - _next + 1);
            _previous = null;
            if (remember || area.Disposal == 2)
            {
                var before = _history.Get(_next)?.Pixels;
                if (before == null)
                {
                    before = GC.AllocateUninitializedArray<byte>(pixels.Length);
                    CopyRegion(area, before, save: true);
                    if (remember) _history.Put(_next, new(area, before), cost);
                }
                if (area.Disposal == 2) _previous = before;
            }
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
        return Raster(_canvas, Info, maxEdge, _last.Delay, borrow);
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
