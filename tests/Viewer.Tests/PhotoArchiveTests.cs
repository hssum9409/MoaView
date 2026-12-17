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

    public void Dispose() => File.Delete(_path);
}
