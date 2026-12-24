using System.Buffers.Binary;
using System.Buffers.Text;
using System.Text;
using Viewer.Core;

namespace Viewer.Imaging;

// Read only local pictures, never URLs from tags. Skip media payloads by
// length, cap both the number of metadata entries and the picture allocation.
internal static class AlbumCover
{
    private const int MaxArt = 16 * 1024 * 1024;
    private const int MaxEntries = 2048;

    internal static PictureDecoder Open(FileStream input)
    {
        Span<byte> h = stackalloc byte[12];
        input.ReadExactly(h);
        input.Position = 0;
        int remaining = MaxEntries;
        byte[]? cover = h.StartsWith("ID3"u8) ? Id3(input, input.Length) :
            h.StartsWith("fLaC"u8) ? Flac(input) :
            h.StartsWith("OggS"u8) ? Ogg(input) :
            Big(h) == 0x3026b275 ? Asf(input) :
            h[4..].StartsWith("ftyp"u8) ? Atom(input, input.Length, 0, false, ref remaining) :
            h.StartsWith("RIFF"u8) || h.StartsWith("FORM"u8) ? Chunks(input, h.StartsWith("RIFF"u8)) : null;
        if (cover != null && Decode(cover) is { } decoder) return decoder;

        string folder = Path.GetDirectoryName(input.Name)!;
        foreach (string name in new[] { "cover.jpg", "cover.png", "folder.jpg", "folder.png", "front.jpg", "cover.jpeg" })
        {
            var file = new FileInfo(Path.Combine(folder, name));
            if (!file.Exists || file.Length is < 12 or > MaxArt || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            using var sidecar = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (sidecar.Length is >= 12 and <= MaxArt && Decode(Read(sidecar, (int)sidecar.Length)) is { } image)
                return image;
        }
        throw new InvalidDataException("읽을 수 있는 앨범 표지가 없습니다.");
    }

    private static PictureDecoder? Decode(byte[] bytes)
    {
        var type = MediaProbe.Identify(bytes);
        if (type.Format is not ("JPEG" or "PNG" or "BMP")) return null;
        try { return new WicDecoder(bytes, type.Format); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or
            ArgumentException or System.Runtime.InteropServices.COMException) { return null; }
    }

    private static byte[] Read(Stream stream, int size)
    {
        var data = GC.AllocateUninitializedArray<byte>(size);
        stream.ReadExactly(data);
        return data;
    }

    private static int Synchsafe(ReadOnlySpan<byte> n) =>
        (n[0] | n[1] | n[2] | n[3]) >= 128 ? -1 : n[0] << 21 | n[1] << 14 | n[2] << 7 | n[3];
    private static int Big(ReadOnlySpan<byte> n) => BinaryPrimitives.ReadInt32BigEndian(n);
    private static int Big24(ReadOnlySpan<byte> n) => n[0] << 16 | n[1] << 8 | n[2];

    private static byte[]? Id3(Stream stream, long end)
    {
        Span<byte> h = stackalloc byte[10];
        if (end - stream.Position < 10) return null;
        stream.ReadExactly(h);
        int version = h[3], length = Synchsafe(h[6..]);
        if (!h.StartsWith("ID3"u8) || version is < 2 or > 4 || length < 0 || length > end - stream.Position) return null;
        end = stream.Position + length;
        if ((h[5] & 0x40) != 0)
        {
            if (version == 2 || length < 4) return null;
            stream.ReadExactly(h[..4]);
            long skip = version == 4 ? Synchsafe(h) - 4 : Big(h);
            if (skip < 0 || skip > end - stream.Position) return null;
            stream.Position += skip;
        }
        int header = version == 2 ? 6 : 10;
        for (int i = 0; i < MaxEntries && end - stream.Position >= header; i++)
        {
            stream.ReadExactly(h[..header]);
            int size = version switch { 2 => Big24(h[3..]), 3 => Big(h[4..]), _ => Synchsafe(h[4..]) };
            if (h[0] == 0 || size < 1 || size > end - stream.Position) return null;
            if (size is >= 8 and <= MaxArt && (version == 2 ? h.StartsWith("PIC"u8) : h.StartsWith("APIC"u8)))
            {
                var body = Read(stream, size);
                int type = version == 2 ? 4 : Array.IndexOf(body, (byte)0, 1) + 1;
                if (type < 2 || type + 1 >= size) return null;
                int unit = body[0] is 1 or 2 ? 2 : 1;
                for (int pos = type + 1; pos + unit < size; pos += unit)
                    if (body[pos] == 0 && (unit == 1 || body[pos + 1] == 0)) return body[(pos + unit)..];
                return null;
            }
            stream.Position += size;
        }
        return null;
    }

    // RIFF/WAVE and AIFF can carry a complete ID3 tag after the sound data.
    private static byte[]? Chunks(Stream stream, bool littleEndian)
    {
        stream.Position = 12;
        Span<byte> h = stackalloc byte[8];
        for (int i = 0; i < MaxEntries && stream.Length - stream.Position >= 8; i++)
        {
            stream.ReadExactly(h);
            long size = littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(h[4..]) : BinaryPrimitives.ReadUInt32BigEndian(h[4..]);
            if (size > stream.Length - stream.Position) break;
            if (h.StartsWith("id3 "u8) || h.StartsWith("ID3 "u8)) return Id3(stream, stream.Position + size);
            stream.Position += size + (size & 1);
        }
        return null;
    }

    private static byte[]? Flac(Stream stream)
    {
        stream.Position = 4;
        Span<byte> h = stackalloc byte[4];
        for (int i = 0; i < MaxEntries && stream.Length - stream.Position >= 4; i++)
        {
            stream.ReadExactly(h);
            int size = Big24(h[1..]);
            long end = stream.Position + size;
            if (end > stream.Length) break;
            if ((h[0] & 127) == 6 && size >= 32) return PictureBlock(stream, end);
            if ((h[0] & 128) != 0) break;
            stream.Position = end;
        }
        return null;
    }

    private static byte[]? PictureBlock(Stream stream, long end)
    {
        if (end - stream.Position < 32) return null;
        Span<byte> h = stackalloc byte[4];
        stream.Position += 4;
        for (int field = 0; field < 2; field++) // MIME type, description
        {
            if (end - stream.Position < 4) return null;
            stream.ReadExactly(h);
            int skip = Big(h);
            if (skip < 0 || skip > end - stream.Position) return null;
            stream.Position += skip;
        }
        if (end - stream.Position < 20) return null;
        stream.Position += 16;
        stream.ReadExactly(h);
        int length = Big(h);
        return length is > 0 and <= MaxArt && length <= end - stream.Position ? Read(stream, length) : null;
    }

    // Vorbis and Opus store comments in the second packet. A large picture can
    // span many pages. Strip the page headers and stop at the packet boundary.
    private static byte[]? Ogg(Stream stream)
    {
        Span<byte> header = stackalloc byte[27], sizes = stackalloc byte[255], segment = stackalloc byte[255];
        using var packet = new MemoryStream();
        int serial = 0;
        bool first = true;
        for (int page = 0; page < MaxEntries && stream.Length - stream.Position >= header.Length; page++)
        {
            stream.ReadExactly(header);
            if (!header.StartsWith("OggS\0"u8)) break;
            if (page == 0) serial = Big(header[14..]);
            int n = header[26];
            if (Big(header[14..]) != serial || n > stream.Length - stream.Position) break;
            stream.ReadExactly(sizes[..n]);
            foreach (int size in sizes[..n])
            {
                if (size > stream.Length - stream.Position) return null;
                if (first) stream.Position += size;
                else
                {
                    if (packet.Length + size > 24 * 1024 * 1024) return null;
                    stream.ReadExactly(segment[..size]);
                    packet.Write(segment[..size]);
                }
                if (size == 255) continue;
                if (!first) return VorbisComments(packet.GetBuffer(), (int)packet.Length);
                first = false;
            }
        }
        return null;
    }

    private static byte[]? VorbisComments(byte[] buffer, int length)
    {
        var data = buffer.AsSpan(0, length);
        int pos = data.StartsWith("OpusTags"u8) ? 8 : data.StartsWith("\u0003vorbis"u8) ? 7 : -1;
        if (pos < 0 || length - pos < 8) return null;
        int vendorSize = BinaryPrimitives.ReadInt32LittleEndian(data[pos..]);
        if (vendorSize < 0 || vendorSize > length - pos - 8) return null;
        pos += 4 + vendorSize;
        int count = BinaryPrimitives.ReadInt32LittleEndian(data[pos..]);
        pos += 4;
        ReadOnlySpan<byte> key = "METADATA_BLOCK_PICTURE="u8;
        for (int i = 0; i < Math.Min(count, MaxEntries) && length - pos >= 4; i++)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(data[pos..]);
            pos += 4;
            if (size < 0 || size > length - pos) break;
            if (size > key.Length && Ascii.EqualsIgnoreCase(data.Slice(pos, key.Length), key))
            {
                var encoded = data.Slice(pos + key.Length, size - key.Length);
                if (Base64.DecodeFromUtf8InPlace(encoded, out int n) != System.Buffers.OperationStatus.Done) return null;
                using var block = new MemoryStream(buffer, pos + key.Length, n, writable: false);
                return PictureBlock(block, block.Length);
            }
            pos += size;
        }
        return null;
    }

    // WM/Picture is a binary property. Extended Content Description and
    // Metadata Library records put their value lengths on different sides of the name.
    private static byte[]? Asf(Stream stream)
    {
        if (stream.Length < 30) return null;
        stream.Position = 16;
        long end = BinaryPrimitives.ReadInt64LittleEndian(Read(stream, 8));
        if (end < 30 || end > stream.Length) return null;
        stream.Position = 0;
        ReadOnlySpan<byte> header = Read(stream, (int)Math.Min(end, 1024 * 1024));
        byte[] key = Encoding.Unicode.GetBytes("WM/Picture\0");
        int name = header.IndexOf(key);
        if (name < 30) return null;
        int start = name + key.Length, size;
        if (BinaryPrimitives.ReadUInt16LittleEndian(header[(name - 8)..]) == key.Length &&
            BinaryPrimitives.ReadUInt16LittleEndian(header[(name - 6)..]) == 1)
            size = BinaryPrimitives.ReadInt32LittleEndian(header[(name - 4)..]);
        else if (header.Length - start >= 4 && BinaryPrimitives.ReadUInt16LittleEndian(header[(name - 2)..]) == key.Length &&
            BinaryPrimitives.ReadUInt16LittleEndian(header[start..]) == 1)
        {
            size = BinaryPrimitives.ReadUInt16LittleEndian(header[(start + 2)..]);
            start += 4;
        }
        else return null;
        if (size < 9 || size > end - start || header.Length - start < 5) return null;
        int bytes = BinaryPrimitives.ReadInt32LittleEndian(header[(start + 1)..]);
        if (bytes is < 1 or > MaxArt || bytes > size - 9) return null;
        stream.Position = start + (long)size - bytes;
        return Read(stream, bytes);
    }

    // Only descend through the MP4 metadata hierarchy. In particular a large
    // 'mdat' before 'moov' costs a seek, never an audio-sized allocation.
    private static byte[]? Atom(Stream stream, long end, int depth, bool cover, ref int remaining)
    {
        Span<byte> h = stackalloc byte[16];
        while (remaining-- > 0 && end - stream.Position >= 8 && depth <= 6)
        {
            long start = stream.Position;
            stream.ReadExactly(h[..8]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(h);
            if (size == 1)
            {
                if (end - start < 16) break;
                stream.ReadExactly(h[8..]);
                size = BinaryPrimitives.ReadInt64BigEndian(h[8..]);
            }
            if (size < stream.Position - start || size > end - start) break;
            long next = start + size;
            var name = h[4..8];
            if (cover && name.SequenceEqual("data"u8))
            {
                long length = next - stream.Position - 8;
                if (length is < 1 or > MaxArt) break;
                stream.Position += 8;
                return Read(stream, (int)length);
            }
            bool meta = name.SequenceEqual("meta"u8), picture = name.SequenceEqual("covr"u8);
            if (picture || meta || name.SequenceEqual("moov"u8) || name.SequenceEqual("udta"u8) || name.SequenceEqual("ilst"u8))
            {
                if (meta) stream.Position += 4;
                if (Atom(stream, next, depth + 1, picture, ref remaining) is { } image) return image;
            }
            stream.Position = next;
        }
        return null;
    }
}
