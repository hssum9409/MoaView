using System.Buffers.Binary;
using Viewer.Core;

namespace Viewer.Tests;

public class MediaProbeTests
{
    [Theory]
    [InlineData("한글 테스트/01.jpg", MediaKind.Picture, "JPEG")]
    [InlineData("이름이 달라요.jpg", MediaKind.Picture, "WebP")]
    [InlineData("rotated.avif", MediaKind.Picture, "AVIF")]
    [InlineData("loop.avif", MediaKind.Picture, "AVIF")]
    [InlineData("silent.mp4", MediaKind.Video, "MP4")]
    [InlineData("sample.mov", MediaKind.Video, "MOV")]
    [InlineData("sample.mkv", MediaKind.Video, "MKV")]
    [InlineData("sample.webm", MediaKind.Video, "WebM")]
    [InlineData("motion.avi", MediaKind.Video, "AVI")]
    [InlineData("invalid.png", MediaKind.Unknown, "")]
    public async Task ChecksActualHeadersBeforeChoosingPlaybackEngine(string name, MediaKind kind, string format)
    {
        var result = await MediaProbe.ReadAsync(FileStamp.Inspect(PictureTests.Sample(name)), default);
        Assert.Equal(new MediaProbe(kind, format), result);
    }

    [Fact]
    public void ReadsOnlyBrandsInTheFileTypeBox()
    {
        var data = "\0\0\0\u0018ftypisomavifmp41mp42avif"u8.ToArray();
        Assert.Equal(MediaKind.Video, MediaProbe.Identify(data).Kind);
        "avif"u8.CopyTo(data.AsSpan(20));
        Assert.Equal("AVIF", MediaProbe.Identify(data).Format);
        "heic"u8.CopyTo(data.AsSpan(20));
        Assert.Equal("HEIC", MediaProbe.Identify(data).Format);
        BinaryPrimitives.WriteUInt32BigEndian(data, 9);
        Assert.Equal(MediaKind.Unknown, MediaProbe.Identify(data).Kind);
    }

    [Fact]
    public void RefusesTruncatedHeadersAndPlaylists()
    {
        byte[] data = "\0\0\0\u0010ftypavif\0\0\0\0"u8.ToArray();
        for (int i = 0; i < data.Length; i++) Assert.Equal(MediaKind.Unknown, MediaProbe.Identify(data.AsSpan(0, i)).Kind);
        Assert.Equal(MediaKind.Unknown, MediaProbe.Identify("#EXTM3U\nsomething.mp4"u8).Kind);
    }
}
