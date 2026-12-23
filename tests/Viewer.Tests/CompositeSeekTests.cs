using Viewer.Core;
using Viewer.Imaging;

namespace Viewer.Tests;

public class CompositeSeekTests
{
    [Theory]
    [InlineData("loop.gif")]
    [InlineData("blend.apng")]
    [InlineData("poster.apng")]
    public void JumpReverseRepeatAndScaleMatchSequentialPlayback(string file)
    {
        using var source = PictureDecoder.Open(PictureTests.Sample(file));
        using var reference = PictureDecoder.Open(PictureTests.Sample(file));
        int last = source.Info.Count - 1;
        var frames = Enumerable.Range(0, last + 1).Select(i => reference.Read(i)).ToArray();
        foreach (int i in new[] { last, last - 1, last - 1, last, 0, 1, last, 0 })
        {
            var frame = source.Read(i);
            Assert.Equal(frames[i].DelayMs, frame.DelayMs);
            Assert.Equal(frames[i].Pixels, frame.Pixels);
            Array.Fill(frame.Pixels, (byte)17); // Callers own the returned pixels.
            Assert.Equal(reference.Read(i, 2).Pixels, source.Read(i, 2).Pixels);
        }
    }

    [Theory]
    [InlineData("loop.gif")]
    [InlineData("blend.apng")]
    public async Task WorkerTransfersKeepTheirPixelsAcrossQueuedSeeks(string name)
    {
        var stamp = FileStamp.Inspect(PictureTests.Sample(name));
        using var worker = new DecoderClient();
        using var source = PictureDecoder.Open(stamp.Path);
        int last = source.Info.Count - 1;
        int[] indices = [last, last - 1, 0, 1, 1, last, last - 1, 0, last];
        var expected = indices.Select((i, n) => source.Read(i, n % 3 == 0 ? 2 : 0)).ToArray();
        var actual = await Task.WhenAll(indices.Select((i, n) => worker.ReadAsync(stamp, i, n % 3 == 0 ? 2 : 0)));
        for (int i = 0; i < indices.Length; i++)
        {
            Assert.Equal(expected[i].DelayMs, actual[i].DelayMs);
            Assert.Equal(expected[i].Pixels, actual[i].Pixels);
        }
    }

    [Fact]
    public void TransparentPixelsAndRestorePreviousPreventAnIndependentSeek()
    {
        var folder = Directory.CreateTempSubdirectory("MoaView-gif-");
        string path = Path.Combine(folder.FullName, "opaque.gif");
        try
        {
            using (var stream = File.Create(path))
            {
                stream.Write("GIF89a"u8);
                stream.Write([2, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 255, 127, 0]);
                void Add(byte flags, byte x, byte width, byte codes)
                {
                    stream.Write([0x21, 0xf9, 4, flags, 1, 0, 0, 0]);
                    stream.Write([0x2c, x, 0, 0, 0, width, 0, 1, 0, 0, 2, 2, codes, (byte)(width == 1 ? 1 : 10), 0]);
                }
                Add(4, 0, 2, 0x04);  // black, black
                Add(4, 1, 1, 0x4c);  // right orange
                Add(5, 0, 2, 0x0c);  // orange, transparent
                Add(12, 0, 2, 0x04); // both black, restore previous after display
                Add(4, 0, 1, 0x44);  // left black
                Add(4, 0, 2, 0x4c);  // both orange, independent
                stream.WriteByte(0x3b);
            }
            using var source = PictureDecoder.Open(path);
            byte[] orange = [0, 127, 255, 255], black = [0, 0, 0, 255];
            Assert.Equal<byte>([.. orange, .. orange], source.Read(2).Pixels);
            Assert.Equal<byte>([.. orange, .. orange], source.Read(5).Pixels);
            Assert.Equal<byte>([.. black, .. black], source.Read(3).Pixels);
            Assert.Equal<byte>([.. black, .. orange], source.Read(4).Pixels);
            Assert.Equal<byte>([.. orange, .. orange], source.Read(2).Pixels);
        }
        finally
        {
            File.Delete(path);
            folder.Delete();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void FailedReadDoesNotDisposeTheLastValidFrame(int disposal)
    {
        // A 2x1 frame followed by a rectangle outside the logical screen.
        var folder = Directory.CreateTempSubdirectory("MoaView-gif-");
        string path = Path.Combine(folder.FullName, "broken.gif");
        try
        {
            using (var stream = File.Create(path))
            {
                stream.Write("GIF89a"u8);
                stream.Write([2, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 255, 127, 0]);
                stream.Write([0x21, 0xf9, 4, (byte)(disposal << 2), 5, 0, 0, 0]);
                stream.Write([0x2c, 0, 0, 0, 0, 2, 0, 1, 0, 0, 2, 2, 0x4c, 10, 0]);
                stream.Write([0x2c, 2, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x4c, 1, 0, 0x3b]);
            }
            using var source = PictureDecoder.Open(path);
            var first = source.Read(0);
            Assert.Throws<InvalidDataException>(() => source.Read(1));
            Assert.Equal(first.Pixels, source.Read(0).Pixels);
        }
        finally
        {
            File.Delete(path);
            folder.Delete();
        }
    }

    [Fact]
    public void SeekingAcrossAnEvictedHistoryRestoresOnlyTheDisposedRectangles()
    {
        // Single-pixel frames exercise keep, clear and restore-previous on
        // overlapping regions. Compute an independent full-canvas reference.
        const int count = 1200;
        var frames = new byte[count][];
        var canvas = new byte[5 * 3 * 4];
        var folder = Directory.CreateTempSubdirectory("MoaView-gif-");
        string path = Path.Combine(folder.FullName, "history.gif");
        try
        {
            using (var stream = File.Create(path))
            {
                stream.Write("GIF89a"u8);
                stream.Write([5, 0, 3, 0, 0x80, 0, 0, 0, 0, 0, 255, 127, 0]);
                for (int i = 0; i < count; i++)
                {
                    byte x = (byte)(i % 5), y = (byte)(i / 7 % 3);
                    int disposal = i % 3 + 1;
                    stream.Write([0x21, 0xf9, 4, (byte)(disposal << 2), (byte)(i % 9 + 1), 0, 0, 0]);
                    // One LZW block with clear, palette index 1, end.
                    stream.Write([0x2c, x, 0, y, 0, 1, 0, 1, 0, 0, 2, 2, 0x4c, 1, 0]);
                    int offset = (y * 5 + x) * 4;
                    var visible = (byte[])canvas.Clone();
                    new byte[] { 0, 127, 255, 255 }.CopyTo(visible, offset);
                    frames[i] = visible;
                    if (disposal == 1) canvas = (byte[])visible.Clone();
                    if (disposal == 2) Array.Clear(canvas, offset, 4);
                }
                stream.WriteByte(0x3b);
            }
            using var source = PictureDecoder.Open(path);
            foreach (int index in new[] { 1199, 1198, 1197, 1196, 1120, 1121, 65, 72, 71, 550, 547, 0, 1 })
            {
                var frame = source.Read(index);
                Assert.Equal((index % 9 + 1) * 10, frame.DelayMs);
                Assert.Equal(frames[index], frame.Pixels);
            }
        }
        finally
        {
            File.Delete(path);
            folder.Delete();
        }
    }
}
