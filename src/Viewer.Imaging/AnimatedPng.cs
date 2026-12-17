using System.Buffers.Binary;
using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.Imaging;

internal readonly record struct PngSignal(int Primaries, int Transfer, bool Narrow);

// Hold offsets into the original APNG. WIC only sees one conventional PNG at a time.
internal sealed class AnimatedPng : CompositeDecoder
{
    private sealed record Part(Region Bounds, List<(int Offset, int Size)> Blocks);
    private readonly List<Part> _parts = [];
    private readonly byte[] _input;
    private readonly List<(int Offset, int Size)> _shared = [];
    public override PictureInfo Info { get; }
    private static int Int(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32BigEndian(bytes);

    public static bool IsAnimated(byte[] data, out PngSignal? signal)
    {
        signal = null;
        for (int p = 33; p <= data.Length - 12;)
        {
            int len = Int(data.AsSpan(p));
            if (len < 0 || len > data.Length - p - 12) throw Invalid();
            var type = data.AsSpan(p + 4, 4);
            if (type.SequenceEqual("IDAT"u8)) return false;
            if (type.SequenceEqual("acTL"u8)) return true;
            // PNG 3, 11.3.2.6. Only interpret supported RGB signals with a valid CRC.
            if (len == 4 && type.SequenceEqual("cICP"u8) && signal == null &&
                Checksum(data.AsSpan(p + 4, 8)) == BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 12)) &&
                data[p + 8] is 1 or 2 or 9 or 12 && data[p + 9] is 16 or 18 &&
                data[p + 10] == 0 && data[p + 11] <= 1)
                signal = new(data[p + 8], data[p + 9], data[p + 11] == 0);
            p += 12 + len;
        }
        return false;
    }

    public AnimatedPng(byte[] data)
    {
        _input = data;
        int width = Int(data.AsSpan(16)), height = Int(data.AsSpan(20));
        int count = 0, plays = 0, seq = 0, chunks = 0;
        bool started = false, ended = false;
        Part? part = null;
        for (int p = 33; p <= data.Length - 12;)
        {
            int len = Int(data.AsSpan(p));
            if (len < 0 || len > data.Length - p - 12 || ++chunks > 200000) throw Invalid();
            var type = data.AsSpan(p + 4, 4);
            var payload = data.AsSpan(p + 8, len);
            if (Checksum(data.AsSpan(p + 4, len + 4)) != BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 8 + len)))
                throw Invalid();

            if (type.SequenceEqual("acTL"u8))
            {
                if (started || count != 0 || len != 8) throw Invalid();
                count = Int(payload);
                plays = Int(payload[4..]);
                if (count is <= 0 or > PixelLimits.MaxFrames || plays < 0) throw Invalid();
            }
            else if (type.SequenceEqual("fcTL"u8))
            {
                if (len != 26 || Int(payload) != seq++ || _parts.Count >= count || payload[25] > 1) throw Invalid();
                int numerator = BinaryPrimitives.ReadUInt16BigEndian(payload[20..]);
                int denominator = BinaryPrimitives.ReadUInt16BigEndian(payload[22..]);
                int delay = (int)Math.Round(1000.0 * numerator / (denominator == 0 ? 100 : denominator));
                var area = new Region(Int(payload[12..]), Int(payload[16..]), Int(payload[4..]), Int(payload[8..]),
                    Math.Clamp(delay, 10, 60000), payload[24], payload[25] == 1);
                if (!started && (area.Width != width || area.Height != height || area.X != 0 || area.Y != 0)) throw Invalid();
                part = new Part(area, []);
                _parts.Add(part);
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                started = true;
                // An IDAT before the first fcTL is a separate fallback poster, not frame zero.
                part?.Blocks.Add((p + 8, len));
            }
            else if (type.SequenceEqual("fdAT"u8))
            {
                if (!started || part == null || len < 4 || Int(payload) != seq++) throw Invalid();
                part.Blocks.Add((p + 12, len - 4));
            }
            else if (type.SequenceEqual("IEND"u8)) { ended = true; break; }
            else if (!started && (type.SequenceEqual("PLTE"u8) || type.SequenceEqual("tRNS"u8) ||
                type.SequenceEqual("gAMA"u8) || type.SequenceEqual("sRGB"u8)))
                _shared.Add((p, len + 12));
            p += len + 12;
        }
        if (!ended || count == 0 || _parts.Count != count || _parts.Any(p => p.Blocks.Count == 0)) throw Invalid();
        Info = new PictureInfo("APNG", width, height, count, plays);
        foreach (var frame in _parts) Validate(frame.Bounds);
    }

    protected override (Region, BitmapSource) Decode(int index)
    {
        var part = _parts[index];
        var stream = new MemoryStream();
        stream.Write(_input, 0, 8);
        Span<byte> header = stackalloc byte[13];
        _input.AsSpan(16, 13).CopyTo(header);
        BinaryPrimitives.WriteInt32BigEndian(header, part.Bounds.Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], part.Bounds.Height);
        WriteChunk(stream, "IHDR"u8, header);
        foreach (var (offset, size) in _shared) stream.Write(_input, offset, size);
        foreach (var (offset, size) in part.Blocks) WriteChunk(stream, "IDAT"u8, _input.AsSpan(offset, size));
        WriteChunk(stream, "IEND"u8, []);
        stream.Position = 0;
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return (part.Bounds, decoder.Frames[0]);
    }

    private static void WriteChunk(MemoryStream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> bytes)
    {
        Span<byte> value = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(value, bytes.Length);
        output.Write(value);
        int start = (int)output.Position;
        output.Write(type);
        output.Write(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(value, Checksum(output.GetBuffer().AsSpan(start, bytes.Length + 4)));
        output.Write(value);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int b = 0; b < 8; b++) c = (c & 1) == 0 ? c >> 1 : 0xedb88320u ^ (c >> 1);
        return c;
    }).ToArray();

    private static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (var b in bytes) crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
        return ~crc;
    }
}
