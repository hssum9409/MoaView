using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.Imaging;

internal static unsafe class NativeColor
{
    [DllImport("MoaColor", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_icc(byte* src, int high, byte* bgra, int pixels, byte* profile, int size);
    [DllImport("MoaColor", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_color(byte* src, int high, byte* bgra, int pixels, int transfer, int primaries, byte* linear);

    public static byte[]? WebpProfile(byte[] container)
    {
        for (int start = 12; start <= container.Length - 8;)
        {
            var chunk = container.AsSpan(start, 8);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (size > container.Length - start - 8) return null;
            if (chunk[..4].SequenceEqual("ICCP"u8) && size is > 0 and <= 4194304)
                return container.AsSpan(start + 8, (int)size).ToArray();
            start += 8 + (int)size + (int)(size & 1);
        }
        return null;
    }

    public static string? Describe(int primaries, int transfer, byte[]? profile)
    {
        var gamut = primaries switch { 9 => "BT.2020", 12 => "Display P3", 1 => "BT.709", _ => null };
        if (transfer is 16 or 18) return (gamut == null ? "" : gamut + " · ") + (transfer == 16 ? "PQ" : "HLG");
        if (profile != null) return "ICC → sRGB";
        if (transfer == 8) return (gamut == null ? "" : gamut + " · ") + "선형 RGB → sRGB";
        if (transfer is 1 or 6 or 14 or 15) return (gamut ?? "BT.709") + " → sRGB";
        return primaries switch { 9 or 12 => gamut + " → sRGB", _ => null };
    }

    public static Frame Convert(PictureInfo info, int width, int height, int delay, byte[] data, bool high, int primaries,
        byte[]? profile, bool includeHdr)
    {
        int bytes = PixelLimits.Length(width, height);
        if (data.Length != bytes * (high ? 2 : 1)) throw new InvalidDataException("잘못된 픽셀 버퍼입니다.");
        bool needsTransform = high || info.Hdr || primaries is 9 or 12 || info.Transfer is 1 or 6 or 8 or 14 or 15;
        if (!needsTransform && profile == null)
            return new Frame(info, width, height, delay, data);
        var bgra = GC.AllocateUninitializedArray<byte>(bytes);
        var linear = includeHdr && info.Hdr && !info.Animated && bytes / 4 <= PixelLimits.MaxHdrPixels
            ? GC.AllocateUninitializedArray<byte>(bytes * 2) : null;
        fixed (byte* source = data, destination = bgra, icc = profile, hdr = linear)
        {
            if (profile != null && !info.Hdr)
            {
                if (moa_icc(source, high ? 1 : 0, destination, bytes / 4, icc, profile.Length) != 0)
                    return new Frame(info, width, height, delay, bgra);
                info = info with { Color = "ICC를 읽지 못해 기본 색상 적용" };
                if (!needsTransform) return new Frame(info, width, height, delay, data);
            }
            if (moa_color(source, high ? 1 : 0, destination, bytes / 4, info.Transfer, primaries, hdr) == 0)
                throw new InvalidDataException("사진의 색상 정보를 변환하지 못했습니다.");
        }
        return new Frame(info, width, height, delay, bgra, linear);
    }

    // Keep the 16-bit code values through cropping, rotations and scaling before quantizing the SDR preview.
    public static Frame HighPrecision(PictureInfo info, byte[] data, int width, int height, int primaries,
        byte[]? profile, int delay, bool includeHdr, int edge, Int32Rect crop, int turns = 0, int mirror = 0)
    {
        if (turns != 0 || mirror != 0 || crop.Width != width || crop.Height != height ||
            edge > 0 && edge < Math.Max(width, height))
        {
            BitmapSource raster = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgba64, null, data, checked(width * 8));
            if (crop.Width != width || crop.Height != height) raster = new CroppedBitmap(raster, crop);
            if (turns != 0) raster = new TransformedBitmap(raster, new RotateTransform(90 * turns));
            if (mirror != 0) raster = new TransformedBitmap(raster, new ScaleTransform(mirror == 1 ? -1 : 1, mirror == 2 ? -1 : 1));
            int largest = Math.Max(raster.PixelWidth, raster.PixelHeight);
            if (edge > 0 && edge < largest)
            {
                double ratio = (double)edge / largest;
                raster = new TransformedBitmap(raster, new ScaleTransform(ratio, ratio));
            }
            if (raster.Format != PixelFormats.Rgba64)
                raster = new FormatConvertedBitmap(raster, PixelFormats.Rgba64, null, 0);
            width = raster.PixelWidth;
            height = raster.PixelHeight;
            data = GC.AllocateUninitializedArray<byte>(PixelLimits.Length(width, height) * 2);
            raster.CopyPixels(data, width * 8, 0);
        }
        return Convert(info, width, height, delay, data, true, primaries, profile, includeHdr);
    }
}
