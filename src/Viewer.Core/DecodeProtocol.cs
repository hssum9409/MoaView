using System.IO.MemoryMappedFiles;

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

    public byte[]? CopyScRgb(MemoryMappedViewAccessor view)
    {
        if (!HasScRgb) return null;
        int start = PixelLimits.Length(Width, Height);
        return CopyPlane(view, start, checked(start * 2));
    }

    internal static byte[] CopyPlane(MemoryMappedViewAccessor view, int offset, int length)
    {
        // The handle may cover more than the requested view. Bound the bulk
        // read to that view and account for its offset within the mapping.
        if (!view.CanRead || offset < 0 || length < 0 || (long)offset + length > view.Capacity)
            throw new IOException(offset == 0 ? "불완전한 프레임입니다." : "불완전한 HDR 프레임입니다.");
        using var stream = new UnmanagedMemoryStream(view.SafeMemoryMappedViewHandle,
            checked(view.PointerOffset + offset), length, FileAccess.Read);
        var data = GC.AllocateUninitializedArray<byte>(length);
        stream.ReadExactly(data);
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
