using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using Viewer.Core;

namespace Viewer.Tests;

public class WorkerTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(29, 31)]
    [InlineData(65543, 83)]
    public void HdrCopiesRespectTheOffsetAndEndOfTheMappedView(int offset, int width)
    {
        var info = new PictureInfo("HEIC", width, 3, Depth: 10, Transfer: 16);
        var reply = new DecodeReply(info, width, 3, HasScRgb: true);
        int size = reply.MappingLength(true);
        byte[] bytes = Enumerable.Range(0, size).Select(i => (byte)(i % 251)).ToArray();
        using var map = MemoryMappedFile.CreateNew(null, offset + size + 128);
        using (var output = map.CreateViewStream(offset, size, MemoryMappedFileAccess.Write))
            output.Write(bytes);
        using var view = map.CreateViewAccessor(offset, size, MemoryMappedFileAccess.Read);
        Assert.Equal(bytes[..(size / 3)], DecodeReply.CopyPlane(view, 0, size / 3));
        Assert.Equal(bytes[(size / 3)..], reply.CopyScRgb(view));
        Assert.Throws<IOException>(() => DecodeReply.CopyPlane(view, -1, 1));
        Assert.Throws<IOException>(() => DecodeReply.CopyPlane(view, int.MaxValue, size));

        // The backing section still has all the bytes. The supplied view does not.
        using var shortView = map.CreateViewAccessor(offset, size - 1, MemoryMappedFileAccess.Read);
        Assert.Throws<IOException>(() => reply.CopyScRgb(shortView));
    }

    [Fact]
    public async Task ARealChildReadsKoreanPathsAndRecoversAfterExit()
    {
        using var worker = new DecoderClient();
        var webp = FileStamp.Inspect(PictureTests.Sample("한글 테스트/02.webp"));
        var error = await Record.ExceptionAsync(async () => await worker.ReadAsync(webp, 0, 320));
        Assert.Null(error);
        Assert.NotNull(worker.ProcessId);
        using var process = Process.GetProcessById(worker.ProcessId.Value);
        Assert.Equal("MoaView.DecodeHost", process.ProcessName);
        process.Kill();
        await process.WaitForExitAsync();
        var image = await worker.ReadAsync(FileStamp.Inspect(PictureTests.Sample("depth10.avif")), 0, 0);
        Assert.NotEqual(process.Id, worker.ProcessId);
        Assert.Equal(96 * 64 * 4, image.Pixels.Length);
        Assert.Equal(10, image.Info.Depth);
    }

    [Fact]
    public async Task InvalidImageDoesNotBreakTheNextRequest()
    {
        using var worker = new DecoderClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => worker.ReadAsync(FileStamp.Inspect(PictureTests.Sample("broken.avif")), 0, 0));
        var ok = await worker.ReadAsync(FileStamp.Inspect(PictureTests.Sample("ori6.jpg")), 0, 48);
        Assert.Equal((32, 48), (ok.Width, ok.Height));
    }

    [Theory]
    [InlineData("reference.jpg")]
    [InlineData("color/linear.jpg")]
    [InlineData("color/linear.png")]
    [InlineData("color/pq.png")]
    [InlineData("color/hlg-limited.png")]
    [InlineData("ori5.jpg")]
    [InlineData("ori6.jpg")]
    [InlineData("corners.png")]
    [InlineData("image.bmp")]
    [InlineData("sizes.ico")]
    public async Task WorkerOriginalMatchesReferencePixels(string name)
    {
        using var worker = new DecoderClient();
        var file = FileStamp.Inspect(PictureTests.Sample(name));
        using var source = Imaging.PictureDecoder.Open(file.Path);
        source.IncludeHdr = source.Info.Hdr;
        var expected = source.Read();
        int edge = Math.Max(expected.Width, expected.Height);
        foreach (int limit in new[] { 0, edge, edge + 1, edge - 1 })
        {
            var reference = limit >= edge || limit == 0 ? expected : source.Read(0, limit);
            var actual = await worker.ReadAsync(file, 0, limit, includeHdr: source.IncludeHdr);
            Assert.Equal(reference.Info, actual.Info);
            Assert.Equal((reference.Width, reference.Height), (actual.Width, actual.Height));
            Assert.Equal(reference.Pixels, actual.Pixels);
            Assert.Equal(reference.ScRgb, actual.ScRgb);
        }
    }

    [Fact]
    public async Task CancelledQueueDoesNotPreventNewRequests()
    {
        using var worker = new DecoderClient();
        using var cancellation = new CancellationTokenSource();
        var pending = worker.ReadAsync(FileStamp.Inspect(PictureTests.Sample("loop.avif")), 4, 0, cancellation.Token);
        for (int i = 0; i < 100 && worker.ProcessId == null; i++) await Task.Delay(2);
        cancellation.Cancel();
        try { await pending; } catch (OperationCanceledException) { }
        var frame = await worker.ReadAsync(FileStamp.Inspect(PictureTests.Sample("reference.jpg")), 0, 0)
                              .WaitAsync(TimeSpan.FromSeconds(6));
        Assert.Equal(96, frame.Width);
    }

    [Fact]
    public async Task TimedOutWorkerReleasesTheJobAndPipe()
    {
        using var worker = new DecoderClient(TimeSpan.FromMilliseconds(1));
        var path = FileStamp.Inspect(PictureTests.Sample("loop.avif"));
        await Assert.ThrowsAsync<TimeoutException>(() => worker.ReadAsync(path, 4, 0));
        Assert.Null(worker.ProcessId);
    }
}
