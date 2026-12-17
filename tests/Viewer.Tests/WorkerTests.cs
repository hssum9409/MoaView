using System.Diagnostics;
using Viewer.Core;

namespace Viewer.Tests;

public class WorkerTests
{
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
        var expected = source.Read();
        var actual = await worker.ReadAsync(file, 0, 0);
        Assert.Equal(expected.Info, actual.Info);
        Assert.Equal(expected.Pixels, actual.Pixels);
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
