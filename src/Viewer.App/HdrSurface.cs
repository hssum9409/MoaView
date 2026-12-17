using System.Runtime.InteropServices;
using System.Windows.Media;

namespace Viewer.App;

// Owned by the WPF thread. Both creation and destruction touch a child HWND.
internal sealed class HdrSurface : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int X, Y, Width, Height;
        public float M11, M12, M21, M22, Dx, Dy;
        public int Nearest;
    }
    [DllImport("MoaDisplay", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_hdr_create(nint parent, out nint surface);
    [DllImport("MoaDisplay", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_hdr_upload(nint surface, byte[] scRgb, int width, int height, int bytes);
    [DllImport("MoaDisplay", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_hdr_draw(nint surface, in Placement placement, [Out] ushort[]? sample);
    [DllImport("MoaDisplay", CallingConvention = CallingConvention.Cdecl)]
    private static extern void moa_hdr_destroy(nint surface);

    private nint _surface;
    private byte[]? _pixels;

    public HdrSurface(nint parent) => Marshal.ThrowExceptionForHR(moa_hdr_create(parent, out _surface));

    public void Draw(byte[] scRgb, int sourceWidth, int sourceHeight, DesktopBounds target, Matrix matrix,
        bool nearest, ushort[]? sample = null)
    {
        ObjectDisposedException.ThrowIf(_surface == 0, this);
        if (sample is { Length: < 4 } || (long)sourceWidth * sourceHeight * 8 != scRgb.Length)
            throw new ArgumentException("HDR 버퍼 크기가 올바르지 않습니다.");
        if (!ReferenceEquals(_pixels, scRgb))
        {
            Marshal.ThrowExceptionForHR(moa_hdr_upload(_surface, scRgb, sourceWidth, sourceHeight, scRgb.Length));
            _pixels = scRgb;
        }
        var args = new Placement
        {
            X = target.Left,
            Y = target.Top,
            Width = target.Width,
            Height = target.Height,
            M11 = (float)matrix.M11,
            M12 = (float)matrix.M12,
            M21 = (float)matrix.M21,
            M22 = (float)matrix.M22,
            Dx = (float)matrix.OffsetX,
            Dy = (float)matrix.OffsetY,
            Nearest = nearest ? 1 : 0
        };
        Marshal.ThrowExceptionForHR(moa_hdr_draw(_surface, args, sample));
    }

    public void Dispose()
    {
        if (_surface == 0) return;
        moa_hdr_destroy(_surface);
        _surface = 0;
        _pixels = null;
    }
}
