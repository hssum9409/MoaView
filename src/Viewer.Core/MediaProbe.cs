using System.Buffers.Binary;

namespace Viewer.Core;

// Extensions select folder candidates. Only a bounded signature check selects
// the playback engine. The actual codec still validates the complete stream.
public readonly record struct MediaProbe(MediaKind Kind, string Format)
{
    private const int HeaderLimit = 4096;
    public static Task<MediaProbe> ReadAsync(FileStamp file, CancellationToken cancel) => Task.Run(() =>
    {
        cancel.ThrowIfCancellationRequested();
        using var stream = File.Open(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> bytes = stackalloc byte[HeaderLimit];
        int len = stream.ReadAtLeast(bytes, HeaderLimit, throwOnEndOfStream: false);
        cancel.ThrowIfCancellationRequested();
        return Identify(bytes[..len], file.Path);
    }, cancel);

    public static MediaProbe Identify(ReadOnlySpan<byte> data, string path)
    {
        var probe = Identify(data);
        if (probe.Kind != MediaKind.Picture && MediaLibrary.Classify(path) == MediaKind.Audio)
            return IdentifyAudio(data[..Math.Min(data.Length, HeaderLimit)], path, probe);
        // Some camera files start with ordinary TIFF, an embedded JPEG or
        // no signature the player can classify. The RAW reader validates them.
        if (MediaLibrary.IsRaw(path) && (probe.Kind == MediaKind.Unknown ||
            probe.Format == "TIFF" || probe.Format == "JPEG" && Path.GetExtension(path).Equals(".raw", StringComparison.OrdinalIgnoreCase)))
            return new(MediaKind.Picture, "RAW");
        return probe;
    }

    private static MediaProbe IdentifyAudio(ReadOnlySpan<byte> h, string path, MediaProbe container)
    {
        static MediaProbe Track(string format) => new(MediaKind.Audio, format);
        if (h.Length >= 12)
        {
            if ((h.StartsWith("RIFF"u8) || h.StartsWith("RF64"u8)) && h[8..].StartsWith("WAVE"u8)) return Track("WAV");
            if (h.StartsWith("FORM"u8) && (h[8..].StartsWith("AIFF"u8) || h[8..].StartsWith("AIFC"u8))) return Track("AIFF");
            if (h.StartsWith("fLaC"u8)) return Track("FLAC");
            if (h.StartsWith("OggS"u8)) return Track(h.IndexOf("OpusHead"u8) >= 0 ? "Opus" : "OGG");
            if (container.Format == "ASF") return Track("WMA");
            if (container.Format is "MP4" or "MOV") return Track("M4A");
            if (h.StartsWith("ID3"u8) && h[3] is >= 2 and <= 4)
                return Track(Path.GetExtension(path).Equals(".aac", StringComparison.OrdinalIgnoreCase) ? "AAC" : "MP3");
            if (h[0] == 0xff && (h[1] & 0xe0) == 0xe0)
            {
                if ((h[1] & 0xf6) == 0xf0) return Track("AAC");
                if ((h[1] & 6) == 2 && (h[1] & 0x18) != 8 && (h[2] & 0xf0) != 0xf0 && (h[2] & 12) != 12)
                    return Track("MP3");
            }
        }
        return new(MediaKind.Unknown, "");
    }

    public static MediaProbe Identify(ReadOnlySpan<byte> data)
    {
        var h = data[..Math.Min(data.Length, HeaderLimit)];
        static MediaProbe Image(string format) => new(MediaKind.Picture, format);
        static MediaProbe Video(string format) => new(MediaKind.Video, format);
        if (h.Length < 8) return new(MediaKind.Unknown, "");
        if (h.StartsWith("FUJIFILMCCD-RAW "u8) || h.StartsWith("IIRO"u8) || h.StartsWith("IIRS"u8) ||
            h.StartsWith("ARRI\u0012\u0034\u0056\u0078"u8) || h.StartsWith("LELR"u8) ||
            (h[0] == 0x89 && h[1..].StartsWith("LFP\r\n\u001A\n"u8)) ||
            h.StartsWith("MMOR"u8) || h.StartsWith("IIU\0"u8) || h.StartsWith("FOVb"u8) ||
            h.StartsWith("II*\0\u0010\0\0\0CR\u0002\0"u8) || h.StartsWith("II\u001A\0\0\0HEAPCCDR"u8)) return Image("RAW");
        if (h.StartsWith("RIFF"u8))
        {
            if (h[8..].StartsWith("WEBP"u8)) return Image("WebP");
            if (h[8..].StartsWith("AVI "u8)) return Video("AVI");
        }
        if (h[4..].StartsWith("ftyp"u8))
        {
            int start = 8;
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(h);
            if (size == 1 && h.Length >= 16)
            {
                size = BinaryPrimitives.ReadUInt64BigEndian(h[8..]);
                start = 16;
            }
            int length = (int)Math.Min(size, (ulong)h.Length);
            if (length < start + 8) return new(MediaKind.Unknown, "");
            bool heif = false;
            for (int p = start; p + 4 <= length; p += 4)
            {
                if (p == start + 4) continue; // minor version
                var brand = h.Slice(p, 4);
                if (brand.SequenceEqual("crx "u8)) return Image("RAW");
                if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8)) return Image("AVIF");
                heif |= brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) ||
                      brand.SequenceEqual("hevc"u8) || brand.SequenceEqual("hevx"u8) ||
                      brand.SequenceEqual("heim"u8) || brand.SequenceEqual("heis"u8) ||
                      brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8);
            }
            if (heif) return Image("HEIC");
            return Video(h[start..].StartsWith("qt  "u8) ? "MOV" : "MP4");
        }
        if (h[0] == 0x1a && h[1] == 0x45 && h[2] == 0xdf && h[3] == 0xa3)
            return Video(h.IndexOf("webm"u8) >= 0 ? "WebM" : "MKV");
        if (h[0] == 0x30 && h[1] == 0x26 && h[2] == 0xb2 && h[3] == 0x75) return Video("ASF");
        if (h[4..].StartsWith("moov"u8) || h[4..].StartsWith("mdat"u8) ||
            h[4..].StartsWith("wide"u8) || h[4..].StartsWith("free"u8)) return Video("MOV");
        if (h[0] == 0 && h[1] == 0 && h[2] == 1 && h[3] is 0xba or 0xb3) return Video("MPEG");
        if (h.Length > 388 && ((h[0] == 0x47 && h[188] == 0x47 && h[376] == 0x47) ||
            (h[4] == 0x47 && h[196] == 0x47 && h[388] == 0x47))) return Video("TS");
        if (h[0] == 137 && h[1..].StartsWith("PNG\r\n\u001a\n"u8)) return Image("PNG");
        if (h[0] == 255 && h[1] == 216) return Image("JPEG");
        if (h.StartsWith("BM"u8)) return Image("BMP");
        if (h.StartsWith("GIF8"u8)) return Image("GIF");
        if (h.StartsWith("II*\0"u8) || h.StartsWith("MM\0*"u8)) return Image("TIFF");
        if (h.StartsWith("\0\0\u0001\0"u8)) return Image("ICO");
        return new(MediaKind.Unknown, "");
    }
}
