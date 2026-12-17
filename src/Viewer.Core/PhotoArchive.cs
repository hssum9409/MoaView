using System.Buffers.Binary;
using System.IO.Compression;

namespace Viewer.Core;

public sealed record ArchivePicture(string Name, int Ordinal);
public static class PhotoArchive
{
    public const int MaxEntries = 10_000;
    public const long MaxExpanded = 2L * 1024 * 1024 * 1024;
    public const int MaxPicture = 128 * 1024 * 1024;
    private const int MaxDirectory = 16 * 1024 * 1024;
    private const string TooLarge = "일반 ZIP·CBZ만 지원합니다. 최대 10,000개, 사진당 128 MiB, 전체 2 GiB입니다.";

    public static bool IsArchive(string path) => Path.GetExtension(path).ToLowerInvariant() is ".cbz" or ".zip";

    // Limit the central directory before ZipArchive materializes any names.
    // This reader deliberately accepts single-disk, non-ZIP64 archives only.
    private static FileStream Open(FileStamp archive)
    {
        // An EIP is one catalog photo. Only this bounded ZIP reader treats it as a container.
        bool eip = Path.GetExtension(archive.Path).Equals(".eip", StringComparison.OrdinalIgnoreCase);
        if ((!IsArchive(archive.Path) && !eip) || MediaLibrary.LocalPath(archive.Path) == null ||
            FileStamp.Inspect(archive.Path) != archive) throw new IOException("압축 파일이 변경되었습니다.");
        var stream = File.Open(archive.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length > MaxExpanded || stream.Length < 22) throw new InvalidDataException(TooLarge);
            byte[] tail = new byte[(int)Math.Min(65535 + 22, stream.Length)];
            stream.Position = stream.Length - tail.Length;
            stream.ReadExactly(tail);
            for (int i = tail.Length - 22; i >= 0; i--)
            {
                if (tail[i] != 0x50 || !tail.AsSpan(i, 4).SequenceEqual("PK\x05\x06"u8)) continue;
                var end = tail.AsSpan(i);
                if (BinaryPrimitives.ReadUInt16LittleEndian(end[20..]) != end.Length - 22) continue;
                int count = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
                long bytes = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
                long start = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
                if (BinaryPrimitives.ReadUInt32LittleEndian(end[4..]) != 0 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(end[8..]) != count || count > MaxEntries || bytes > MaxDirectory ||
                    start + bytes != stream.Length - end.Length) throw new InvalidDataException(TooLarge);
                stream.Position = 0;
                return stream;
            }
            throw new InvalidDataException("ZIP·CBZ 형식을 확인해 주세요.");
        }
        catch { stream.Dispose(); throw; }
    }

    private static string? PictureName(ZipArchiveEntry entry)
    {
        string name = entry.FullName.Replace('\\', '/');
        if (name.Length > 1024 || name.StartsWith('/') || name.Contains(':') || name.Any(char.IsControl) ||
            name.Split('/').Any(part => part is "" or "." or ".." or "__MACOSX") ||
            ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
            MediaLibrary.Classify(name) != MediaKind.Picture) return null;
        if (entry.Length > MaxPicture) throw new InvalidDataException(TooLarge);
        return name;
    }

    public static ArchivePicture[] List(FileStamp stamp, CancellationToken token = default)
    {
        using var file = Open(stamp);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries) throw new InvalidDataException(TooLarge);
        var items = new List<ArchivePicture>();
        long total = 0;
        for (int i = 0; i < zip.Entries.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = zip.Entries[i];
            if (entry.Length > MaxExpanded - total) throw new InvalidDataException(TooLarge);
            total += entry.Length;
            if (PictureName(entry) is { } name) items.Add(new(name, i));
        }
        if (items.Count == 0) throw new InvalidDataException("압축 파일에 표시할 사진이 없습니다.");
        return items.OrderBy(p => p, Comparer<ArchivePicture>.Create(Compare)).ToArray();
    }

    private static int Compare(ArchivePicture a, ArchivePicture b)
    {
        var left = a.Name.Split('/');
        var right = b.Name.Split('/');
        for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            if ((i == left.Length - 1) != (i == right.Length - 1)) return left.Length.CompareTo(right.Length);
            int order = MediaLibrary.Names.Compare(left[i], right[i]);
            if (order != 0) return order;
        }
        return a.Ordinal.CompareTo(b.Ordinal);
    }

    // Called by the isolated worker. No entry name is ever used as a disk path.
    public static byte[] ReadPhoto(FileStamp stamp, int ordinal) => ReadPhoto(stamp, ordinal, out _);

    public static byte[] ReadPhoto(FileStamp stamp, int ordinal, out string name)
    {
        using var file = Open(stamp);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries || (uint)ordinal >= zip.Entries.Count) throw new InvalidDataException();
        var entry = zip.Entries[ordinal];
        name = PictureName(entry) ?? throw new InvalidDataException("읽을 수 없는 사진입니다.");
        if (entry.Length < 8) throw new InvalidDataException("읽을 수 없는 사진입니다.");
        using var source = entry.Open();
        var data = GC.AllocateUninitializedArray<byte>((int)entry.Length, pinned: true);
        source.ReadExactly(data);
        if (source.ReadByte() != -1) throw new InvalidDataException("압축 파일의 크기가 일치하지 않습니다.");
        return data;
    }
}
