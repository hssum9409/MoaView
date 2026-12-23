using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Viewer.Core;
using Viewer.Imaging;

namespace Viewer.DecodeHost;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    [STAThread]
    private static int Main()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        SetErrorMode(0x8003);
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        PictureDecoder? active = null;
        FileStamp last = default;
        int lastEntry = -1;
        try
        {
            while (Console.ReadLine() is { } line)
            {
                if (line.Length > 256 * 1024) return 3;
                if (line == "release")
                {
                    active?.Dispose();
                    active = null;
                    continue;
                }
                try
                {
                    var req = JsonSerializer.Deserialize<DecodeRequest>(line) ?? throw new InvalidDataException();
                    if (req.MaxEdge is < 0 or > PixelLimits.MaxDimension || req.Index < 0 ||
                        !Guid.TryParseExact(req.Exchange, "N", out _) || MediaLibrary.LocalPath(req.Path) is not { } path)
                        throw new InvalidDataException();
                    var stamp = FileStamp.Inspect(path);
                    if (stamp.Size != req.Size || stamp.WriteTime != req.WriteTime)
                        throw new IOException("파일이 변경되었습니다.");
                    if (active == null || stamp != last || req.ArchiveIndex != lastEntry)
                    {
                        active?.Dispose();
                        active = null;
                        active = req.ArchiveIndex < 0 ? PictureDecoder.Open(path)
                            : PictureDecoder.OpenArchivePicture(stamp, req.ArchiveIndex);
                        lastEntry = req.ArchiveIndex;
                        last = stamp;
                    }
                    // Let WIC write full-resolution images straight to the IPC
                    // buffer. Keep frame buffers for transforms and animations.
                    var direct = req.Index == 0 && req.MaxEdge == 0 && active.Info is { Count: 1, Hdr: false }
                        ? active as IOriginalRaster : null;
                    active.IncludeHdr = req.IncludeHdr;
                    Frame? frame = direct == null ? active.ReadForTransfer(req.Index, req.MaxEdge) : null;
                    var info = frame?.Info ?? active.Info;
                    int width = frame?.Width ?? info.Width, height = frame?.Height ?? info.Height;
                    int length = PixelLimits.Length(width, height);
                    var reply = new DecodeReply(info, width, height, frame?.DelayMs ?? 0, HasScRgb: frame?.ScRgb != null);
                    int capacity = reply.MappingLength(req.IncludeHdr);
                    if (capacity != length + (frame?.ScRgb?.Length ?? 0)) throw new InvalidDataException();
                    using var map = MemoryMappedFile.CreateNew("Local\\MoaView-" + req.Exchange, capacity,
                        MemoryMappedFileAccess.ReadWrite);
                    using (var view = map.CreateViewAccessor(0, capacity, MemoryMappedFileAccess.Write))
                    {
                        if (direct != null)
                            direct.CopyOriginal(view.SafeMemoryMappedViewHandle.DangerousGetHandle() + checked((int)view.PointerOffset), length);
                        else view.WriteArray(0, frame!.Pixels, 0, length);
                        if (frame?.ScRgb is { } hdr) view.WriteArray(length, hdr, 0, hdr.Length);
                    }
                    if (info.Count == 1)
                    {
                        active.Dispose();
                        active = null;
                    }
                    Reply(reply);
                    if (Console.ReadLine() != "ok") break;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    active?.Dispose();
                    active = null;
                    Reply(new(Error: ex switch
                    {
                        FileNotFoundException or DirectoryNotFoundException => "파일을 찾을 수 없습니다.",
                        UnauthorizedAccessException => "파일을 읽을 권한이 없습니다.",
                        DllNotFoundException or EntryPointNotFoundException => "디코더 구성 파일을 확인해 주세요.",
                        InvalidDataException data when data.Message.Length <= 120 => data.Message,
                        NotSupportedException => "지원하지 않는 이미지 형식입니다.",
                        IOException => "파일이 변경되었거나 읽을 수 없습니다.",
                        _ => "손상된 이미지이거나 지원하지 않는 형식입니다."
                    }));
                }
            }
        }
        finally { active?.Dispose(); }
        return 0;
    }

    private static void Reply(DecodeReply response) => Console.WriteLine(JsonSerializer.Serialize(response));
}
