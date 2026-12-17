using Viewer.Core;
using Viewer.Imaging;

namespace Viewer.Tests;

public class ColorTests
{
    private static string Sample(string name) => PictureTests.Sample("color/" + name);
    private static int P(Frame frame, int x, int y, int channel = 2) => frame.Pixels[(y * frame.Width + x) * 4 + channel];

    [Fact]
    public void HighPrecisionMappingChecksTheRequestAndBounds()
    {
        var info = new PictureInfo("HEIC", 64, 48, Depth: 10, Transfer: 16);
        var reply = new DecodeReply(info, 64, 48, HasScRgb: true);
        Assert.Equal(64 * 48 * 12, reply.MappingLength(true));
        Assert.Throws<InvalidDataException>(() => reply.MappingLength(false));
        Assert.Throws<InvalidDataException>(() => (reply with { Info = info with { Transfer = 0 } }).MappingLength(true));
        Assert.Throws<InvalidDataException>(() => (reply with { Info = info with { Count = 2 } }).MappingLength(true));
        Assert.Throws<InvalidDataException>(() => (reply with { Width = 8192, Height = 4097 }).MappingLength(true));
        Assert.Equal(64 * 48 * 4, (reply with { HasScRgb = false }).MappingLength(true));
    }

    [Theory]
    [InlineData("principal.heic")]
    [InlineData("collection.heic")]
    [InlineData("tiles.heif")]
    [InlineData("alpha.heic")]
    public void HeicSelectsFullPrimaryAndCompositesTiles(string file)
    {
        using var decoder = PictureDecoder.Open(Sample(file));
        var image = decoder.Read();
        Assert.Equal(("HEIC", 192, 128), (image.Info.Format, image.Width, image.Height));
        Assert.Contains("내장 HEIC", image.Info.Details);
        Assert.InRange(P(image, 20, 15), 225, 245);
        Assert.InRange(P(image, 180, 109, 0), 210, 242);
        Assert.InRange(P(image, 181, 115, 3), file == "alpha.heic" ? 86 : 255, file == "alpha.heic" ? 95 : 255);
        var small = decoder.Read(0, 48);
        Assert.Equal((48, 32), (small.Width, small.Height));
    }

    [Fact]
    public void HeicOrientationOnlyAppliedOnce()
    {
        using var decoder = PictureDecoder.Open(Sample("rotated.heic"));
        var frame = decoder.Read();
        Assert.Equal((128, 192), (frame.Width, frame.Height));
        Assert.True(P(frame, 60, 20) > 225 && P(frame, 60, 172, 0) > 220);
    }

    [Fact]
    public async Task ProcessSurvivesTruncatedHeicAndReadsTenBit()
    {
        using var worker = new DecoderClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => worker.ReadAsync(FileStamp.Inspect(Sample("truncated.heic")), 0, 0));
        int? id = worker.ProcessId;
        Assert.NotNull(id);
        var next = await worker.ReadAsync(FileStamp.Inspect(Sample("pq.heic")), 0, 0);
        Assert.Equal(id, worker.ProcessId);
        Assert.Equal(10, next.Info.Depth);
    }

    [Theory]
    [InlineData("linear.jpg")]
    [InlineData("linear.png")]
    [InlineData("linear.avif")]
    [InlineData("linear.heic")]
    [InlineData("linear-nclx.heic")]
    [InlineData("linear.webp")]
    public void EmbeddedLinearGrayMapsToSrgbForFullAndSmall(string name)
    {
        using var decoder = PictureDecoder.Open(Sample(name));
        var image = decoder.Read();
        var thumb = decoder.Read(0, 48);
        Assert.InRange(P(image, 64, 34), 182, 194);
        Assert.InRange(P(thumb, 16, 9), 182, 194);
    }

    [Fact]
    public void BrokenProfileFallsBackWithoutBreakingPhoto()
    {
        using var decoder = PictureDecoder.Open(Sample("bad-icc.webp"));
        var frame = decoder.Read();
        Assert.Equal(128, P(frame, 28, 42));
        Assert.Contains("기본 색상", frame.Info.Color);
    }

    [Fact]
    public void P3ConversionExpandsRedAndPreservesAlpha()
    {
        using var decoder = PictureDecoder.Open(Sample("p3.heic"));
        var f = decoder.Read();
        Assert.Contains("Display P3", f.Info.Color);
        Assert.InRange(P(f, 50, 50), 203, 213);
        Assert.InRange(P(f, 50, 50, 1), 76, 88);
        Assert.InRange(P(f, 50, 50, 0), 0, 14);
        Assert.Equal(255, P(f, 50, 50, 3));
    }

    [Theory]
    [InlineData("pq.heic", 10, 15)]
    [InlineData("pq.avif", 10, 15)]
    [InlineData("pq.png", 10, 15)]
    [InlineData("pq-limited.png", 10, 15)]
    [InlineData("hlg.heic", 2.3, 2.9)]
    [InlineData("hlg.avif", 2.3, 2.9)]
    [InlineData("hlg.png", 2.3, 2.9)]
    [InlineData("hlg-limited.png", 2.3, 2.9)]
    public async Task HighPrecisionIsOptInAndRetainsSuperWhiteOverIpc(string file, float min, float max)
    {
        using var worker = new DecoderClient();
        var stamp = FileStamp.Inspect(Sample(file));
        var small = await worker.ReadAsync(stamp, 0, 96);
        Assert.Null(small.ScRgb);
        var full = await worker.ReadAsync(stamp, 0, 0, includeHdr: true);
        Assert.NotNull(full.ScRgb);
        Assert.Equal(192 * 128 * 8, full.ScRgb.Length);
        Assert.InRange((float)BitConverter.ToHalf(full.ScRgb, 171 * 8), min, max);
        var f = await worker.ReadAsync(stamp, 0, 96, includeHdr: true);
        Assert.True(f.Info.Hdr);
        Assert.Equal(small.Pixels, f.Pixels);
        Assert.NotNull(f.ScRgb);
        Assert.Equal(96 * 64 * 8, f.ScRgb.Length);
        int offset = (22 * f.Width + 84) * 8;
        for (int c = 0; c < 6; c += 2)
            Assert.InRange((float)BitConverter.ToHalf(f.ScRgb, offset + c), min, max);
        Assert.Equal(1f, (float)BitConverter.ToHalf(f.ScRgb, offset + 6));
        var plain = await worker.ReadAsync(FileStamp.Inspect(Sample("plain.heic")), 0, 96, includeHdr: true);
        Assert.Null(plain.ScRgb);
    }

    [Theory]
    [InlineData("pq.heic", 40, 60)]
    [InlineData("pq.avif", 40, 60)]
    [InlineData("pq.png", 40, 60)]
    [InlineData("pq-limited.png", 40, 60)]
    [InlineData("hlg.heic", 52, 80)]
    [InlineData("hlg.avif", 52, 80)]
    [InlineData("hlg.png", 52, 80)]
    [InlineData("hlg-limited.png", 52, 80)]
    public void HdrMidTonesAndHighlightsMapToSdr(string file, int lo, int hi)
    {
        using var decoder = PictureDecoder.Open(Sample(file));
        var f = decoder.Read();
        Assert.Equal(file.EndsWith(".png") ? 16 : 10, f.Info.Depth);
        Assert.True(f.Info.Hdr);
        Assert.InRange(P(f, 18, 12), 0, 4);
        Assert.InRange(P(f, 70, 24), lo, hi);
        Assert.InRange(P(f, 120, 55), file.StartsWith("hlg") ? 125 : 167, file.StartsWith("hlg") ? 155 : 193);
        Assert.InRange(P(f, 170, 110), file.StartsWith("hlg") ? 208 : 239, 254);
        Assert.Equal(255, P(f, 120, 55, 3));
    }
}
