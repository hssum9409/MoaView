using Viewer.Core;

namespace Viewer.Tests;

public sealed class FolderOrderTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("MoaView-test-");
    private string Dir(string name) => Directory.CreateDirectory(Path.Combine(root.FullName, name)).FullName;
    private string Photo(string folder, string name, int bytes, int day)
    {
        var path = Path.Combine(Dir(folder), name);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTimeUtc(path, new DateTime(2025, 3, day, 8, 0, 0, DateTimeKind.Utc));
        return path;
    }

    [Theory]
    [InlineData(MediaSort.Name, "1.jpg,2.mp4,10.png")]
    [InlineData(MediaSort.NameDescending, "10.png,2.mp4,1.jpg")]
    [InlineData(MediaSort.Newest, "2.mp4,10.png,1.jpg")]
    [InlineData(MediaSort.Oldest, "1.jpg,2.mp4,10.png")]
    [InlineData(MediaSort.Biggest, "10.png,1.jpg,2.mp4")]
    [InlineData(MediaSort.Smallest, "2.mp4,1.jpg,10.png")]
    public void OrdersMetadataWithinEachRootWithNaturalTies(MediaSort sort, string expected)
    {
        foreach (string f in new[] { "a2", "a1" })
        {
            Photo(f, "10.png", 55, 10);
            Photo(f, "1.jpg", 33, 4);
            Photo(f, "2.mp4", 12, 10);
            Photo(f, "0.url", 1, 15);
        }
        var roots = new[] { Dir("a2"), Dir("a1") };
        var catalog = FolderCatalog.Read(roots, false, sort, default);
        Assert.Equal(roots.SelectMany(dir => expected.Split(',').Select(x => Path.Combine(dir, x))), catalog.Files);
        Assert.Equal(2, catalog.Sections.Length);
        Assert.Equal(3, catalog.Sections[1].Start);
        Assert.Equal(3, catalog.Sections[1].Count);
    }

    [Fact]
    public void RecursiveWalkIsParentFirstNaturalAndDoesNotRepeatOverlaps()
    {
        var ten = Photo("a10", "1.jpg", 12, 3);
        var two = Photo("a2", "2.jpg", 15, 2);
        var nested = Photo(Path.Combine("a2", "inside"), "1.heic", 7, 6);
        var first = Photo(".", "99.png", 1, 9);
        var hidden = new FileInfo(Photo("a10", "0.jpg", 4, 4));
        hidden.Attributes |= FileAttributes.Hidden;
        var ordered = FolderCatalog.Normalize([Dir("a10"), Dir("a2"), Dir("a2") + Path.DirectorySeparatorChar, Dir("a2").ToUpperInvariant()]);
        Assert.Equal([Dir("a2"), Dir("a10")], ordered);
        Assert.Equal([first], FolderCatalog.Read([root.FullName], false, MediaSort.Name, default).Files);
        var all = FolderCatalog.Read([root.FullName, Dir("a2")], true, MediaSort.NameDescending, default);
        Assert.Equal([first, two, nested, ten], all.Files);
        Assert.Equal([0, 1, 2, 3], all.Sections.Select(s => s.Start));
        Assert.Empty(all.Unreadable);
    }

    [Fact]
    public void EmptyParentOffersRecursionAndFolderPositionsAreBounded()
    {
        var parent = Dir("parent");
        var nested = Path.Combine("parent", "nested");
        Photo(nested, "2.jpg", 8, 1);
        Photo(nested, "5.jpg", 4, 2);
        Photo(Path.Combine("parent", "other"), "1.jpg", 10, 3);
        var top = FolderCatalog.Read([parent], false, MediaSort.Name, default);
        Assert.True(top.CanSearchChildren);
        Assert.Equal(-1, top.SectionAt(0));
        var all = FolderCatalog.Read([parent], true, MediaSort.Name, default);
        Assert.False(all.CanSearchChildren);
        Assert.Equal([-1, 0, 0, 1, -1], Enumerable.Range(-1, 5).Select(all.SectionAt));
        Assert.False(FolderCatalog.Read([Dir("empty")], false, MediaSort.Name, default).CanSearchChildren);
    }

    [Fact]
    public void MissingFoldersAndCancellationDoNotHideOtherRoots()
    {
        var photo = Photo("a2", "2.jpg", 11, 4);
        string[] roots = [Path.Combine(root.FullName, "gone"), Dir("empty"), Dir("a2")];
        var catalog = FolderCatalog.Read(roots, true, MediaSort.Name, default);
        Assert.Equal([photo], catalog.Files);
        Assert.Contains(roots[0], catalog.Unreadable);
        Assert.Throws<OperationCanceledException>(() => FolderCatalog.Read(roots, true, MediaSort.Name, new(true)));
    }

    [Fact]
    public void SharedDigitPrefixesAndDeferredZeroTiesKeepNaturalOrder()
    {
        string[] natural = [
            "여행 0-2.jpg", "여행 00-2.jpg", "여행 00-10.jpg", "여행 001-1.jpg",
            "여행 1-2.jpg", "여행 1-02.jpg", "여행 01-2.jpg", "여행 1-10.jpg",
            "여행 1x.jpg", "여행 9-1.jpg", "여행 10-1.jpg", "여행 11-1.jpg", "여행 99-1.jpg",
            "여행 100-1.jpg", "여행 109-1.jpg", "여행 110-1.jpg", "여행 100000000000000000000000-1.jpg"
        ];
        foreach (var name in natural.Reverse()) Photo("album", name, 8, 1);
        var album = Dir("album");
        foreach (var sort in Enum.GetValues<MediaSort>())
        {
            var ordered = sort == MediaSort.NameDescending ? natural.Reverse() : natural;
            var catalog = FolderCatalog.Read([album], false, sort, default);
            Assert.Equal(ordered.Select(name => Path.Combine(album, name)), catalog.Files);
        }
        // The final ordinal tie breaker for two roots still uses the whole path.
        Assert.True(MediaLibrary.Names.Compare(@"C:\z\A", @"C:\a\a") > 0);
    }

    [Fact]
    public void EnumeratingSpansRecognizesEveryRegisteredExtensionAndSkipsSidecars()
    {
        var expected = (MediaLibrary.AllPictures + ";" + MediaLibrary.Videos).Split(';')
            .Select((pattern, i) => Photo("all", $"사진 {i}" + pattern[1..].ToUpperInvariant(), 4, 1)).ToArray();
        Photo("all", "사진.jpg.xmp", 1, 1);
        Photo("all", "사진", 1, 1);
        File.SetAttributes(Photo("all", "system.jpg", 1, 1), FileAttributes.System);
        var catalog = FolderCatalog.Read([Dir("all")], false, MediaSort.Name, default);
        Assert.Equal(expected, catalog.Files);
        Dir(Path.Combine("unused", "empty"));
        Assert.False(FolderCatalog.Read([Dir("unused")], true, MediaSort.Name, default).CanSearchChildren);
    }

    public void Dispose() => root.Delete(true);
}
