using Viewer.Core;

namespace Viewer.Tests;

public class RawTests
{
    [Fact]
    public void CameraFilesArePartOfThePhotoCatalog()
    {
        string[] suffixes = "3fr 3pr ari arq arw bay bmq cam cap cine cr2 cr3 craw crw cs1 dc2 dcr dcs dng drf eip erf fff gpr ia iiq k25 kc2 kdc lfp lfr lri mdc mef mfw mos mrw nef nrw obm orf ori pef ptx pxn qtk raf raw rdc rw1 rw2 rwl rwz sr2 srf srw sti x3f".Split(' ');
        Assert.Equal(suffixes, MediaLibrary.RawPictures.Split(';').Select(x => x[2..]));
        string[] files = suffixes.Select(x => "카메라." + x.ToUpperInvariant()).ToArray();
        Assert.Equal(files.Length, MediaLibrary.Sort([.. files, "사진.xmp", "사진.dop", "사진.cos"]).Length);
        Assert.All(files, name => Assert.Equal(MediaKind.Picture, MediaLibrary.Classify(name)));
        Assert.All(suffixes, ext => Assert.Contains("*." + ext, MediaLibrary.Filter));
    }

    [Fact]
    public void Cr3IsNeverRoutedToTheMovieEngine()
    {
        var box = "\0\0\0\u0018ftypcrx \0\0\0\u0001crx isom"u8;
        Assert.Equal(MediaKind.Picture, MediaProbe.Identify(box).Kind);
        Assert.Equal(MediaKind.Video, MediaProbe.Identify("\0\0\0\u0018ftypisom\0\0\0\0mp42mp41"u8).Kind);
    }

    [Fact]
    public void FujiRawHasItsOwnSignature()
    {
        Assert.Equal(MediaKind.Picture, MediaProbe.Identify("FUJIFILMCCD-RAW "u8).Kind);
    }
}
