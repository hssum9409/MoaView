using System.IO.Compression;

namespace Viewer.Core;

// The outer archive's entry number, never a member-supplied disk path, identifies an embedded book.
public readonly record struct BookSource(FileStamp File, int Entry = -1)
{
    internal void CheckStandalone(string extension)
    {
        if (Entry != -1 || !Path.GetExtension(File.Path).Equals(extension, StringComparison.OrdinalIgnoreCase) ||
            MediaLibrary.LocalPath(File.Path) == null || FileStamp.Inspect(File.Path) != File)
            throw new IOException("전자책이 변경되었거나 로컬 파일이 아닙니다.");
    }

    internal byte[] ReadEmbedded(string extension, CancellationToken token = default)
    {
        using var stream = PhotoArchive.Open(File);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        if (zip.Entries.Count > PhotoArchive.MaxEntries || (uint)Entry >= zip.Entries.Count)
            throw new InvalidDataException("압축 파일에서 책을 찾을 수 없습니다.");
        var item = zip.Entries[Entry];
        if (PhotoArchive.SafeName(item) is not { } name || !MediaLibrary.IsEbook(name) ||
            !Path.GetExtension(name).Equals(extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("올바른 전자책 항목이 아닙니다.");
        if (item.Length > PixelLimits.MaxBytes) throw new InvalidDataException("압축 안의 전자책은 한 권에 최대 256 MiB까지 지원합니다.");
        return PhotoArchive.ReadEntry(item, PixelLimits.MaxBytes, token: token);
    }
}

// This index is shared by the text parser and the isolated picture decoder. The latter
// keeps a single container open so turning pages never re-inflates the whole outer ZIP.
internal sealed class EpubArchive : IDisposable
{
    private readonly ZipArchive _zip;
    private readonly Dictionary<string, int> _entries = new(StringComparer.Ordinal);

    public EpubArchive(BookSource source, CancellationToken token = default)
    {
        Stream stream;
        if (source.Entry < 0)
        {
            source.CheckStandalone(".epub");
            stream = File.OpenRead(source.File.Path);
        }
        else stream = new MemoryStream(source.ReadEmbedded(".epub", token), false);
        try
        {
            _zip = new ZipArchive(PhotoArchive.CheckDirectory(stream), ZipArchiveMode.Read);
            if (_zip.Entries.Count > PhotoArchive.MaxEntries) throw new InvalidDataException("EPUB 구성 파일이 너무 많습니다.");
            long size = 0;
            for (int i = 0; i < _zip.Entries.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var item = _zip.Entries[i];
                if (item.Length > PhotoArchive.MaxExpanded - size) throw new InvalidDataException("EPUB 크기가 2 GiB를 넘습니다.");
                size += item.Length;
                if (PhotoArchive.SafeName(item) is { } name && !_entries.TryAdd(name, i))
                    throw new InvalidDataException("EPUB에 같은 경로의 항목이 여러 개 있습니다.");
            }
        }
        catch { stream.Dispose(); throw; }
    }

    public int IndexOf(string name) => _entries.GetValueOrDefault(name, -1);

    public byte[] Read(string name, int limit, CancellationToken token)
    {
        if (!_entries.TryGetValue(name, out int index)) throw new InvalidDataException("EPUB 구성 파일을 찾을 수 없습니다.");
        return PhotoArchive.ReadEntry(_zip.Entries[index], limit, token: token);
    }

    public byte[] ReadImage(int index, out string name)
    {
        if ((uint)index >= _zip.Entries.Count || PhotoArchive.SafeName(_zip.Entries[index]) is not { } path ||
            MediaLibrary.Classify(path) != MediaKind.Picture || MediaLibrary.IsRaw(path))
            throw new InvalidDataException("EPUB에 포함된 그림을 읽을 수 없습니다.");
        name = path;
        return PhotoArchive.ReadEntry(_zip.Entries[index], PhotoArchive.MaxPicture, true);
    }

    public void Dispose() => _zip.Dispose();
}

public readonly record struct BookSpread
{
    public int First { get; }
    public int Previous { get; }
    public int Next { get; }
    public bool HasSecond { get; }
    public int Last => HasSecond ? First + 1 : First;

    // The cover and wide illustrations occupy one spread each. A final odd page stays visible.
    public BookSpread(int count, int selected, bool two, IReadOnlySet<int>? wide = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        selected = Math.Clamp(selected, 0, count - 1);
        if (!two)
        {
            First = selected;
            Previous = Math.Max(0, selected - 1);
            Next = Math.Min(count - 1, selected + 1);
            return;
        }
        // Pairing restarts after the cover or the most recent panorama.
        // Only those boundaries matter, regardless of the total page count.
        int boundary = 0;
        if (selected > 1 && wide is { Count: > 0 })
            foreach (int page in wide)
                if (page > boundary && page < selected) boundary = page;
        int PairStart(int page) => page <= boundary ? boundary : boundary + 1 + 2 * ((page - boundary - 1) / 2);
        bool single = selected == 0 || wide?.Contains(selected) == true;
        First = single ? selected : PairStart(selected);
        Previous = PairStart(First - 1);
        HasSecond = !single && First + 1 < count && wide?.Contains(First + 1) != true;
        Next = Last + 1 < count ? Last + 1 : First;
    }
}
