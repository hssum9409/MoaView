using Viewer.Core;
using Viewer.Imaging;

namespace Viewer.Tests;

public class RawDecodeTests
{
    private static string Sample(string name) => PictureTests.Sample("../checks/raw/" + name);

    [Theory]
    [InlineData("chart.dng")]
    [InlineData("package.eip")]
    public void PreviewComesFirstAndOriginalIsReallyDeveloped(string name)
    {
        string path = Sample(name);
        using var source = PictureDecoder.Open(path);
        var small = source.Read(0, 384);
        Assert.Equal((384, 256, 3072, 2048), (small.Width, small.Height, small.Info.Width, small.Info.Height));
        Assert.Equal(RawRendering.Embedded, small.Info.Raw);
        Assert.Contains("MoaView", small.Info.Camera);
        AssertRed(small, 32, 32);
        var full = source.Read();
        Assert.Equal((3072, 2048), (full.Width, full.Height));
        Assert.Equal(RawRendering.Developed, full.Info.Raw);
        Assert.Equal("sRGB", full.Info.Color);
        AssertRed(full, 256, 256);
        // Fine two-pixel bars must be resolved in the original sensor output.
        int y = 1920, min = 255, max = 0;
        for (int x = 2688; x < 2944; x++)
        {
            int green = full.Pixels[(full.Width * y + x) * 4 + 1];
            min = Math.Min(min, green);
            max = Math.Max(max, green);
        }
        Assert.True(max - min > 60, $"Fine detail range {max - min}");
    }

    private static void AssertRed(Frame frame, int x, int y)
    {
        int index = (frame.Width * y + x) * 4;
        var pixels = frame.Pixels;
        Assert.True(pixels[index + 2] > 160 && pixels[index] < 130 && pixels[index + 1] < 130);
        Assert.Equal(255, pixels[index + 3]);
    }

    [Theory]
    [InlineData("rotated.dng", RawRendering.Embedded, 1024, 1536)]
    [InlineData("portrait.dng", RawRendering.Developed, 512, 768)]
    public void PortraitOrientationIsIdenticalBeforeAndAfterZoom(string file, RawRendering initial, int w, int h)
    {
        using var source = PictureDecoder.Open(Sample(file));
        var small = source.Read(0, 384);
        Assert.Equal((256, 384, initial), (small.Width, small.Height, small.Info.Raw));
        Assert.Equal((w, h), (small.Info.Width, small.Info.Height));
        AssertRed(small, 224, 32);
        var full = source.Read();
        Assert.Equal((w, h, RawRendering.Developed), (full.Width, full.Height, full.Info.Raw));
        AssertRed(full, w - w / 8, h / 12);
    }

    [Fact]
    public void EmbeddedJpegAloneNeverClaimsSensorResolution()
    {
        using var source = PictureDecoder.Open(Sample("only-preview.nef"));
        var fit = source.Read(0, 192);
        Assert.Equal((192, 128, 1536, 1024), (fit.Width, fit.Height, fit.Info.Width, fit.Info.Height));
        Assert.Equal(RawRendering.PreviewOnly, fit.Info.Raw);
        var large = source.Read();
        Assert.Equal((1536, 1024, RawRendering.PreviewOnly), (large.Width, large.Height, large.Info.Raw));
        AssertRed(large, 128, 128);
    }

    [Fact]
    public void DngInsideZipIsReadDirectlyAndEipIsOneCatalogItem()
    {
        var zip = FileStamp.Inspect(Sample("photos.zip"));
        Assert.Equal(["01.dng", "02.dng"], PhotoArchive.List(zip).Select(entry => entry.Name));
        using var source = PictureDecoder.OpenArchivePicture(zip, 0);
        GC.Collect();
        Assert.Equal(RawRendering.Embedded, source.Read(0, 320).Info.Raw);
        Assert.False(PhotoArchive.IsArchive(Sample("package.eip")));
        Assert.True(MediaLibrary.IsRaw(Sample("package.eip")));
    }

    [Fact]
    public void AClosedRawMappingCannotBeReadAgain()
    {
        var decoder = PictureDecoder.Open(Sample("chart.dng"));
        decoder.Dispose();
        decoder.Dispose();
        Assert.Throws<ObjectDisposedException>(() => decoder.Read());
    }

    [Fact]
    public void DamagedCr3ReportsAnError()
    {
        using var file = PictureDecoder.Open(Sample("damaged.cr3"));
        Assert.Throws<InvalidDataException>(() => file.Read());
    }

    [Theory]
    [InlineData("bad.lri", "LELR")]
    [InlineData("bad.ari", "ARRI\u0012\u0034\u0056\u0078")]
    [InlineData("bad.cam", "\a MM")]
    public void TruncatedSpecialCameraContainersFailCleanly(string file, string header)
    {
        string dir = Directory.CreateTempSubdirectory("MoaRaw-").FullName;
        string input = Path.Combine(dir, file);
        try
        {
            File.WriteAllBytes(input, [.. System.Text.Encoding.ASCII.GetBytes(header), .. new byte[256]]);
            Assert.Throws<InvalidDataException>(() =>
            {
                using var source = PictureDecoder.Open(input);
                source.Read();
            });
        }
        finally { File.Delete(input); Directory.Delete(dir); }
    }
}
