using System.Buffers.Binary;
using System.IO.Compression;
using Viewer.Core;

namespace Viewer.Tests;

public sealed class PhotoArchiveTests : IDisposable
{
    private readonly string _path = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N") + ".zip");

    private FileStamp Write(params string[] paths)
    {
        using (var zip = ZipFile.Open(_path, ZipArchiveMode.Create))
        {
            foreach (string name in paths)
                zip.CreateEntryFromFile(PictureTests.Sample("corners.png"), name);
        }
        return FileStamp.Inspect(_path);
    }

    [Fact]
    public async Task OnlySafeImageMembersAreExposedAndWorkerChecksTheirIdentity()
    {
        var stamp = Write("2장/10.png", "10장/1.png", "2장/2.png", "2장/2.png", @"..\escape.png",
            "C:/abs.png", "/root.png", "movie.mp4", "__MACOSX/nouse.png");
        var pages = PhotoArchive.List(stamp);
        Assert.Equal([2, 3, 0, 1], pages.Select(p => p.Ordinal));
        Assert.Throws<InvalidDataException>(() => PhotoArchive.ReadPhoto(stamp, 4));
        Assert.Throws<InvalidDataException>(() => PhotoArchive.ReadPhoto(stamp, 20));
        Assert.Throws<IOException>(() => PhotoArchive.List(stamp with { WriteTime = stamp.WriteTime + 1 }));
        using var reader = new DecoderClient();
        var picture = await reader.ReadAsync(stamp, 0, 0, archiveIndex: 2);
        Assert.Equal("PNG", picture.Info.Format);
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(stamp, 0, 0, archiveIndex: 7));
        Assert.Equal(picture.Pixels, (await reader.ReadAsync(stamp, 0, 0, archiveIndex: 3)).Pixels);
    }

    [Fact]
    public void OversizedDirectoryCountIsRejectedBeforeEnumeratingMembers()
    {
        Write("photo.png");
        var data = File.ReadAllBytes(_path);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(data.Length - 14), PhotoArchive.MaxEntries + 1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(data.Length - 12), PhotoArchive.MaxEntries + 1);
        File.WriteAllBytes(_path, data);
        Assert.Throws<InvalidDataException>(() => PhotoArchive.List(FileStamp.Inspect(_path)));
    }

    [Fact]
    public void LargeClaimedUncompressedSizeIsRejectedWithoutAllocation()
    {
        Write("file.png");
        var data = File.ReadAllBytes(_path);
        int directoryOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(data.Length - 6));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(directoryOffset + 24), PhotoArchive.MaxPicture + 1);
        File.WriteAllBytes(_path, data);
        var stamp = FileStamp.Inspect(_path);
        Assert.Throws<InvalidDataException>(() => PhotoArchive.List(stamp));
        Assert.Throws<InvalidDataException>(() => PhotoArchive.ReadPhoto(stamp, 0));
    }

    [Fact]
    public void NoImagesAndCancellationHaveDistinctOutcomes()
    {
        var stamp = Write("page.txt", "clip.mp4");
        Assert.Throws<InvalidDataException>(() => PhotoArchive.List(stamp));
        Assert.Throws<OperationCanceledException>(() => PhotoArchive.List(stamp, new CancellationToken(true)));
    }

    [Fact]
    public void FolderAndNumberOrderingMatchesTheComponentComparer()
    {
        string[] names = ["2/2.png", "02/2.png", "2/02.png", "2/2.png", "a/01.PNG", "A/01.png", "2/A/1.png",
            "2/A/2.png", "2/a/1.png", "2/10.png", "2/1/0.png", "a.PNG", "2/🐈/00.png", @"한글10\02.png",
            "한글2/17.png", "A/00000000000000000000000001.png", "a/b/c/1.png", "a/b/1.png", "a/a.png"];
        var stamp = Write(names);
        var expected = names.Select((name, index) => (parts: name.Replace('\\', '/').Split('/'), index)).ToArray();
        Array.Sort(expected, (x, y) =>
        {
            for (int i = 0; i < Math.Min(x.parts.Length, y.parts.Length); i++)
            {
                if ((i == x.parts.Length - 1) != (i == y.parts.Length - 1))
                    return x.parts.Length.CompareTo(y.parts.Length);
                int cmp = MediaLibrary.Names.Compare(x.parts[i], y.parts[i]);
                if (cmp != 0) return cmp;
            }
            return x.index.CompareTo(y.index);
        });
        Assert.Equal(expected.Select(t => t.index), PhotoArchive.List(stamp).Select(p => p.Ordinal));
    }

    [Fact]
    public void CompanionsKeepTheFirstMatchWithinTheExactFolderAndIgnoreAnAbsentPreference()
    {
        var items = PhotoArchive.Inspect(Write("a/X.Y.vtt", "A/x.y.SRT", "A/x.y.SRT", "A/X.Y.avi", "a/x.y.mp4",
            "b/X.Y.srt", "b/x.y.mp3", "a/z.srt", "a/XX.Y.mp4"));
        var srt = items.Items.Single(m => m.Ordinal == 1);
        var vtt = items.Items.Single(m => m.Ordinal == 0);
        var first = items.Tracks.First(m => m.Kind == ArchiveKind.Video && m.Name.Contains("x.y.", StringComparison.OrdinalIgnoreCase)
            && m.Ordinal != 8);
        Assert.Equal(first, items.VideoFor(srt));
        Assert.Equal(first, items.VideoFor(vtt));
        Assert.Equal(srt, items.SubtitleFor(first));
        Assert.Equal(srt, items.SubtitleFor(first, vtt with { Ordinal = 100 }));
        Assert.Equal(vtt, items.SubtitleFor(first, vtt));
        Assert.Null(items.VideoFor(items.Items.Single(m => m.Ordinal == 5)));
        Assert.Null(items.VideoFor(first));
        Assert.Null(items.SubtitleFor(items.Tracks.Single(m => m.Ordinal == 8)));
    }

    [Fact]
    public void ReusedDirectoryReleasesTheFileAndDetectsAReplacementWithTheSameStamp()
    {
        var stamp = Write("a.png", "b.png");
        using var reader = new ArchivePageReader();
        foreach (int i in new[] { 0, 1, 0 })
        {
            var expected = PhotoArchive.ReadPhoto(stamp, i, out string name);
            Assert.Equal(expected, reader.ReadPhoto(stamp, i, out var actual));
            Assert.Equal(name, actual);
            using var exclusive = File.Open(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        var data = File.ReadAllBytes(_path);
        int offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(data.Length - 6));
        "a.txt"u8.CopyTo(data.AsSpan(offset + 46));
        File.WriteAllBytes(_path, data);
        File.SetLastWriteTimeUtc(_path, new DateTime(stamp.WriteTime, DateTimeKind.Utc));
        Assert.Equal(stamp, FileStamp.Inspect(_path));
        Assert.Throws<InvalidDataException>(() => reader.ReadPhoto(stamp, 0, out _));
        Assert.Throws<IOException>(() => reader.ReadPhoto(stamp with { Size = 3 }, 1, out _));
        reader.Reset();
        Assert.Equal(PhotoArchive.ReadPhoto(stamp, 1), reader.ReadPhoto(stamp, 1, out _));
    }

    [Fact]
    public void RevisitedPageStillValidatesItsLocalHeader()
    {
        var stamp = Write("test.png");
        using var reader = new ArchivePageReader();
        _ = reader.ReadPhoto(stamp, 0, out _);
        using (var stream = File.OpenWrite(_path)) stream.WriteByte(0);
        File.SetLastWriteTimeUtc(_path, new DateTime(stamp.WriteTime, DateTimeKind.Utc));
        Assert.Throws<InvalidDataException>(() => PhotoArchive.ReadPhoto(stamp, 0));
        Assert.Throws<InvalidDataException>(() => reader.ReadPhoto(stamp, 0, out _));
    }

    [Fact]
    public void RevisitedPageUsesTheCurrentPayloadOffset()
    {
        using (var archive = ZipFile.Open(_path, ZipArchiveMode.Create))
        using (var data = archive.CreateEntry("test.png", CompressionLevel.NoCompression).Open())
            data.Write("some sample bytes"u8);
        var stamp = FileStamp.Inspect(_path);
        using var reader = new ArchivePageReader();
        _ = reader.ReadPhoto(stamp, 0, out _);
        using (var stream = File.OpenWrite(_path))
        {
            stream.Position = 26;
            stream.WriteByte(7);
        }
        File.SetLastWriteTimeUtc(_path, new DateTime(stamp.WriteTime, DateTimeKind.Utc));
        Assert.Equal(PhotoArchive.ReadPhoto(stamp, 0), reader.ReadPhoto(stamp, 0, out _));
    }

    [Fact]
    public void CommentedArchivesAndLargeDirectoriesHaveTheSameBoundsAndData()
    {
        using (var zip = ZipFile.Open(_path, ZipArchiveMode.Create))
        {
            zip.Comment = new string('x', 65535);
            for (int i = 0; i < 34; i++)
                zip.CreateEntry($"notes/{i}.txt").Comment = new string('y', 63000);
            zip.CreateEntryFromFile(PictureTests.Sample("corners.png"), "picture.png");
        }
        var stamp = FileStamp.Inspect(_path);
        Assert.Equal(34, Assert.Single(PhotoArchive.List(stamp)).Ordinal);
        using var reader = new ArchivePageReader();
        Assert.Equal(PhotoArchive.ReadPhoto(stamp, 34), reader.ReadPhoto(stamp, 34, out var name));
        Assert.Equal("picture.png", name);
        Assert.Throws<InvalidDataException>(() => reader.ReadPhoto(stamp, 0, out _));
    }

    [Fact]
    public void NameValidationExcludesEmptyComponentsAndMetadataDirectories()
    {
        var stamp = Write("/root.png", "a//b.png", "a/./b.png", "a/../b.png", "a/__MACOSX/b.png",
            "a/line\nbreak.png", "a/b.png/", "a/b.png", "a/.config/file.png");
        Assert.Equal([7, 8], PhotoArchive.List(stamp).Select(p => p.Ordinal));
    }

    public void Dispose() => File.Delete(_path);
}
