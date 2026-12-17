using System.Runtime.InteropServices;
using System.Windows;
using Viewer.Core;

namespace Viewer.Imaging;

internal sealed unsafe class HeifDecoder : PictureDecoder
{
    static HeifDecoder()
    {
        if (PlaybackComponents.PublicBuild)
            NativeLibrary.SetDllImportResolver(typeof(HeifDecoder).Assembly, (name, assembly, _) =>
                name == "MoaHeif"
                    ? NativeLibrary.Load(Path.Combine(PlaybackComponents.CodecDirectory, "MoaHeif.dll"), assembly,
                        DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32)
                    : IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public int Width, Height, Depth, Primaries, Transfer, IccSize; }

    [DllImport("MoaHeif", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint moa_heif_open(byte* bytes, nuint size, out Header header);
    [DllImport("MoaHeif", CallingConvention = CallingConvention.Cdecl)]
    private static extern void moa_heif_close(nint decoder);
    [DllImport("MoaHeif", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_heif_read(nint decoder, byte* pixels, int width, int height, nuint capacity, int high);
    [DllImport("MoaHeif", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_heif_profile(nint decoder, byte* bytes, nuint size);

    private readonly byte[] _input;
    private readonly int _primaries;
    private readonly byte[]? _icc;
    private nint _decoder;
    public override PictureInfo Info { get; }

    public HeifDecoder(byte[] pinned)
    {
        _input = pinned;
        Header h;
        fixed (byte* p = pinned) _decoder = moa_heif_open(p, (nuint)pinned.Length, out h);
        if (_decoder == 0) throw new InvalidDataException("HEIC 주 이미지를 찾을 수 없거나 파일이 손상되었습니다.");
        try
        {
            PixelLimits.Length(h.Width, h.Height);
            if (h.Depth is < 1 or > 16) throw Invalid();
            if (h.IccSize is > 0 and <= 4194304)
            {
                var data = new byte[h.IccSize];
                fixed (byte* bytes = data)
                    if (moa_heif_profile(_decoder, bytes, (nuint)data.Length) != 0) _icc = data;
            }
            _primaries = h.Primaries;
            Info = new PictureInfo("HEIC", h.Width, h.Height, Depth: h.Depth, Details: PlaybackComponents.PublicBuild ? "확장 HEIC 디코더" : "내장 HEIC 디코더",
                Color: NativeColor.Describe(h.Primaries, h.Transfer, _icc), Transfer: h.Transfer);
        }
        catch { Dispose(); throw; }
    }

    public override Frame Read(int index = 0, int maxEdge = 0)
    {
        if (index != 0 || _decoder == 0) throw Invalid();
        int width = Info.Width, height = Info.Height;
        bool high = Info.Depth > 8;
        var data = GC.AllocateUninitializedArray<byte>(PixelLimits.Length(width, height) * (high ? 2 : 1));
        fixed (byte* p = data)
            if (moa_heif_read(_decoder, p, width, height, (nuint)data.Length, high ? 1 : 0) == 0)
                throw new InvalidDataException("HEIC 사진을 해석하지 못했습니다. HEVC로 저장된 정지 사진인지 확인해 주세요.");
        GC.KeepAlive(_input);
        if (high) return NativeColor.HighPrecision(Info, data, width, height, _primaries, _icc, 0, IncludeHdr, maxEdge, new Int32Rect(0, 0, width, height));
        var frame = Raster(data, Info, maxEdge, 0, true);
        return NativeColor.Convert(Info, frame.Width, frame.Height, 0, frame.Pixels, false, _primaries, _icc, IncludeHdr);
    }

    public override void Dispose()
    {
        if (_decoder != 0) moa_heif_close(_decoder);
        _decoder = 0;
        GC.KeepAlive(_input);
    }
}
