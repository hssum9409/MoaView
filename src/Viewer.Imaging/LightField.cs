using System.Buffers.Binary;
using Viewer.Core;

namespace Viewer.Imaging;

// Light-field files may contain both a rendered 2D preview and an array of
// microlens samples. The sensor view is not a synthetic refocus operation.
internal sealed record LightField(int DataOffset, bool Illum, int PreviewStart, int PreviewSize)
{
    public int Width => Illum ? 7728 : 3280;
    public int Height => Illum ? 5368 : 3280;
    public int Bits => Illum ? 10 : 12;
    public string Camera => Illum ? "Lytro Illum" : "Lytro";
    public const string Details = "마이크로렌즈 센서 · 재초점 미적용 · 근사 색상";

    public static LightField? Inspect(ReadOnlySpan<byte> file)
    {
        if (file.Length < 112 || file[0] != 0x89 || !file[1..].StartsWith("LFP\r\n\u001A\n"u8)) return null;
        int plane = 0, preview = 0, length = 0;
        bool illum = false;
        for (int pos = 16, count = 0; count < 512 && pos <= file.Length - 96; count++)
        {
            var chunk = file[pos..];
            if (chunk[0] != 0x89 || !chunk[1..].StartsWith("LF"u8) || chunk[3] is not (67 or 77) ||
                !chunk[4..].StartsWith("\r\n\u001A\n"u8)) break;
            ulong size = BinaryPrimitives.ReadUInt64BigEndian(chunk[8..]);
            if (size > (ulong)(chunk.Length - 96)) throw new InvalidDataException("잘린 라이트 필드 사진입니다.");
            int start = pos + 96;
            if (chunk[3] == 'C')
            {
                if (size is 16137600 or 51854880 && plane == 0)
                {
                    plane = start;
                    illum = size == 51854880;
                }
                else if (size is >= 12 and <= (64 << 20) && (int)size > length &&
                    file[start] == 255 && file[start + 1] == 216 && file[start + 2] == 255)
                {
                    preview = start;
                    length = (int)size;
                }
            }
            pos = (start + (int)size + 15) & ~15;
        }
        return plane > 0 ? new(plane, illum, preview, length) : null;
    }

    public PackedSensor ReadSensor(ReadOnlySpan<byte> file)
    {
        PixelLimits.Length(Width, Height);
        var pixels = GC.AllocateUninitializedArray<ushort>(Width * Height, pinned: true);
        var raw = file[DataOffset..];
        if (Illum)
        {
            // Four high bytes followed by the low two bits of each sample.
            for (int src = 0, dst = 0; dst < pixels.Length; src += 5, dst += 4)
                for (int i = 0; i < 4; i++)
                    pixels[dst + i] = (ushort)((raw[src + i] << 2) | ((raw[src + 4] >> (2 * i)) & 3));
        }
        else
        {
            for (int src = 0, dst = 0; dst < pixels.Length; src += 3, dst += 2)
            {
                pixels[dst] = (ushort)((raw[src] << 4) | (raw[src + 1] >> 4));
                pixels[dst + 1] = (ushort)(((raw[src + 1] & 15) << 8) | raw[src + 2]);
            }
        }
        return new(pixels, Width, Height, Bits, Illum ? 0x61 : 0x16, Illum ? 64 : 168, Camera, Details);
    }
}
