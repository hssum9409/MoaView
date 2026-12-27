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
        using var pages = new ArchivePageReader();
        BookSource last = default;
        EpubArchive? epub = null;
        int lastImage = -1;
        bool lastPdf = false;
        try
        {
            while (Console.ReadLine() is { } line)
            {
                if (line.Length > 256 * 1024) return 3;
                if (line == "release")
                {
                    pages.Reset();
                    active?.Dispose();
                    active = null;
                    epub?.Dispose();
                    epub = null;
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
                    var source = new BookSource(stamp, req.ArchiveIndex);
                    if (req.ArchiveIndex < 0 || req.Pdf || req.EpubImage >= 0) pages.Reset();
                    if (source != last || req.EpubImage < 0)
                    {
                        epub?.Dispose();
                        epub = null;
                    }
                    if (active == null || source != last || req.EpubImage != lastImage || req.Pdf != lastPdf)
                    {
                        active?.Dispose();
                        active = null;
                        if (req.Pdf) active = new PdfDecoder(source);
                        else if (req.EpubImage >= 0)
                        {
                            epub ??= new EpubArchive(source);
                            var data = epub.ReadImage(req.EpubImage, out var name);
                            active = PictureDecoder.FromPinnedData(data, name);
                        }
                        else if (req.ArchiveIndex < 0) active = PictureDecoder.Open(path);
                        else
                        {
                            var data = pages.ReadPhoto(stamp, req.ArchiveIndex, out var name);
                            active = PictureDecoder.FromPinnedData(data, name);
                        }
                        last = source;
                        lastPdf = req.Pdf;
                        lastImage = req.EpubImage;
                    }
                    // Let WIC write full-resolution images straight to the IPC
                    // buffer. Keep frame buffers for transforms and animations.
                    bool original = req.MaxEdge == 0 || req.MaxEdge >= Math.Max(active.Info.Width, active.Info.Height);
                    var direct = req.Index == 0 && original && active.Info is { Count: 1, Hdr: false }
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
                    using (var view = map.CreateViewStream(0, capacity, MemoryMappedFileAccess.Write))
                    {
                        if (direct != null)
                            direct.CopyOriginal(view.SafeMemoryMappedViewHandle.DangerousGetHandle() + checked((int)view.PointerOffset), length);
                        else
                        {
                            view.Write(frame!.Pixels, 0, length);
                            if (frame.ScRgb is { } hdr) view.Write(hdr);
                        }
                    }
                    if (info.Count == 1 && !req.Pdf)
                    {
                        active.Dispose();
                        active = null;
                    }
                    Reply(reply);
                    if (Console.ReadLine() != "ok") break;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    pages.Reset();
                    active?.Dispose();
                    active = null;
                    epub?.Dispose();
                    epub = null;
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
        finally { active?.Dispose(); epub?.Dispose(); }
        return 0;
    }

    private static void Reply(DecodeReply response) => Console.WriteLine(JsonSerializer.Serialize(response));
}
