using Viewer.Core;

namespace Viewer.Tests;

public sealed class CollectionTests
{
    private static readonly FolderCatalog Catalog = new(
        [@"C:\one\A.JPG", @"C:\one\B.png", @"C:\one\movie.mp4", @"C:\two\A.jpg", @"C:\three\A.jpg"],
        [new(@"C:\one", @"C:\one", 0, 3), new(@"C:\two", @"C:\two", 3, 1), new(@"C:\three", @"C:\three", 4, 1)], []);

    [Fact]
    public void FilterReindexesSectionsWithoutConfusingIdenticalNames()
    {
        var marks = new Dictionary<string, FileMark>(StringComparer.OrdinalIgnoreCase)
        {
            [@"c:\one\a.jpg"] = new(5, true),
            [@"C:\one\B.png"] = new(5, true),
            [@"C:\two\A.jpg"] = new(3, true),
            [@"C:\three\A.jpg"] = new(4, true, true)
        };
        var filter = new LibraryFilter(MediaKind.Picture, 4, true, false, ".jpg, *.WEBP");
        var filtered = filter.Apply(Catalog, marks);
        Assert.Equal([Catalog.Files[0], Catalog.Files[4]], filtered.Files);
        Assert.Equal(0, filtered.SectionAt(0));
        Assert.Equal(1, filtered.SectionAt(1));
        Assert.Equal(-1, filtered.SectionAt(2));
        Assert.Equal(Catalog.Sections[2] with { Start = 1 }, filtered.Sections[1]);
        Assert.Single((filter with { Held = true }).Apply(Catalog, marks).Files);
        Assert.Equal(5, Catalog.Files.Length);
    }

    [Fact]
    public void MissingFileUsesNearbySlotWithinItsOwnDirectory()
    {
        var list = new SavedList("여행", [@"C:\one", @"C:\two"], true, MediaSort.Newest,
            new(@"C:\one\removed.jpg", 12, 34), 1, 0);
        Assert.Equal(1, list.Locate(Catalog));
        Assert.Equal(2, (list with { Offset = 42 }).Locate(Catalog));
        Assert.Equal(-1, list.Locate(FolderCatalog.Empty));
    }

    [Fact]
    public void RestoreRequiresSamePathSizeAndTimestampAndNeverSeeksAPhoto()
    {
        var movie = new FileStamp(@"C:\one\film.mp4", 111, 222);
        var list = new SavedList("영상", [@"C:\one"], false, MediaSort.Name, movie, 3, 30000);
        Assert.Equal(30000, list.ResumeAt(movie));
        Assert.Equal(0, list.ResumeAt(movie with { Size = movie.Size + 1 }));
        Assert.Equal(0, list.ResumeAt(movie with { WriteTime = movie.WriteTime + 1 }));
        Assert.Equal(0, list.ResumeAt(movie with { Path = @"C:\two\film.mp4" }));
        var photo = movie with { Path = @"C:\one\A.jpg" };
        Assert.Equal(0, (list with { Last = photo }).ResumeAt(photo));
    }

    [Fact]
    public void RelinkingPreservesNestedPathsButDoesNotMatchPrefixOfNeighbor()
    {
        var list = new SavedList("test", [@"C:\a1", @"C:\a12"], true, MediaSort.Name,
            new(@"C:\a12\sub\clip.mp4", 1, 1), 0, 2000);
        Assert.Equal(list.Last, list.Relink(0, @"D:\other").Last);
        var moved = list.Relink(1, @"D:\other");
        Assert.Equal(@"D:\other\sub\clip.mp4", moved.Last.Path);
        Assert.Equal(@"C:\a12", list.Roots[1]);
        Assert.Equal(2000, moved.ResumeAt(moved.Last));
    }

    [Fact]
    public void SameOutputBaseNameIsRenumberedDeterministically()
    {
        var plan = CopyPlan.Create([@"C:\a\name.heic", @"C:\b\NAME.avif", @"C:\b\name (2).png", @"C:\c\name.webp"],
            CopyFormat.Jpeg, 2048, 92, "사본", "");
        Assert.Equal(["name.jpg", "NAME (2).jpg", "name (2) (2).jpg", "name (3).jpg"], plan.Items.Select(i => i.Output));
        Assert.Equal(3, plan.Items.Count(i => i.Renumbered));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("C:\\사진")]
    [InlineData("NUL")]
    [InlineData("COM1.jpg")]
    [InlineData("con.txt")]
    [InlineData(@"zzz\outside")]
    [InlineData("name:stream")]
    [InlineData("trailing.")]
    [InlineData("space ")]
    public void RejectUnsafeOrInvalidExportName(string name) =>
        Assert.Throws<InvalidDataException>(() => CopyPlan.ValidateName(name));

    [Fact]
    public void PanAndZoomFollowRelativeImagePositionAcrossDifferentResolutions()
    {
        var a = new Viewport();
        var b = new Viewport();
        a.Resize(1200, 900, 400, 300, 1);
        b.Resize(3200, 2400, 800, 600, 1.5);
        a.Zoom(3, 0, 0);
        a.Pan(100, -40);
        b.Synchronize(a);
        Assert.Equal(200, b.X, 6);
        Assert.Equal(-80, b.Y, 6);
        Assert.Equal(.75, b.LogicalScale, 6);
        a.Fit(SizingMode.Fit);
        b.Synchronize(a);
        Assert.Equal(SizingMode.Fit, b.Mode);
        Assert.Equal(0, b.X);
        Assert.Equal(0, b.Y);
    }
}
