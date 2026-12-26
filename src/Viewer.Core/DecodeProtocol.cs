namespace Viewer.Core;

public sealed record DecodeRequest(string Path, int Index, int MaxEdge, string Exchange, long Size, long WriteTime,
    bool IncludeHdr = false, int ArchiveIndex = -1, bool Pdf = false, int EpubImage = -1);
public sealed record DecodeReply(PictureInfo? Info = null, int Width = 0, int Height = 0, int Delay = 0, string? Error = null, bool HasScRgb = false)
{
    public int MappingLength(bool hdrRequested)
    {
        int length = PixelLimits.Length(Width, Height);
        if (!HasScRgb) return length;
        if (!hdrRequested || Info is not { Hdr: true, Animated: false } || length / 4 > PixelLimits.MaxHdrPixels)
            throw new InvalidDataException("잘못된 HDR 프레임입니다.");
        return checked(length * 3);
    }

    public byte[]? CopyScRgb(System.IO.MemoryMappedFiles.MemoryMappedViewAccessor view)
    {
        if (!HasScRgb) return null;
        int start = PixelLimits.Length(Width, Height);
        var data = GC.AllocateUninitializedArray<byte>(checked(start * 2));
        if (view.ReadArray(start, data, 0, data.Length) != data.Length) throw new IOException("불완전한 HDR 프레임입니다.");
        return data;
    }
}

public readonly record struct FileStamp(string Path, long Size, long WriteTime)
{
    public static FileStamp Inspect(string path)
    {
        var f = new FileInfo(path);
        return new(f.FullName, f.Length, f.LastWriteTimeUtc.Ticks);
    }
}
