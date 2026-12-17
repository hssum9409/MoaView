using Viewer.Core;

namespace Viewer.Tests;

public class NavigationTests
{
    [Fact]
    public void SortingKeepsFoldersInChosenOrderBeforeSortingEachFoldersFiles()
    {
        string[] files = [@"C:\a2\10.jpg", @"C:\a2\2.jpg", @"C:\a1\zero.txt", @"C:\a1\1.mp4", @"C:\a2\3.jpg"];
        Assert.Equal([@"C:\a2\2.jpg", @"C:\a2\3.jpg", @"C:\a2\10.jpg", @"C:\a1\1.mp4"], MediaLibrary.Sort(files));
    }

    [Fact]
    public void SortsNumbersWithoutIntegerOverflowAndSkipsUnrelatedFiles()
    {
        string[] files = ["밤 10.avif", "밤 2.webp", "밤 1.MP4", "밤 9.txt", "밤 121219000000000000000000001.jpg", "밤 99.png"];
        Assert.Equal(["밤 1.MP4", "밤 2.webp", "밤 10.avif", "밤 99.png", "밤 121219000000000000000000001.jpg"], MediaLibrary.Sort(files));
    }

    [Theory]
    [InlineData("한 글 12.AviF", MediaKind.Picture)]
    [InlineData("🍀.WebM", MediaKind.Video)]
    [InlineData("테스트.mkv", MediaKind.Video)]
    [InlineData("오류.mp4.url", MediaKind.Unknown)]
    [InlineData("a.m3u8", MediaKind.Unknown)]
    public void RoutesFiles(string path, MediaKind expected) => Assert.Equal(expected, MediaLibrary.Classify(path));

    [Theory]
    [InlineData("https://example.net/external.mp4")]
    [InlineData(@"\\server\share\video.mp4")]
    [InlineData(@"\\.\device")]
    [InlineData("file:///C:/photo.png")]
    public void AcceptsLocalFilesOnly(string input) => Assert.Null(MediaLibrary.LocalPath(input));

    [Fact]
    public void ASlowFileCannotTakeOverAfterRapidNavigation()
    {
        var selection = new Selection();
        long slow = selection.Next();
        for (int i = 0; i < 100; ++i) selection.Next();
        long latest = selection.Next();
        Assert.True(selection.Accepts(latest, 480));
        Assert.False(selection.Accepts(slow, 4000));
        Assert.True(selection.Accepts(latest, 4096));
        Assert.False(selection.Accepts(latest, 800));
        Assert.True(selection.Accepts(selection.Next(), 300));
    }
}
