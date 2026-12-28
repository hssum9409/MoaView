using System.IO.Compression;
using Viewer.Core;
using Viewer.TestData;

namespace Viewer.Tests;

public sealed class EbookTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("MoaView-books-").FullName;

    private FileStamp Save(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        return FileStamp.Inspect(path);
    }

    private static byte[] Zip(params (string Name, byte[] Contents)[] files)
    {
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
            foreach (var (name, contents) in files)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(contents);
            }
        return data.ToArray();
    }

    [Fact]
    public void BooksKeepTheirOwnNavigationAndSafeArchiveIdentity()
    {
        var file = Save("한글.cbz", Zip(("표지.jpg", [1]), ("책/10.pdf", [2]), ("책/2.EPUB", [3]),
            ("../hidden.pdf", [4]), ("__MACOSX/a.epub", [5]), ("file:///C:/a.pdf", [6]), ("a.zip", [7])));
        var contents = PhotoArchive.Inspect(file);
        Assert.Equal([2, 1], contents.Books.Select(p => p.Ordinal));
        Assert.Equal(["표지.jpg"], PhotoArchive.List(file).Select(p => p.Name));
        Assert.False(MediaLibrary.IsCandidate("책.PDF", false));
        Assert.True(MediaLibrary.IsEbook("책.EPUB"));
        Assert.False(MediaLibrary.IsEbook("책.epub.exe"));
        Assert.Throws<InvalidDataException>(() => PhotoArchive.ReadPhoto(file, 1));
        Assert.Throws<InvalidDataException>(() => new BookSource(file, 3).ReadEmbedded(".pdf"));
        Assert.Throws<InvalidDataException>(() => new BookSource(file, 2).ReadEmbedded(".pdf"));
        Assert.Throws<IOException>(() => PhotoArchive.Inspect(file with { Size = 0 }));
        Assert.Throws<OperationCanceledException>(() => PhotoArchive.Inspect(file, new CancellationToken(true)));
    }

    [Theory]
    [InlineData(1, 0, 0, 0, 0)]
    [InlineData(2, 0, 0, 0, 1)]
    [InlineData(6, 0, 0, 0, 1)]
    [InlineData(6, 1, 1, 0, 3)]
    [InlineData(6, 2, 1, 0, 3)]
    [InlineData(6, 3, 3, 1, 5)]
    [InlineData(6, 5, 5, 3, 5)]
    [InlineData(7, 6, 5, 3, 5)]
    public void CoverIsAloneAndSpreadsNeverLoseTheFinalLeaf(int count, int selected, int left, int previous, int next)
    {
        var spread = new BookSpread(count, selected, true);
        Assert.Equal(left, spread.First);
        Assert.Equal(previous, spread.Previous);
        Assert.Equal(next, spread.Next);
        Assert.Equal(left > 0 && left + 1 < count, spread.HasSecond);
        var single = new BookSpread(count, selected, false);
        Assert.Equal(selected, single.First);
        Assert.False(single.HasSecond);
        Assert.Equal(Math.Min(count - 1, selected + 1), single.Next);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DirectSpreadLookupMatchesSequentialPairingForEveryPanoramaPattern(bool coverAlone)
    {
        for (int count = 1; count <= 10; count++)
            for (int mask = 0; mask < (1 << count); mask++)
            {
                var wide = Enumerable.Range(0, count).Reverse().Where(p => (mask & (1 << p)) != 0).ToHashSet();
                wide.UnionWith([-10, count + 3]);
                int previous = 0;
                for (int first = 0; first < count;)
                {
                    bool pair = (!coverAlone || first > 0) && first + 1 < count && !wide.Contains(first) && !wide.Contains(first + 1);
                    int next = first + (pair ? 2 : 1);
                    var expected = (first, previous, next < count ? next : first, pair);
                    for (int page = first == 0 ? -1 : first; page < next || page == count; page++)
                    {
                        var actual = new BookSpread(count, page, true, wide, coverAlone);
                        Assert.Equal(expected, (actual.First, actual.Previous, actual.Next, actual.HasSecond));
                        if (mask == 0) Assert.Equal(new BookSpread(count, page, true, coverAlone: coverAlone), actual);
                    }
                    previous = first;
                    first = next;
                }
            }
    }

    [Theory]
    [InlineData(1, true, "1")]
    [InlineData(1, false, "1")]
    [InlineData(2, true, "1/2")]
    [InlineData(2, false, "1-2")]
    [InlineData(5, true, "1/2-3/4-5")]
    [InlineData(5, false, "1-2/3-4/5")]
    [InlineData(6, true, "1/2-3/4-5/6")]
    [InlineData(6, false, "1-2/3-4/5-6")]
    public void FixedSpreadsReserveTheOppositeSlotAtEitherEnd(int count, bool coverAlone, string sequence)
    {
        var pages = new List<string>();
        int previous = 0;
        for (int page = 0; page < count;)
        {
            var spread = new BookSpread(count, page, true, coverAlone: coverAlone);
            Assert.Equal(page, spread.First);
            Assert.Equal(previous, spread.Previous);
            pages.Add(spread.HasSecond ? $"{page + 1}-{spread.Last + 1}" : $"{page + 1}");
            var side = spread.HasSecond ? PageSlot.Full : coverAlone && page == 0 ? PageSlot.Right : PageSlot.Left;
            Assert.Equal(side, spread.SingleSlot(false));
            Assert.Equal(side switch { PageSlot.Left => PageSlot.Right, PageSlot.Right => PageSlot.Left, _ => PageSlot.Full },
                spread.SingleSlot(true));
            Assert.Equal(PageSlot.Full, new BookSpread(count, page, false).SingleSlot(true));
            if (spread.Next == page) break;
            previous = page;
            page = spread.Next;
        }
        Assert.Equal(sequence, string.Join('/', pages));
    }

    [Fact]
    public void WidePagesBreakThePairAndTheNextTwoCanPairAgain()
    {
        var wide = new HashSet<int> { 2, 5 };
        Assert.False(new BookSpread(8, 1, true, wide).HasSecond);
        Assert.Equal(3, new BookSpread(8, 2, true, wide).Next);
        Assert.Equal(3, new BookSpread(8, 4, true, wide).First);
        Assert.Equal(5, new BookSpread(8, 7, true, wide).Previous);
    }

    [Fact]
    public async Task ArchivePlaybackStagesOnlyOneTrackAndMatchesSubtitlesInTheSameDirectory()
    {
        var bytes = Enumerable.Range(0, 190000).Select(i => (byte)i).ToArray();
        var zip = Save("앨범.zip", Zip(("다른/1.srt", [1]), ("산/1.mP4", bytes), ("산/2.mp4", [42]),
            ("산/1.VTT", [2]), ("산/1.srt", "1\n00:00:00,000 --> 00:00:01,500\n정상"u8.ToArray()),
            ("../1.mp4", [0]), ("산/노래.flac", [6])));
        var members = PhotoArchive.Inspect(zip);
        Assert.Equal(3, members.Tracks.Length);
        var movie = members.Tracks.Single(i => i.Ordinal == 1);
        Assert.Equal(4, members.SubtitleFor(movie)?.Ordinal);
        Assert.Equal(3, members.SubtitleFor(movie, members.Items.Single(i => i.Ordinal == 3))?.Ordinal);
        Assert.Equal(4, members.SubtitleFor(movie, members.Items.Single(i => i.Ordinal == 0))?.Ordinal);
        Assert.Null(members.SubtitleFor(members.Tracks.Single(i => i.Ordinal == 2)));
        string temporary;
        await using (var playing = await ArchivePlayback.PrepareAsync(zip, movie, members.SubtitleFor(movie)))
        {
            temporary = playing.Filename;
            Assert.Equal(bytes, File.ReadAllBytes(temporary));
            Assert.Equal("정상", playing.Subtitles?.TextAt(1250));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(temporary)!));
            Assert.False(File.Exists(Path.Combine(_folder, "1.mp4")));
        }
        Assert.False(File.Exists(temporary));
        Assert.Single(Directory.GetFiles(_folder));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ArchivePlayback.PrepareAsync(zip, movie, null, new(true)));
        await Assert.ThrowsAsync<InvalidDataException>(() => ArchivePlayback.PrepareAsync(zip, movie with { Ordinal = 5 }, null));
        await Assert.ThrowsAsync<InvalidDataException>(() => ArchivePlayback.PrepareAsync(zip, movie with { Name = "bad.exe" }, null));
        Assert.Throws<IOException>(() => PhotoArchive.Inspect(zip with { WriteTime = zip.WriteTime + 1 }));
    }

    [Fact]
    public async Task AnOversizedSubtitleDoesNotPreventMediaPlaybackOrLeaveFiles()
    {
        var zip = Save("영화.zip", Zip(("영상.mp4", [1, 2, 3]), ("영상.srt", new byte[SubtitleTrack.MaxBytes + 1])));
        var listing = PhotoArchive.Inspect(zip);
        var video = Assert.Single(listing.Tracks);
        string folder;
        await using (var item = await ArchivePlayback.PrepareAsync(zip, video, listing.SubtitleFor(video)))
        {
            folder = Path.GetDirectoryName(item.Filename)!;
            Assert.True(item.SubtitleError);
            Assert.Null(item.Subtitles);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(item.Filename));
            Assert.Single(Directory.GetFiles(folder));
        }
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void EpubIgnoresScriptsAndExternalMediaAndRejectsEncryptedOrDeepContent()
    {
        var container = ("META-INF/container.xml", "<container><rootfile full-path='book.opf'/></container>"u8.ToArray());
        var opf = ("book.opf", "<package><manifest><item id='a' href='a.xhtml' media-type='application/xhtml+xml'/></manifest><spine><itemref idref='a'/></spine></package>"u8.ToArray());
        var chapter = ("a.xhtml", "<html><body><h1>제목</h1><p>읽을&nbsp;문장</p><script>scriptText</script><iframe src='https://example.invalid'><p>foreign</p></iframe><img src='file:///C:/missing.jpg'/><p><a href='https://example.invalid'>기록</a></p></body></html>"u8.ToArray());
        var book = EpubBook.Load(new(Save("내용.epub", Zip(container, opf, chapter))));
        Assert.Equal(["제목", "읽을\u00a0문장", "기록"], book.Blocks.Select(b => b.Text));
        Assert.All(book.Blocks, b => { Assert.Empty(b.Spans); Assert.Equal(-1, b.Image); });
        var encrypted = ("META-INF/encryption.xml", "<encryption><CipherReference URI='a.xhtml'/></encryption>"u8.ToArray());
        var exception = Assert.Throws<InvalidDataException>(() => EpubBook.Load(new(Save("보호.epub", Zip(container, opf, chapter, encrypted)))));
        Assert.Contains("DRM", exception.Message);
        var depth = string.Concat(Enumerable.Repeat("<div>", 85)) + "글" + string.Concat(Enumerable.Repeat("</div>", 85));
        var deep = ("a.xhtml", System.Text.Encoding.UTF8.GetBytes(depth));
        Assert.Throws<InvalidDataException>(() => EpubBook.Load(new(Save("깊이.epub", Zip(container, opf, deep)))));
        Assert.Empty(Directory.EnumerateDirectories(_folder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EpubUsesSpineOrderEscapedResourcesAndLocalLinksOnly(bool epub2)
    {
        byte[] cover = File.ReadAllBytes(PictureTests.Sample("corners.png"));
        byte[] epub = BookSamples.Epub(cover, epub2);
        var original = new BookSource(Save("여백.epub", epub));
        var embedded = new BookSource(Save("모음.zip", Zip(("책/첫째.epub", epub))), 0);
        using var decoder = new DecoderClient();
        var expected = await decoder.ReadAsync(Save("사진.png", cover), 0, 256);
        foreach (var source in new[] { original, embedded })
        {
            var book = EpubBook.Load(source);
            Assert.Equal("여백의 기록", book.Title);
            Assert.Equal("모아뷰", book.Author);
            Assert.Equal("Batang, serif", book.PreferredFont);
            Assert.Equal(3, book.Contents.Count);
            Assert.StartsWith("1장.", book.Contents[0].Label);
            Assert.Equal("cover", book.Blocks[0].Kind);
            Assert.Equal(2, book.Blocks.Count(b => b.Image >= 0));
            Assert.Contains(book.Blocks, b => b.Kind == "tr" && b.Cells?.Length > 1);
            Assert.True(book.Contents.Select(c => c.Block).SequenceEqual(book.Contents.Select(c => c.Block).Order()));
            var link = book.Blocks.SelectMany(b => b.Spans).First(s => s.Link?.EndsWith("#detail") == true);
            Assert.True(book.Targets[link.Link!] >= book.Contents[1].Block);
            var actual = await decoder.ReadEpubImageAsync(source, book.Blocks[0].Image, 256);
            Assert.Equal(expected.Pixels, actual.Pixels);
            await Assert.ThrowsAsync<InvalidDataException>(() => decoder.ReadEpubImageAsync(source, 1, 256));
        }
    }

    [Fact]
    public async Task ExportSelectsOnlyOneMemberAndNeverOverwritesOrChangesTheSource()
    {
        var contents = BookSamples.Pdf();
        var original = Zip(("문서/1.pdf", contents), ("문서/2.pdf", [2]), ("이름.srt", [1]));
        var file = Save("원본.zip", original);
        var book = PhotoArchive.Inspect(file).Books.First();
        string path = Path.Combine(_folder, "사본.pdf");
        await Assert.ThrowsAsync<InvalidDataException>(() => PhotoArchive.SaveCopyAsync(file, book, path + ".exe", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => PhotoArchive.SaveCopyAsync(file, book with { Ordinal = 1 }, path, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PhotoArchive.SaveCopyAsync(file, book, path, new(true)));
        Assert.Single(Directory.EnumerateFiles(_folder));
        await PhotoArchive.SaveCopyAsync(file, book, path, default);
        Assert.Equal(contents, File.ReadAllBytes(path));
        File.WriteAllBytes(path, [30]);
        await Assert.ThrowsAsync<IOException>(() => PhotoArchive.SaveCopyAsync(file, book, path, default));
        Assert.Equal(new byte[] { 30 }, File.ReadAllBytes(path));
        Assert.Equal(original, File.ReadAllBytes(file.Path));
        Assert.Equal(2, Directory.EnumerateFileSystemEntries(_folder).Count());
    }

    [Fact]
    public void BookTypefaceUsesOnlyPlainFamilyNamesAndNeverExternalSources()
    {
        byte[] Epub(string css) => Zip(
            ("META-INF/container.xml", "<container><rootfile full-path='package.opf'/></container>"u8.ToArray()),
            ("package.opf", "<package><manifest><item id='page' href='one.xhtml' media-type='application/xhtml+xml'/></manifest><spine><itemref idref='page'/></spine></package>"u8.ToArray()),
            ("one.xhtml", System.Text.Encoding.UTF8.GetBytes($"<html><head><style>{css}</style></head><body><p>문장</p></body></html>")));
        string? Font(string css) => EpubBook.Load(new(Save("표본.epub", Epub(css)))).PreferredFont;
        Assert.Equal("맑은 고딕, sans-serif", Font("body {font-family: '맑은 고딕', sans-serif;}"));
        Assert.Null(Font("body { font-family:url(https://invalid.example/test.woff); }"));
        Assert.Null(Font("body { font-family:'file:///C:/fonts/#Any'; }"));
        Assert.Null(Font("@font-face { font-family: 'Remote'; src: url(remote.woff) }"));
    }

    [Theory]
    [InlineData("../img/a%20b.png", "OEBPS/img/a b.png")]
    [InlineData("./x.xhtml#id", "OEBPS/text/x.xhtml#id")]
    [InlineData("#a", "OEBPS/text/ch.xhtml#a")]
    [InlineData("../../../file", null)]
    [InlineData("%2e%2e/%2e%2e/%2e%2e/secret", null)]
    [InlineData("file:///C:/file", null)]
    [InlineData("https://example.org/a.png", null)]
    [InlineData("//server/a", null)]
    [InlineData("data:image/png,AA", null)]
    [InlineData("javascript:abc", null)]
    public void EpubReferencesCannotEscapeTheContainer(string link, string? expected) =>
        Assert.Equal(expected, EpubBook.Resolve("OEBPS/text/ch.xhtml", link));

    [Fact]
    public void AmbiguousDamagedOrCanceledBooksFailWithoutExtraction()
    {
        string xml = "<container><rootfile full-path=\"book.opf\"/></container>";
        var container = ("META-INF/container.xml", System.Text.Encoding.UTF8.GetBytes(xml));
        var invalid = new BookSource(Save("broken.epub", Zip(container, container)));
        Assert.Throws<InvalidDataException>(() => EpubBook.Load(invalid));
        Assert.Throws<InvalidDataException>(() => EpubBook.Load(new(Save("missing.epub", Zip(container)))));
        Assert.Throws<OperationCanceledException>(() => EpubBook.Load(invalid, new CancellationToken(true)));
        Assert.Empty(Directory.GetDirectories(_folder));
    }

    [Fact]
    public async Task PdfPagesAndNestedCopiesRenderIdenticallyInTheWorker()
    {
        byte[] data = BookSamples.Pdf();
        var standalone = new BookSource(Save("독립.PDF", data));
        var nested = new BookSource(Save("자료.zip", Zip(("readme.txt", [0]), ("폴더/문서.pdf", data))), 1);
        using var reader = new DecoderClient();
        var first = await reader.ReadPdfAsync(standalone, 0, 550);
        Assert.Equal("PDF", first.Info.Format);
        Assert.Equal(6, first.Info.Count);
        Assert.False(first.Info.Animated);
        Assert.Equal(550, first.Height);
        Assert.True(first.Width < first.Height && first.Pixels.Distinct().Count() > 12);
        var last = await reader.ReadPdfAsync(standalone, 5, 550);
        Assert.Equal(550, last.Width);
        Assert.True(last.Height < last.Width);
        Assert.Equal(first.Pixels, (await reader.ReadPdfAsync(nested, 0, 550)).Pixels);
        Assert.Equal(last.Pixels, (await reader.ReadPdfAsync(nested, 5, 550)).Pixels);
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPdfAsync(nested, 6, 550));
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPdfAsync(new(Save("손상.pdf", [1, 2, 3])), 0, 320));
        Assert.Equal(1, (await reader.ReadPdfAsync(new(Save("단권.pdf", BookSamples.Pdf(1))), 0, 300)).Info.Count);
        Assert.Empty(Directory.EnumerateDirectories(_folder));
        Assert.Equal(4, Directory.GetFiles(_folder).Length);
    }

    public void Dispose() => Directory.Delete(_folder, true);
}
