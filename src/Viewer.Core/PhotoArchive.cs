using System.Buffers.Binary;
using System.IO.Compression;

namespace Viewer.Core;

public sealed record ArchivePicture(string Name, int Ordinal);
public enum ArchiveKind { Picture, Ebook, Video, Audio, Subtitle }
public sealed record ArchiveMember(string Name, int Ordinal, long Length, DateTime Modified, ArchiveKind Kind);

public sealed class ArchiveContents(ArchiveMember[] items)
{
    public ArchiveMember[] Items { get; } = items;
    public ArchivePicture[] Pictures { get; } = items.Where(i => i.Kind == ArchiveKind.Picture)
        .Select(i => new ArchivePicture(i.Name, i.Ordinal)).ToArray();
    public ArchiveMember[] Books { get; } = items.Where(i => i.Kind == ArchiveKind.Ebook).ToArray();
    public ArchiveMember[] Tracks { get; } = items.Where(i => i.Kind is ArchiveKind.Video or ArchiveKind.Audio).ToArray();

    public ArchiveMember? SubtitleFor(ArchiveMember movie, ArchiveMember? preferred = null)
    {
        if (movie.Kind != ArchiveKind.Video) return null;
        string prefix = Path.ChangeExtension(movie.Name, null);
        return Items.Where(i => i.Kind == ArchiveKind.Subtitle &&
                string.Equals(Path.ChangeExtension(i.Name, null), prefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(i => i == preferred)
            .ThenByDescending(i => i.Name.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
    }
}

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
    internal static FileStream Open(FileStamp archive)
    {
        // An EIP is one catalog photo. Only this bounded ZIP reader treats it as a container.
        bool eip = Path.GetExtension(archive.Path).Equals(".eip", StringComparison.OrdinalIgnoreCase);
        if ((!IsArchive(archive.Path) && !eip) || MediaLibrary.LocalPath(archive.Path) == null ||
            FileStamp.Inspect(archive.Path) != archive) throw new IOException("압축 파일이 변경되었습니다.");
        return CheckDirectory(File.Open(archive.Path, FileMode.Open, FileAccess.Read, FileShare.Read));
    }

    internal static T CheckDirectory<T>(T stream) where T : Stream
    {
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

    internal static string? SafeName(ZipArchiveEntry entry)
    {
        string name = entry.FullName.Replace('\\', '/');
        if (name.Length > 1024 || name.StartsWith('/') || name.Contains(':') || name.Any(char.IsControl) ||
            name.Split('/').Any(part => part is "" or "." or ".." or "__MACOSX") ||
            ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) return null;
        return name;
    }

    private static string? PictureName(ZipArchiveEntry entry)
    {
        if (SafeName(entry) is not { } name || MediaLibrary.Classify(name) != MediaKind.Picture) return null;
        if (entry.Length > MaxPicture) throw new InvalidDataException(TooLarge);
        return name;
    }

    public static ArchivePicture[] List(FileStamp stamp, CancellationToken token = default)
    {
        var pictures = Inspect(stamp, token).Pictures;
        if (pictures.Length == 0) throw new InvalidDataException("압축 파일에 표시할 사진이 없습니다.");
        return pictures;
    }

    internal static ArchiveKind? Kind(string name) => MediaLibrary.Classify(name) switch
    {
        MediaKind.Picture => ArchiveKind.Picture,
        MediaKind.Audio => ArchiveKind.Audio,
        MediaKind.Video => ArchiveKind.Video,
        _ when MediaLibrary.IsEbook(name) => ArchiveKind.Ebook,
        _ when Path.GetExtension(name).ToLowerInvariant() is ".srt" or ".vtt" => ArchiveKind.Subtitle,
        _ => null
    };

    public static ArchiveContents Inspect(FileStamp stamp, CancellationToken token = default)
    {
        using var file = Open(stamp);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries) throw new InvalidDataException(TooLarge);
        var items = new List<ArchiveMember>();
        long total = 0;
        for (int i = 0; i < zip.Entries.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = zip.Entries[i];
            if (entry.Length > MaxExpanded - total) throw new InvalidDataException(TooLarge);
            total += entry.Length;
            if (SafeName(entry) is not { } name || Kind(name) is not { } kind) continue;
            if (kind == ArchiveKind.Picture && entry.Length > MaxPicture) throw new InvalidDataException(TooLarge);
            items.Add(new(name, i, entry.Length, entry.LastWriteTime.DateTime, kind));
        }
        if (!items.Any(i => i.Kind != ArchiveKind.Subtitle))
            throw new InvalidDataException("압축 파일에서 열 수 있는 사진, 전자책, 동영상 또는 음악을 찾지 못했습니다.");
        items.Sort(Compare);
        return new(items.ToArray());
    }

    private static int Compare(ArchiveMember a, ArchiveMember b)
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

    internal static ZipArchiveEntry Member(ZipArchive zip, ArchiveMember expected)
    {
        if (zip.Entries.Count <= MaxEntries && (uint)expected.Ordinal < zip.Entries.Count)
        {
            var entry = zip.Entries[expected.Ordinal];
            if (SafeName(entry) is { } name && name == expected.Name && expected.Length == entry.Length &&
                entry.Length >= 0 && entry.Length <= MaxExpanded && expected.Kind == Kind(name))
                return entry;
        }
        throw new InvalidDataException("압축 파일의 항목이 변경되었습니다.");
    }

    internal static void Copy(ZipArchiveEntry item, Stream output, CancellationToken token)
    {
        using var input = item.Open();
        byte[] buffer = new byte[65536];
        long remaining = item.Length;
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            int n = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (n == 0) throw new InvalidDataException("압축된 파일이 잘렸습니다.");
            output.Write(buffer, 0, n);
            remaining -= n;
        }
        if (input.ReadByte() != -1) throw new InvalidDataException("압축된 파일의 크기가 일치하지 않습니다.");
    }

    public static Task SaveCopyAsync(FileStamp stamp, ArchiveMember item, string destination, CancellationToken token)
        => Task.Run(() =>
    {
        if (MediaLibrary.LocalPath(destination) is not { } local ||
            !Path.GetExtension(local).Equals(Path.GetExtension(item.Name), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("원래 확장자를 유지하고 이 PC의 저장 위치를 선택해 주세요.");
        using var file = Open(stamp);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        var entry = Member(zip, item);
        string temporary = Path.Combine(Path.GetDirectoryName(local)!, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                Copy(entry, output, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, local, false);
        }
        finally { File.Delete(temporary); }
    }, token);

    public static byte[] ReadPhoto(FileStamp stamp, int ordinal, out string name)
    {
        using var file = Open(stamp);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries || (uint)ordinal >= zip.Entries.Count) throw new InvalidDataException();
        var entry = zip.Entries[ordinal];
        name = PictureName(entry) ?? throw new InvalidDataException("읽을 수 없는 사진입니다.");
        if (entry.Length < 8) throw new InvalidDataException("읽을 수 없는 사진입니다.");
        return ReadEntry(entry, MaxPicture, true);
    }

    internal static byte[] ReadEntry(ZipArchiveEntry entry, int limit, bool pinned = false, CancellationToken token = default)
    {
        if (entry.Length < 0 || entry.Length > limit) throw new InvalidDataException("압축된 항목이 읽기 제한을 초과했습니다.");
        token.ThrowIfCancellationRequested();
        using var source = entry.Open();
        var data = GC.AllocateUninitializedArray<byte>((int)entry.Length, pinned: pinned);
        for (int offset = 0; offset < data.Length; offset += 65536)
        {
            token.ThrowIfCancellationRequested();
            source.ReadExactly(data.AsSpan(offset, Math.Min(data.Length - offset, 65536)));
        }
        if (source.ReadByte() != -1) throw new InvalidDataException("압축 파일의 크기가 일치하지 않습니다.");
        return data;
    }
}
