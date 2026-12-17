using System.Buffers.Binary;
using Viewer.Core;

namespace Viewer.Imaging;

// The formats below have no LibRaw container reader. Convert the selected
// sensor to a pinned, little-endian Bayer plane for the same development path.
internal sealed record PackedSensor(ushort[] Samples, int Width, int Height, int Bits,
    int Pattern, int Black, string Camera, string Details)
{
    private static InvalidDataException Invalid() => new("지원하지 않는 RAW 센서 배치이거나 데이터가 손상되었습니다.");
    private static int I32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32LittleEndian(bytes);
    private static int Position(ReadOnlySpan<byte> bytes)
    {
        ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        return value <= int.MaxValue ? (int)value : throw Invalid();
    }

    public static PackedSensor? TryRead(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("ARRI\u0012\u0034\u0056\u0078"u8))
        {
            // Single .ari frame, ALEV3 packed 12-bit layout. No LogC grade.
            if (bytes.Length < 72 || I32(bytes[12..]) != 3 || I32(bytes[32..]) != 1) throw Invalid();
            int offset = I32(bytes[8..]), width = I32(bytes[20..]), height = I32(bytes[24..]);
            int pattern = I32(bytes[28..]) switch { 'B' => 0x16, 'R' => 0x94, _ => throw Invalid() };
            if (offset < 72 || offset > bytes.Length || width is < 32 or > PixelLimits.MaxDimension) throw Invalid();
            return ReadPlane(bytes[offset..], width, height, width * 12 / 8, 12, pattern, 256,
                "ARRI", "12비트 단일 프레임 · 근사 색상");
        }
        if (bytes.StartsWith("LELR"u8)) return ReadLight(bytes);
        return null;
    }

    private static PackedSensor ReadPlane(ReadOnlySpan<byte> data, int width, int height, int stride,
        int bits, int pattern, int black, string camera, string details)
    {
        PixelLimits.Length(width, height);
        if (width < 32 || height < 32 || (width & 3) != 0 || (height & 1) != 0 ||
            stride < width * bits / 8 || (long)stride * height > data.Length) throw Invalid();
        var plane = GC.AllocateUninitializedArray<ushort>(width * height, pinned: true);
        uint mask = (1u << bits) - 1;
        for (int y = 0; y < height; y++)
        {
            var row = data.Slice(stride * y, stride);
            uint pending = 0;
            int count = 0, index = 0;
            for (int x = 0; x < width; x++)
            {
                while (count < bits)
                {
                    pending |= (uint)row[index++] << count;
                    count += 8;
                }
                plane[y * width + x] = (ushort)(pending & mask);
                pending >>= bits;
                count -= bits;
            }
        }
        return new(plane, width, height, bits, pattern, black, camera, details);
    }

    private readonly record struct Module(int Offset, int Length, int Width, int Height, int Stride,
        int Bits, int Pattern, int Id);

    // Read only the image descriptors. Ignore GPS, edits, faces and the rest of
    // the calibration records. L16 fusion is not part of this single-module view.
    private static PackedSensor ReadLight(ReadOnlySpan<byte> data)
    {
        int reference = -1;
        Module? selected = null;
        for (int pos = 0, i = 0; i < 128 && pos <= data.Length - 32; i++)
        {
            var block = data[pos..];
            if (!block.StartsWith("LELR"u8)) throw Invalid();
            int size = Position(block[4..]), offset = Position(block[12..]), length = I32(block[20..]);
            if (size < 32 || size > block.Length || offset < 32 || offset > size ||
                length < 0 || length > size - offset) throw Invalid();
            if (block[24] == 0 && offset > 32 && length is > 0 and <= (1 << 20))
            {
                var header = new Message(block.Slice(offset, length));
                while (header.Next())
                {
                    if (header.Field == 5) reference = header.Number;
                    if (header.Field != 12 || header.Bytes.IsEmpty) continue;
                    var module = ReadModule(header.Bytes, pos, offset);
                    if (module is { } sensor && (selected is null || sensor.Id == reference)) selected = sensor;
                }
                if (selected is { } best && best.Id == reference) break;
            }
            pos += size;
        }
        if (selected is not { } image) throw Invalid();
        return ReadPlane(data.Slice(image.Offset, image.Length), image.Width, image.Height, image.Stride,
            image.Bits, image.Pattern, 42 << (image.Bits - 10), "Light L16",
            $"단일 센서 {image.Id} · 렌즈 합성 미적용 · 근사 색상");
    }

    private static Module? ReadModule(ReadOnlySpan<byte> bytes, int pos, int end)
    {
        var fields = new Message(bytes);
        int id = -1, width = 0, height = 0, stride = 0, bits = 0, offset = 0, pattern = 0;
        while (fields.Next())
        {
            if (fields.Field == 2) id = fields.Number;
            if (fields.Field == 13)
            {
                var red = Point(fields.Bytes);
                pattern = red switch { (0, 0) => 0x94, (1, 0) => 0x61, (0, 1) => 0x49, (1, 1) => 0x16, _ => 0 };
            }
            if (fields.Field != 9) continue;
            var surface = new Message(fields.Bytes);
            while (surface.Next())
            {
                switch (surface.Field)
                {
                    case 2: (width, height) = Point(surface.Bytes); break;
                    case 3: bits = surface.Number switch { 7 => 10, 8 => 12, 9 => 14, _ => 0 }; break;
                    case 4: stride = surface.Number; break;
                    case 5: offset = surface.Number; break;
                }
            }
        }
        if (id < 0 || pattern == 0 || bits == 0 || offset < 32 || offset >= end || width <= 0 || height <= 0 ||
            stride <= 0 || (long)stride * height > end - offset) return null;
        return new(pos + offset, end - offset, width, height, stride, bits, pattern, id);
    }

    private static (int X, int Y) Point(ReadOnlySpan<byte> data)
    {
        var point = new Message(data);
        int x = -1, y = -1;
        while (point.Next())
        {
            if (point.Field == 1) x = point.Number;
            if (point.Field == 2) y = point.Number;
        }
        return (x, y);
    }

    // A forward-only, non-recursive protobuf field reader for the LRI header.
    private ref struct Message(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _rest = data;
        public int Field;
        public int Number;
        public ReadOnlySpan<byte> Bytes;

        private ulong Varint()
        {
            ulong value = 0;
            for (int shift = 0; shift < 64 && !_rest.IsEmpty; shift += 7)
            {
                byte next = _rest[0];
                _rest = _rest[1..];
                if (shift == 63 && next > 1) throw Invalid();
                value |= (ulong)(next & 127) << shift;
                if (next < 128) return value;
            }
            throw Invalid();
        }

        public bool Next()
        {
            if (_rest.IsEmpty) return false;
            ulong tag = Varint();
            if (tag is < 8 or > uint.MaxValue) throw Invalid();
            Field = (int)(tag >> 3);
            Bytes = default;
            Number = -1;
            if ((tag & 7) == 0)
            {
                ulong n = Varint();
                Number = n <= int.MaxValue ? (int)n : -1;
            }
            else
            {
                ulong length = (tag & 7) switch { 1 => 8, 2 => Varint(), 5 => 4, _ => throw Invalid() };
                if (length > (ulong)_rest.Length) throw Invalid();
                Bytes = _rest[..(int)length];
                _rest = _rest[(int)length..];
            }
            return true;
        }
    }
}
