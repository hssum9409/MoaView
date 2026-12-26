using System.Runtime.InteropServices;
using Viewer.Core;

namespace Viewer.Imaging;

// Only the isolated worker constructs this decoder. Blocking WinRT waits run on
// the thread pool (MTA), not the WPF/WIC STA that owns the worker command loop.
internal sealed class PdfDecoder : PictureDecoder
{
    [DllImport("MoaPdf.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MoaPdfOpen(string? path, byte[]? content, int length, out nint handle, out int count);
    [DllImport("MoaPdf.dll")]
    private static extern int MoaPdfRead(nint handle, int page, int edge, out int width, out int height, out nint pixels, out nint bytes);
    [DllImport("MoaPdf.dll")]
    private static extern void MoaPdfFree(nint pixels);
    [DllImport("MoaPdf.dll")]
    private static extern void MoaPdfClose(nint handle);

    private nint _document;
    private PictureInfo _info;
    public override PictureInfo Info => _info;

    internal PdfDecoder(BookSource book)
    {
        int pages = Task.Run(() =>
        {
            byte[]? content = null;
            if (book.Entry == -1) book.CheckStandalone(".pdf");
            else content = book.ReadEmbedded(".pdf");
            int hr = MoaPdfOpen(content == null ? book.File.Path : null, content, content?.Length ?? 0, out _document, out int count);
            if (hr == unchecked((int)0x8000000B)) throw new InvalidDataException("PDF는 1~12,000쪽까지 열 수 있습니다.");
            if (hr < 0) throw new InvalidDataException("PDF를 열 수 없습니다. 암호가 걸렸거나 손상된 파일인지 확인해 주세요.");
            return count;
        }).GetAwaiter().GetResult();
        _info = new("PDF", 1, 1, pages);
    }

    public override Frame Read(int index = 0, int maxEdge = 0) => Task.Run(() =>
    {
        if ((uint)index >= Info.Count || MoaPdfRead(_document, index, maxEdge > 0 ? maxEdge : 2048,
                out int w, out int h, out var pixels, out var bytes) < 0)
            throw new InvalidDataException("PDF의 해당 페이지를 표시할 수 없습니다.");
        try
        {
            var data = GC.AllocateUninitializedArray<byte>(PixelLimits.Length(w, h));
            Marshal.Copy(bytes, data, 0, data.Length);
            _info = Info with { Width = w, Height = h };
            return new Frame(Info, w, h, 0, data);
        }
        finally { MoaPdfFree(pixels); }
    }).GetAwaiter().GetResult();

    public override void Dispose()
    {
        var handle = Interlocked.Exchange(ref _document, 0);
        if (handle != 0) Task.Run(() => MoaPdfClose(handle)).GetAwaiter().GetResult();
    }
}
