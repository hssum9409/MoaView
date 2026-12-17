using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Viewer.Imaging;

// Early QV series CAM stores a 52x36 thumbnail followed by three compressed
// image components. Reassemble a non-interleaved JPEG, without touching disk.
internal static class CasioCamera
{
    [DllImport("MoaRaw.dll")]
    private static extern int MoaRaw_CameraJpeg(byte[] bytes, int length, [Out] byte[] bgra, int capacity);

    public static bool Recognizes(ReadOnlySpan<byte> file) => file.Length >= 87 &&
        file.StartsWith("\a MM"u8) && file.Slice(64, 20).IndexOf("QV-10"u8) >= 0;

    private static int U16(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt16BigEndian(b);

    public static byte[] Read(ReadOnlySpan<byte> file)
    {
        static InvalidDataException Invalid() => new("Casio QV 사진을 읽을 수 없습니다.");
        if (!Recognizes(file) || U16(file[4..]) != 3) throw Invalid();
        int offset = 54, length = 0;
        for (int i = 0; i < 3; i++)
        {
            var entry = file[(6 + 16 * i)..];
            int size = BinaryPrimitives.ReadInt32BigEndian(entry[2..]);
            if (size < 0 || size > file.Length - offset) throw Invalid();
            if (U16(entry) == 3) { length = size; break; }
            offset += size;
        }
        if (length < 139 || length > 200000) throw Invalid();
        var image = file.Slice(offset, length);
        if (U16(image) != 3 || 136 + U16(image[2..]) + U16(image[4..]) + U16(image[6..]) != length) throw Invalid();
        using var jpeg = new MemoryStream(length + 64);
        jpeg.Write([0xff, 0xd8, 0xff, 0xdb, 0, 132, 0]);
        jpeg.Write(image[8..72]);
        jpeg.WriteByte(1);
        jpeg.Write(image[72..136]);
        jpeg.Write([0xff, 0xc0, 0, 17, 8, 0, 240, 1, 224, 3, 1, 0x32, 0, 2, 0x11, 1, 3, 0x11, 1]);
        int at = 136;
        for (int component = 1; component <= 3; component++)
        {
            int size = U16(image[(2 * component)..]);
            jpeg.Write([0xff, 0xda, 0, 8, 1, (byte)component, component == 1 ? (byte)0 : (byte)17, 0, 63, 0]);
            jpeg.Write(image.Slice(at, size));
            at += size;
        }
        jpeg.Write([0xff, 0xd9]);
        byte[] bgra = new byte[480 * 240 * 4];
        if (MoaRaw_CameraJpeg(jpeg.GetBuffer(), (int)jpeg.Length, bgra, bgra.Length) == 0) throw Invalid();
        return bgra;
    }
}
