using Viewer.Core;
using Viewer.Imaging;
namespace Viewer.Tests;

public class PictureTests
{
    public static string Sample(string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Viewer.slnx"))) root = root.Parent;
        var path = Path.Combine(root!.FullName, "artifacts", "samples", name);
        Assert.True(File.Exists(path), "Generate local samples with tools/PrepareSamples.ps1 -Large before running these tests.");
        return path;
    }

    [Theory]
    [InlineData("corners.png", "PNG")]
    [InlineData("reference.jpg", "JPEG")]
    [InlineData("still.tif", "TIFF")]
    [InlineData("image.bmp", "BMP")]
    [InlineData("lossless.webp", "WebP")]
    [InlineData("lossy.webp", "WebP")]
    [InlineData("이름이 달라요.jpg", "WebP")]
    [InlineData("depth10.avif", "AVIF")]
    public void RealPhotographicFormatsHaveCorrectChannelsAndScale(string name, string format)
    {
        PictureDecoder? decoder = null;
        try { decoder = PictureDecoder.Open(Sample(name)); }
        catch (NotSupportedException) { }
        using var owned = decoder;
        Assert.NotNull(owned);
        var frame = owned.Read();
        Assert.Equal((format, 96, 64), (frame.Info.Format, frame.Width, frame.Height));
        Assert.Equal(96 * 64 * 4, frame.Pixels.Length);
        Assert.InRange(frame.Pixels[2], (byte)220, (byte)255);
        Assert.InRange(frame.Pixels[0], (byte)0, (byte)30);
        if (format is "WebP" or "PNG") Assert.Equal(96, frame.Pixels[^1]);
        if (format == "AVIF") Assert.Equal(10, frame.Info.Depth);
        var small = owned.Read(0, 48);
        Assert.Equal((48, 32), (small.Width, small.Height));
        Assert.Equal(96, small.Info.Width);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 3)]
    [InlineData(4, 2)]
    [InlineData(5, 0)]
    [InlineData(6, 2)]
    [InlineData(7, 3)]
    [InlineData(8, 1)]
    public void AppliesExifExactlyOnce(int orientation, int firstCorner)
    {
        using var source = PictureDecoder.Open(Sample($"ori{orientation}.jpg"));
        var image = source.Read();
        Assert.Equal(orientation > 4 ? (64, 96) : (96, 64), (image.Width, image.Height));
        using var reference = PictureDecoder.Open(Sample("reference.jpg"));
        byte[] pixels = reference.Read().Pixels;
        int offset = ((firstCorner >= 2 ? 63 * 96 : 0) + (firstCorner % 2 == 1 ? 95 : 0)) * 4;
        Assert.Equal(pixels[offset..(offset + 4)], image.Pixels[0..4]);
    }

    [Theory]
    [InlineData("loop.gif")]
    [InlineData("loop.webp")]
    [InlineData("loop.avif")]
    public void AnimationAdvancesAndCanRestart(string name)
    {
        using var source = PictureDecoder.Open(Sample(name));
        var first = source.Read();
        Assert.True(first.Info.Animated);
        Assert.Equal(5, first.Info.Count);
        Assert.InRange(first.DelayMs, 190, 210);
        Assert.False(first.Pixels.AsSpan().SequenceEqual(source.Read(1).Pixels));
        source.Read(4);
        Assert.True(first.Pixels.AsSpan().SequenceEqual(source.Read(0).Pixels));
    }

    [Fact]
    public void ApngRestoresThePreviousRegion()
    {
        using var input = PictureDecoder.Open(Sample("blend.apng"));
        Assert.Equal(3, input.Info.Count);
        Assert.Equal(2, input.Info.Plays);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, input.Read().Pixels[..4]);
        Assert.Equal(new byte[] { 128, 0, 127, 255 }, input.Read(1).Pixels[..4]);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 0, 255, 255, 0, 255, 0, 255 }, input.Read(2).Pixels[..12]);
    }

    [Fact]
    public void ApngExcludesPosterAndClearsDisposedRegion()
    {
        using var input = PictureDecoder.Open(Sample("poster.apng"));
        Assert.Equal(2, input.Info.Count);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 0, 0 }, input.Read().Pixels[..12]);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 255, 0, 255 }, input.Read(1).Pixels[..12]);
    }

    [Fact]
    public void AvifAlphaAndRotationAreDecoded()
    {
        using var alpha = PictureDecoder.Open(Sample("alpha.avif"));
        var image = alpha.Read();
        Assert.Equal(8, image.Info.Depth);
        Assert.Equal(255, image.Pixels[3]);
        Assert.Equal(96, image.Pixels[^1]);
        using var rotated = PictureDecoder.Open(Sample("rotated.avif"));
        var turn = rotated.Read();
        Assert.Equal((64, 96), (turn.Width, turn.Height));
        using var source = PictureDecoder.Open(Sample("depth10.avif"));
        Assert.Equal(source.Read().Pixels[(95 * 4)..(96 * 4)], turn.Pixels[..4]);
    }

    [Fact]
    public void IcoUsesLargestSize()
    {
        using var input = PictureDecoder.Open(Sample("sizes.ico"));
        var image = input.Read();
        Assert.Equal((64, 64, 1), (image.Width, image.Height, image.Info.Count));
        Assert.Equal(64, image.Pixels[2]);
    }

    [Fact]
    public void TiffPagesHaveIndependentDimensions()
    {
        using var input = PictureDecoder.Open(Sample("pages.tiff"));
        var first = input.Read();
        Assert.Equal((8, 4, 2), (first.Width, first.Height, first.Info.Count));
        Assert.False(first.Info.Animated);
        Assert.Equal(32, first.Pixels[0]);
        var next = input.Read(1);
        Assert.Equal((4, 8, 2), (next.Width, next.Height, next.Info.Count));
        Assert.Equal(224, next.Pixels[0]);
    }

    [Theory]
    [InlineData("broken.avif")]
    [InlineData("cap.png")]
    [InlineData("invalid.png")]
    public void RejectsInvalidInput(string name)
    {
        string path = Sample(name);
        Assert.Throws<InvalidDataException>(() => { using var source = PictureDecoder.Open(path); source.Read(); });
    }

    [Fact]
    public void ReleasesOriginalFileHandle()
    {
        using var file = PictureDecoder.Open(Sample("reference.jpg"));
        file.Read();
        using var probe = File.Open(Sample("reference.jpg"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.True(probe.CanRead);
    }
}
