using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Viewer.App;
using Viewer.Core;
using Viewer.TestData;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static byte[] TestPlate(int page, bool wide = false)
    {
        int w = wide ? 1080 : 630, h = 900;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            Brush Solid(string value) => (Brush)new BrushConverter().ConvertFromString(value)!;
            void Label(string str, int x, int y, int size)
            {
                var text = new FormattedText(str, CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight,
                    new Typeface("Malgun Gothic"), size, Solid("#14322C"), 1);
                text.SetFontWeight(FontWeights.Bold);
                dc.DrawText(text, new Point(x, y));
            }
            dc.DrawRectangle(Solid("#EFE9D9"), null, new Rect(0, 0, w, h));
            Label("도시 관찰 노트     /     01", 47, 56, 19);
            Label("여백의 기록", 42, 107, 64);
            Label(page > 0 ? $"제 {page:00} 장" : "모아뷰", 47, 219, 23);
            dc.DrawEllipse(Solid("#E88657"), null, new Point(w - 154, 323), 85, 85);
            var colors = new[] { "#A8BCAB", "#49786D", "#14473F" };
            for (int i = 0; i < 3; i++)
            {
                double y = 530 + i * 134;
                double x = 140 + i * 190;
                var brush = Solid(colors[(i + page) % 3]);
                dc.DrawEllipse(brush, null, new Point(x, y), 160, 160);
                dc.DrawRectangle(brush, null, new Rect(Math.Max(0, x - 160), y, w - Math.Max(0, x - 160), h - y));
            }
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        using var stream = new MemoryStream();
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        png.Save(stream);
        return stream.ToArray();
    }

    // Generated locally for command-line launch checks. Does not require file associations or downloads.
    private static int WriteReadingSamples(string folder)
    {
        if (Directory.Exists(folder) || File.Exists(folder)) throw new IOException("Choose a new samples directory.");
        Directory.CreateDirectory(folder);
        var epub = BookSamples.Epub(TestPlate(0));
        var pdf = BookSamples.Pdf();
        File.WriteAllBytes(Path.Combine(folder, "여백의 기록.epub"), epub);
        File.WriteAllBytes(Path.Combine(folder, "스케치.pdf"), pdf);
        void Bundle(string name, params (string Name, byte[] Data)[] entries)
        {
            using var zip = ZipFile.Open(Path.Combine(folder, name), ZipArchiveMode.Create);
            foreach (var item in entries)
            {
                var entry = zip.CreateEntry(item.Name);
                entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var stream = entry.Open();
                stream.Write(item.Data);
            }
        }
        Bundle("압축 문서.zip", ("문서/스케치.pdf", pdf));
        Bundle("압축 도서.zip", ("글/여백의 기록.epub", epub));
        Bundle("모음.zip", ("문서/스케치.pdf", pdf), ("글/여백의 기록.epub", epub), ("사진/표지.png", TestPlate(0)));
        Bundle("도시 스케치.cbz", Enumerable.Range(0, 8).Select(i => ($"여백/{i:00}.png", TestPlate(i, i == 5))).ToArray());
        Console.WriteLine("PASS  Generated local reading examples");
        return 0;
    }

    private static void CheckSavedPageModes(string identity)
    {
        var pdf = new ReadingStyle { Mode = PageMode.Single };
        var epub = new ReadingStyle { Mode = PageMode.Double, PairFromFirst = true };
        var legacy = ReadingState.Load(identity, new ReadingStyle { Reverse = true, FontSize = 22 });
        legacy.Position = new(3, 7);
        legacy.Marks.Add(legacy.Position);
        Check(legacy.Save() && ReadingState.Load(identity, pdf).Style.Mode == PageMode.Single,
            "The previous default page mode migrates to single for PDF");
        var restored = ReadingState.Load(identity, epub);
        Check(restored.Style is { Mode: PageMode.Double, PairFromFirst: true, Reverse: true, FontSize: 22 } &&
            restored.Position == legacy.Position && restored.Marks.SequenceEqual(legacy.Marks),
            "EPUB adopts its spread default without resetting bookmarks, direction or type size");
        foreach (var mode in new[] { PageMode.Auto, PageMode.Single, PageMode.Double })
        {
            restored.Style = restored.Style with { Mode = mode, PairFromFirst = false };
            Check(restored.Save() && ReadingState.Load(identity, epub).Style == restored.Style,
                $"Explicit {mode} mode and grouping survive reopening");
        }
    }

    private static async Task VerifyImageSpreads(MainWindow w, string input)
    {
        CheckSavedPageModes(input);
        var directory = Directory.CreateDirectory(Path.Combine(input, "사진")).FullName;
        for (int i = 1; i <= 5; i++)
            File.WriteAllBytes(Path.Combine(directory, $"{i}.png"), TestPlate(i, i == 2));
        File.WriteAllBytes(Path.Combine(directory, "skip.mp4"), []);
        await w.OpenAsync(Path.Combine(directory, "1.png"));
        w.UpdateLayout();
        Check(w.Workspace == null && w.FileTitle.Text == "1.png" && w.ImageSpread.IsVisible,
            "Ordinary images open singly with a two-page toolbar action");
        await Capture(w, "ebooks/images-single");
        await w.Execute((string)w.ImageSpread.Tag);
        var r = (ReadingView)w.Workspace!;
        await r.Command("Instant");
        Check(r.Count == 5 && r.Spread.First == 0 && r.Spread.Last == 1 && r.Surface.Paired,
            "Two-page action pairs the first two pictures, excludes movies and keeps landscape pictures");
        double spine = r.Surface.ActualWidth / 2;
        Check(Math.Abs(r.Surface.FirstRect.Right - spine) < .1 && Math.Abs(r.Surface.SecondRect.Left - spine) < .1 &&
            r.Surface.FirstRect.Width < r.Surface.SecondRect.Width, "Mixed aspect ratios meet at a fixed spine");
        await Capture(w, "ebooks/images-pair");
        await r.Command("Next");
        Check(r.Spread.First == 2 && r.Spread.Last == 3, "First-pair order advances to 3-4");
        await r.Command("Next");
        Check(r.Index == 4 && !r.Surface.Paired && Math.Abs(r.Surface.FirstRect.Right - spine) < .1,
            "Page five occupies only the left half, with a blank partner");
        await r.Command("Width");
        Check(Math.Abs(r.Surface.FirstRect.Right - spine) < .1 && r.Surface.FirstRect.Left >= -.1, "Fit width respects the blank slot");
        await r.Command("Fit");
        r.HideTools(true);
        await Capture(w, "ebooks/images-last-left");
        await r.Command("Reverse");
        Check(Math.Abs(r.Surface.FirstRect.Left - spine) < .1 && !r.Prev.IsEnabled && r.Next.IsEnabled &&
            r.ProgressDirection.ScaleX == -1, "RTL mirrors the last page, progress and direction buttons");
        await Capture(w, "ebooks/images-last-right");
        await w.Execute("Next");
        Check(r.Spread.First == 2, "Right arrow goes back in right-to-left mode");
        await w.Execute("PageBack");
        Check(r.Spread.First == 0 && r.Surface.FirstRect.Width > r.Surface.SecondRect.Width,
            "RTL puts image 1 on the right without changing logical Page Up");
        await w.Execute("Previous");
        Check(r.Spread.First == 2 && r.Spread.Last == 3, "Left arrow advances in right-to-left mode");
        await r.Command("CoverAlone");
        Check(r.Index == 2 && r.Spread.First == 1 && r.Spread.Last == 2, "Grouping change keeps the selected picture");
        await r.Command("PageNext");
        Check(r.Spread.First == 3 && r.Spread.Last == 4, "Separate cover advances to 4-5");
        await r.Command("First");
        Check(!r.Surface.Paired && Math.Abs(r.Surface.FirstRect.Right - spine) < .1, "RTL cover sits on the left");
        await w.Execute("Settings");
        await Capture(w, "ebooks/images-options");
        Check(r.Preferences.IsVisible && r.Options.Children.Count >= 6, "Reading settings include both pairing and direction");
        await w.Execute("Escape");
        await r.Command("PageNext");
        Check(r.Spread.First == 1 && r.Spread.Last == 2, "Separate cover advances to 2-3");
        await w.Execute("ExitWorkspace");
        Check(w.Workspace == null && w.FileTitle.Text == "2.png", "Closing image spreads returns to the current photo");
        await w.Execute("Comics");
        r = (ReadingView)w.Workspace!;
        Check(r.Spread.First == 1 && r.Spread.Last == 2 && r.Surface.FirstRect.Width < r.Surface.SecondRect.Width,
            "Grouping and RTL preference survive reopening the same album");
        await r.Command("Pair");
        Check(!r.Surface.Paired && Math.Abs(r.Surface.FirstRect.Left + r.Surface.FirstRect.Right - 2 * spine) < .1,
            "Switching to a single picture restores centered placement");
        await w.Execute("ExitWorkspace");
        await w.Execute("Comics");
        Check(w.Workspace is ReadingView { Surface.Paired: true }, "The explicit two-page action re-enters paired mode");
        await w.Execute("ExitWorkspace");
        foreach (var file in Directory.EnumerateFiles(directory)) File.Delete(file);
        Directory.Delete(directory);

        await w.OpenAsync(Path.Combine(Samples, "pages.tiff"));
        Check(w.ImagePageSpread.IsVisible && w.PageNumber.Text == "1 / 2", "Multipage TIFF defaults to one image");
        await w.Execute((string)w.ImagePageSpread.Tag);
        r = (ReadingView)w.Workspace!;
        Check(r.Count == 2 && r.Surface.Paired && r.Surface.FirstRect.Width > r.Surface.SecondRect.Width,
            "TIFF shows two distinct internal pages instead of neighboring files");
        await r.Command("Last");
        await w.Execute("ExitWorkspace");
        Check(w.PageNumber.Text == "2 / 2", "Leaving the TIFF spread restores the selected frame");
    }

    private static async Task VerifyEbooks(MainWindow w)
    {
        string input = Path.Combine(Reports, "ebooks", "fixtures-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(input);
        string Save(string name, byte[] bytes)
        {
            string path = Path.Combine(input, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }
        string WriteZip(string name, params (string Name, byte[] Bytes)[] files)
        {
            using var data = new MemoryStream();
            using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
                foreach (var file in files) { using var stream = zip.CreateEntry(file.Name).Open(); stream.Write(file.Bytes); }
            return Save(name, data.ToArray());
        }
        Task Snap(string name) => Capture(w, "ebooks/" + name);
        w.Width = 960;
        w.Height = 650;
        w.UpdateLayout();
        var cover = TestPlate(0);
        var epub = BookSamples.Epub(cover);
        var pdf = BookSamples.Pdf();
        string novel = Save("여백의 기록.epub", epub);
        string manual = Save("스케치.pdf", pdf);
        string zipped = WriteZip("여백.zip", ("안쪽/한글.epub", BookSamples.Epub(cover, true)));
        string shelf = WriteZip("여행 자료.zip", ("전자책/여백.epub", epub), ("전자책/스케치.pdf", pdf),
            ("사진/표지.png", cover), ("../보이면 안 되는 문서.pdf", pdf), ("숨김.txt", [1]));
        string comics = WriteZip("도시 스케치.cbz", Enumerable.Range(0, 8).Select(i => ($"여백/{i:00}.png", TestPlate(i, i == 5))).ToArray());
        byte[] clip = File.ReadAllBytes(Path.Combine(Samples, "한글 테스트", "04.mp4"));
        byte[] captions = Encoding.UTF8.GetBytes("1\r\n00:00:00,000 --> 00:00:02,000\r\n바람이 불어요\r\n\r\n2\r\n00:00:02,000 --> 00:00:04,950\r\n도착했습니다!");
        string playlist = WriteZip("산책.zip", ("영상/01 마을.mp4", clip), ("영상/01 마을.srt", captions),
            ("영상/02 공원.mp4", clip), ("다른 폴더/02 공원.srt", captions));
        string alternates = WriteZip("자막 선택.zip", ("01 산책.mp4", clip), ("01 산책.srt", captions),
            ("01 산책.vtt", "WEBVTT\n\n00:00:00.000 --> 00:00:05.000\n선택한 자막입니다."u8.ToArray()),
            ("02 오류.mp4", [0, 1, 2]), ("03 산책.mp4", clip));
        string damaged = WriteZip("낙장.cbz", ("01.png", cover), ("02.png", TestPlate(1)),
            ("03.png", [1, 2, 3]), ("04.png", TestPlate(3)));
        try
        {
            await w.OpenAsync(novel);
            var reader = (ReadingView)w.Workspace!;
            Check(reader.Rendered && reader.Count >= 4 && reader.Index == 0 && !reader.Surface.Paired,
                $"EPUB opens at the cover of a {reader.Count}-page book");
            Check(Math.Abs(reader.Surface.FirstRect.Left - reader.Surface.ActualWidth / 2) < 0.1,
                "EPUB starts in two-page mode with a reserved left slot for the cover");
            Check(reader.ScrollMode.Visibility == Visibility.Collapsed, "EPUB has no PDF scroll mode");
            Check(reader.Author.Text == "모아뷰" && reader.BookTitle.Text == "여백의 기록", "EPUB metadata");
            await Snap("01-cover");
            Press(w, Key.Right);
            await Until(() => reader.Index == 1 && reader.Surface.Paired, "Two-page spread");
            await Snap("02-turn");
            await Task.Delay(370);
            reader.HideTools(true);
            await Snap("03-spread");
            Check(!reader.Surface.Turning && reader.Spread.Last == 2 && reader.Surface.FirstRect.Right <= reader.Surface.SecondRect.Left + .01,
                "First two pages meet at the spine after the turn");
            await reader.Command("Next");
            await Snap("03b-page-turn");
            var text = EpubBook.Load(new(FileStamp.Inspect(novel)));
            int linked = Enumerable.Range(0, text.Blocks.Count).First(i => text.Blocks[i].Spans.Any(s => s.Link?.EndsWith("#detail") == true));
            var span = text.Blocks[linked].Spans.First(s => s.Link?.EndsWith("#detail") == true);
            await reader.Go(reader.PageOf(new(linked, span.Start)));
            Check(reader.Surface.Links.Any(l => l.Block == text.Targets[span.Link!] && l.Bounds.Width > 0),
                "The document's relative chapter link has a clickable hit target");
            await reader.Go(1);
            await reader.Command("Contents");
            Check(reader.Items.Items.Count == 4 && reader.Aside.IsVisible, "Navigable TOC with cover");
            await Snap("04-toc");
            await w.Execute("Escape");
            Check(w.Workspace == reader && !reader.Aside.IsVisible, "Esc dismisses the reader panel first");
            await reader.Command("Search");
            reader.SearchBox.Text = "창틀";
            Check(reader.Items.Items.Count >= 1, "Korean search results");
            await Snap("05-find");
            reader.Items.SelectedIndex = reader.Items.Items.Count - 1;
            reader.Items.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), Environment.TickCount, Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Until(() => !reader.Aside.IsVisible && reader.Index > 1, "Search jump to chapter two");
            await Snap("05b-hit");
            await reader.Command("Return");
            Check(reader.Index == 1, "Return from a body text search");
            await reader.Go(Math.Min(reader.Count - 1, 3), remember: true);
            var at = reader.CursorPoint;
            await reader.Command("Bookmark");
            Check(reader.BookmarkCount == 1, "Add a bookmark");
            await reader.Command("Style");
            await reader.Command("Ivory");
            await reader.Command("Serif");
            await reader.Command("Publisher");
            await reader.Command("Larger");
            Check(reader.PageOf(at) == reader.Index && reader.CursorPoint == at, "Font and paper changes preserve the logical anchor");
            await Snap("06-settings");
            await reader.Command("Black");
            await reader.Command("Single");
            await w.Execute("Escape");
            reader.HideTools(true);
            await Snap("07-night");
            Check(!reader.Surface.Paired && reader.CursorPoint == at, "Single page and night paper");
            await w.Execute("Escape");
            await w.OpenAsync(novel);
            reader = (ReadingView)w.Workspace!;
            Check(reader.CursorPoint == at && reader.BookmarkCount == 1 && reader.Index == reader.PageOf(at),
                "Position, style and bookmarks survive reopening");
            await reader.Command("Return");
            await reader.Command("Marks");
            Check(reader.Items.Items.Count == 1, "Bookmark index");
            await w.OpenAsync(zipped);
            reader = (ReadingView)w.Workspace!;
            await reader.Command("Contents");
            Check(reader.Rendered && reader.Index == 0 && reader.Items.Items.Count == 4 && reader.BookmarkCount == 0,
                "EPUB 2 NCX in ZIP opens directly with separate history");
            await w.Execute("Escape");
            await reader.Command("Instant");
            await reader.Command("Next");
            await reader.Command("Next");
            Check(reader.Index == 3 && !reader.Surface.Turning, "Rapid instant turns advance whole spreads");
            var target = reader.StartOf(1);
            Task larger = reader.Command("Larger");
            Task go = reader.Go(1, -1);
            await Task.WhenAll(larger, go);
            Check(reader.CursorPoint == target && reader.Index == reader.PageOf(target),
                "A page turn during a typography change retains its text anchor");
            w.Width = 690;
            await Task.Delay(350);
            Check(reader.Surface.Paired && reader.CursorPoint == target, "Default EPUB spread survives a narrow window");
            await reader.Command("AutoPages");
            await Until(() => !reader.Surface.Paired, "Reflow as a single page");
            Check(reader.CursorPoint == target && reader.Index == reader.PageOf(target),
                "Narrow window keeps the target passage");
            w.Width = 960;
            await Until(() => reader.Surface.Paired, "Restore automatic spread");
            Check(reader.CursorPoint == target && reader.Index == reader.PageOf(target),
                "Restoring a wide window restores two pages at the same passage");
            w.ReadModifiers = () => ModifierKeys.Control;
            Press(w, Key.G);
            w.ReadModifiers = () => ModifierKeys.None;
            Check(reader.Jump.IsVisible, "Ctrl+G opens the page number field");
            reader.Jump.Text = "1";
            reader.Jump.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), Environment.TickCount, Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Until(() => !reader.Jump.IsVisible && reader.Index == 0 && !reader.Surface.Paired, "Jump to the cover");
            Press(w, Key.Back);
            await Until(() => reader.CursorPoint == target && reader.Surface.Paired, "Backspace restores prior text");
            Check(reader.Index == reader.PageOf(target), "Return after direct page number input");
            var clipboard = new DataObject();
            clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { manual });
            w.ReadPasteData = () => clipboard;
            await w.Execute("Paste");
            reader = (ReadingView)w.Workspace!;
            Check(reader.Rendered && reader.Count == 6, "Pasting a local PDF replaces the open book through the worker");
            await reader.Command("Next");
            await Task.Delay(450);
            Check(reader.Index == 1 && !reader.Surface.Paired &&
                Math.Abs(reader.Surface.FirstRect.Left + reader.Surface.FirstRect.Right - reader.Surface.ActualWidth) < .1,
                "A new PDF starts centered in single-page mode even in a wide window");
            await Snap("08a-pdf-single");
            await reader.Command("Double");
            await reader.Command("SeparateWide");
            reader.ShowTools();
            await Snap("08-pdf");
            Check(reader.Surface.Paired && reader.Strip.Children.Count == 6, "PDF spread and bounded previews");
            await reader.Command("Last");
            await reader.Command("Larger");
            Check(reader.Index == 5 && !reader.Surface.Paired && reader.Surface.Zoom > 1, "PDF landscape is single and zoomable");
            reader.Surface.Pan(new Vector(100000, 100000));
            Check(reader.Surface.Pannable && reader.Surface.Offset.Length is > 1 and < 500, "PDF drag stays within the zoomed page");
            await reader.Command("Fit");
            Check(reader.Surface.Offset == default && !reader.Surface.Pannable, "Reset zoom resets PDF drag offset");
            await reader.Command("Return");
            Check(reader.Index == 1, "Return to the previous spread after a jump");
            await w.OpenAsync(shelf);
            var items = (ArchiveBrowser)w.Workspace!;
            Check(items.MatchCount == 3, "Mixed ZIP lists only safe supported items");
            await Snap("09-archive");
            await items.Command("Size");
            long[] sizes = items.Rows.Items.OfType<ArchiveBrowser.Entry>().Select(i => i.Member.Length).ToArray();
            Check(sizes.SequenceEqual(sizes.Order()), "Archive sort by size");
            await items.Command("Size");
            Check(items.Rows.Items.OfType<ArchiveBrowser.Entry>().Select(i => i.Member.Length).SequenceEqual(sizes.Reverse()),
                "Second size click reverses archive order");
            await items.Command("Name");
            items.Search.Text = "없음";
            Check(items.MatchCount == 0 && items.Empty.IsVisible && !items.Open.IsEnabled && !items.Save.IsEnabled,
                "No stale open or save action when search finds nothing");
            items.Search.Clear();
            items.Rows.SelectedIndex = 2;
            var selected = items.Rows.SelectedItem;
            await items.Command("Tiles");
            Check(items.Tiles.SelectedItem == selected, "Grid keeps the selected media item");
            await Snap("10-tiles");
            await items.Command("List");
            Check(items.Rows.SelectedItem == selected, "Returning to list keeps selection");
            items.Search.Text = "스케치";
            Check(items.MatchCount == 1, "Filter ZIP by Korean filename");
            await items.Command("OpenMember");
            Check(w.Workspace is ReadingView { Count: 6, Rendered: true, Surface.Paired: false }, "Open selected nested PDF");
            reader = (ReadingView)w.Workspace!;
            await reader.Command("CoverAlone");
            await reader.Command("Instant");
            await reader.Command("Last");
            Check(reader.Index == 5 && !reader.Surface.Paired &&
                Math.Abs(reader.Surface.FirstRect.Right - reader.Surface.ActualWidth / 2) < .1,
                "Even a landscape final PDF leaf keeps the left slot in fixed pairs");
            await reader.Command("Reverse");
            Check(Math.Abs(reader.Surface.FirstRect.Left - reader.Surface.ActualWidth / 2) < .1,
                "Reading right to left moves the final PDF leaf to the right slot");
            await reader.Command("PairFirst");
            Check(reader.Index == 5 && reader.Spread.First == 4 && reader.Surface.Paired, "PDF regroup keeps selected page");
            await reader.Command("ToggleScroll");
            Check(reader.Continuous && reader.PdfFlow.HasImage(5) && reader.Index == 5,
                "Continuous scroll reads a PDF inside a ZIP");
            await reader.Command("ToggleScroll");
            Check(reader.Surface.Paired && reader.Spread.First == 4, "Restore the nested PDF spread");
            await w.Execute("Escape");
            Check(w.Workspace == items && items.Search.Text == "스케치", "Return to filtered ZIP list");
            items.Search.Text = ".epub";
            await items.Command("OpenMember");
            Check(w.Workspace is ReadingView { Rendered: true, Index: 0 }, "Open nested EPUB beside PDF");
            await w.OpenItemsAsync([manual, novel]);
            Check(w.Workspace is ArchiveBrowser { MatchCount: 2 }, "Select multiple standalone books");
            await VerifyImageSpreads(w, input);
            await w.OpenAsync(comics);
            var album = (BookView)w.Workspace!;
            await album.Command("Spread");
            reader = (ReadingView)w.Workspace!;
            Check(reader.Count == 8 && reader.Index == 0 && !reader.Surface.Paired, "CBZ cover is single");
            Check(reader.ScrollMode.Visibility == Visibility.Collapsed, "Comic spread has no PDF scroll mode");
            await reader.Command("SeparateWide");
            await reader.Command("Next");
            await Task.Delay(490);
            reader.ShowTools();
            await Snap("11-comic");
            Check(reader.Spread.HasSecond && reader.Spread.First == 1, "CBZ pairs pages after cover");
            await reader.Command("Next");
            await reader.Command("Next");
            await Until(() => !reader.Surface.Turning, "Turn completes");
            Check(reader.Index == 5 && !reader.Surface.Paired, "CBZ panorama gets its own spread");
            await reader.Command("Next");
            Check(reader.Index == 6 && reader.Spread.Last == 7, "Pairing resumes after panorama");
            await reader.Command("Instant");
            reader.ShowTools();
            await reader.Go(1);
            var pending = reader.Go(3);
            await reader.Go(6);
            await pending;
            await reader.Command("Reverse");
            reader.ShowTools();
            var buttons = reader.Strip.Children.OfType<Button>().ToArray();
            await Until(() => buttons.Length == 8 && buttons.All(b => b.Content is Image { Source: BitmapSource }),
                "Reversed comic thumbnails load");
            Check(buttons.Select(b => (int)b.Tag).SequenceEqual(Enumerable.Range(0, 8).Reverse()) &&
                buttons.All(b => ((Image)b.Content).Source is BitmapSource image &&
                    (image.PixelWidth > image.PixelHeight) == ((int)b.Tag == 5)),
                "Rapid turns followed by a direction change retain the panorama in the right slot");
            await reader.Command("Next");
            Check(reader.Index == 5 && reader.Surface.FirstRect.Width > reader.Surface.FirstRect.Height, "Right-to-left reading");
            var modified = File.GetLastWriteTimeUtc(comics);
            try
            {
                File.SetLastWriteTimeUtc(comics, modified.AddMinutes(-1));
                await reader.Go(5);
                Check(reader.Surface.FirstRect.Width < reader.Surface.FirstRect.Height,
                    "A modified CBZ cannot display a stale cached panorama");
            }
            finally { File.SetLastWriteTimeUtc(comics, modified); }
            await reader.Go(5);
            Check(reader.Surface.FirstRect.Width > reader.Surface.FirstRect.Height, "Restoring the CBZ restores the panorama");
            await w.Execute("Escape");
            Check(w.Workspace == album && album.Index == 5 &&
                album.Photo.Source is BitmapSource { PixelWidth: 1080, PixelHeight: 900 },
                "Exit comic at the matching photo");
            await album.Command("Spread");
            reader = (ReadingView)w.Workspace!;
            reader.HideTools(true);
            await reader.Go(1);
            await w.Execute("Escape");
            await Task.Delay(220);
            Check(w.Workspace == album && album.Index == 1 &&
                album.Photo.Source is BitmapSource { PixelWidth: 630, PixelHeight: 900 },
                "Closing a second spread cancels its previews without closing the album decoder");
            await album.Command("Continuous");
            await Until(() => album.LoadedImages > 0, "Classic strip survives comic mode");
            await w.OpenAsync(damaged);
            await ((BookView)w.Workspace!).Command("Spread");
            reader = (ReadingView)w.Workspace!;
            await reader.Command("Next");
            Check(reader.Index == 1 && reader.Surface.Paired && !reader.Status.IsVisible,
                "One damaged leaf does not hide a readable neighbor");
            await reader.Command("Instant");
            await Snap("11b-damaged");
            await reader.Command("Next");
            Check(reader.Index == 3 && !reader.Surface.Paired && !reader.Status.IsVisible,
                "A damaged page does not block navigation");
            await w.OpenAsync(playlist);
            items = (ArchiveBrowser)w.Workspace!;
            Check(items.MatchCount == 4, "Archive shows video and subtitle names");
            await Snap("12-movies");
            items.Search.Text = "마을.mp4";
            await items.Command("OpenMember");
            var player = (ArchivePlayer)w.Workspace!;
            await Until(() => player.Video.HasVideoOutput, "Archived movie starts", 16000);
            string? staged = player.StagedPath;
            await Until(() => player.Caption.Text == "바람이 불어요", "Sidecar SRT starts with video");
            await player.Command("Play");
            await Until(() => player.Video.Session?.Paused == true, "Pause compressed movie");
            player.Seek.Value = 3200;
            await Until(() => player.Caption.Text == "도착했습니다!", "SRT after seeking");
            Check(player.CC.IsEnabled && File.Exists(staged) && player.SubtitleBox.IsVisible &&
                player.Transport.IsVisible && player.Layer.ActualWidth > 300, "Korean caption and active controls on the playback layer");
            string framePath = Path.Combine(input, "frame.png");
            await player.Video.SaveFrameAsync(framePath);
            using (var file = File.OpenRead(framePath))
            {
                var frame = new PngBitmapDecoder(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                Check(frame.PixelWidth >= 96 && frame.PixelHeight >= 54, "Native frame captured separately from WPF overlay");
                var still = new Image { Source = frame, Width = frame.PixelWidth, Height = frame.PixelHeight };
                still.Measure(new Size(still.Width, still.Height));
                still.Arrange(new Rect(0, 0, still.Width, still.Height));
                await CaptureElement(still, "ebooks/13-frame");
            }
            await CaptureElement(player.Layer, "ebooks/13-controls");
            if (PlaybackComponents.PublicBuild && PlaybackComponents.Windows) await Snap("13-video");
            w.ReadModifiers = () => ModifierKeys.Control;
            Press(w, Key.L);
            w.ReadModifiers = () => ModifierKeys.None;
            Check(!player.SubtitleBox.IsVisible, "Ctrl+L turns CC off");
            await player.Command("Subtitles");
            await player.Command("Rate");
            Check(player.Speed.Content.ToString() == "1.25×", "Speed control");
            await player.Command("Next");
            await Until(() => player.Video.HasVideoOutput, "Next movie in archive", 16000);
            Check(!File.Exists(staged) && !player.CC.IsEnabled, "Previous scratch file removed, no cross-folder sidecar");
            await Until(() => !player.Transport.IsVisible, "Archive transport auto-hides", 8500);
            await player.Command("Play");
            Check(player.Transport.IsVisible && player.Heading.IsVisible, "Pause reveals the hidden controls");
            staged = player.StagedPath;
            await w.Execute("Escape");
            Check(w.Workspace == items && !File.Exists(staged), "Leaving playback removes the staged track");
            await items.Command("OpenMember");
            player = (ArchivePlayer)w.Workspace!;
            staged = player.StagedPath;
            var replacing = w.OpenAsync(manual);
            if (w.Workspace == player) await w.Execute("Escape");
            await replacing;
            Check(!File.Exists(staged) && w.Workspace is ReadingView { Rendered: true },
                "Esc during video disposal does not reattach a stale browser");
            await w.OpenAsync(alternates);
            items = (ArchiveBrowser)w.Workspace!;
            items.Search.Text = ".vtt";
            Check(items.Note.Text.Contains("산책.vtt"), "Choosing VTT overrides the neighboring SRT");
            await items.Command("OpenMember");
            player = (ArchivePlayer)w.Workspace!;
            await Until(() => player.Caption.Text == "선택한 자막입니다.", "The selected VTT is displayed", 14000);
            await player.Command("Next");
            await Until(() => player.Message.Text.Contains("재생할 수 없습니다") && player.Message.IsVisible,
                "Corrupt movie surfaces a recoverable error", 17000);
            Check(player.Next.IsEnabled && player.Transport.IsVisible, "Archive controls remain usable after playback failure");
            await player.Command("Next");
            await Until(() => player.Video.HasVideoOutput, "Recovery on next valid file", 16000);
            Check(player.Index == 2 && !player.CC.IsEnabled, "Alternate subtitle does not leak into the next movie");
            await w.Execute("Escape");
            bool autoPlay = w.AutoPlay.IsChecked == true;
            try
            {
                SetCheckBox(w.AutoPlay, false);
                await items.Command("OpenMember");
                player = (ArchivePlayer)w.Workspace!;
                await Until(() => player.Video.Session?.Paused == true, "Archived movie starts paused", 15000);
                Check(!player.Video.Session!.WantsPlayback, "Archive respects disabled autoplay");
                await player.Command("Play");
                await Until(() => player.Video.Session?.WantsPlayback == true && player.Video.DisplayTime > 0, "Play after opening paused", 15000);
                await w.Execute("Escape");
            }
            finally { SetCheckBox(w.AutoPlay, autoPlay); }
            await w.OpenAsync(Save("오류.epub", [1,2,3]));
            Check(w.Workspace is ReadingView { Rendered: false, Status.IsVisible: true }, "Damaged EPUB stays closable");
            await w.OpenAsync(Save("오류.pdf", [0,0,0]));
            Check(w.Workspace is ReadingView { Rendered: false, Status.IsVisible: true }, "Damaged PDF stays closable");
            await w.OpenAsync(novel);
            w.Width = 650; w.Height = 465;
            await Task.Delay(500);
            await Snap("14-small");
            Check(w.Workspace is ReadingView { Rendered: true } small && small.Bar.ActualWidth < w.ActualWidth && small.CursorPoint == at,
                "Small viewport and restored reading anchor");
            var fast = w.OpenAsync(manual);
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
            await fast;
            Check(w.Workspace == null && w.Picture.Source != null, "Replacing an in-flight reader never remounts it");
            Check(!Directory.EnumerateDirectories(input).Any(), "No archive paths materialized on disk");
            await CheckReflow(text);
            await w.OpenAsync(novel);
            await CheckReaderShutdown(w);
        }
        finally
        {
            if (w.IsVisible) await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
            Directory.Delete(input, true);
        }
    }

    private static async Task CheckReaderShutdown(MainWindow w)
    {
        if (w.Workspace is not ReadingView { Rendered: true }) throw new Exception("Expected an open book.");
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        w.Closed += (_, _) => closed.TrySetResult();
        // Keep render work pending without a wall-clock race or an endless queue.
        int frames = 32;
        void RequestFrame()
        {
            if (!closed.Task.IsCompleted && --frames > 0)
                _ = w.Dispatcher.InvokeAsync(RequestFrame, DispatcherPriority.Render);
        }
        RequestFrame();
        w.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(frames > 0, "Reader closes while render work is still queued");
    }

    private static async Task CheckReflow(EpubBook book)
    {
        static string Pixels(PaperPage page)
        {
            var size = new Size(page.Art.Width, page.Art.Height);
            var image = new Image { Source = page.Art };
            image.Measure(size);
            image.Arrange(new Rect(size));
            return RasterHash(image);
        }

        var style = new ReadingStyle();
        var size = new Size(480, 610);
        var images = new Dictionary<int, ImageSource>();
        using var painter = new EpubLayout.Painter();
        EpubLayout? previous = null;
        PaperPage? original = null;
        string? signature = null;
        async Task Compare(ReadingStyle options, Size area, string? query)
        {
            var colors = new ReadingColors(options.Paper, true);
            var reused = previous?.Fits(area, options) == true ? previous :
                await Task.Run(() => new EpubLayout(book, area, options, colors, default, previous));
            var fresh = await Task.Run(() => new EpubLayout(book, area, options, colors, default));
            if (reused.Count != fresh.Count) throw new Exception("Page count changed.");
            for (int page = 0; page < fresh.Count; page++)
            {
                using var clean = new EpubLayout.Painter();
                var reference = clean.Draw(fresh, page, images, query, colors);
                var actual = painter.Draw(reused, page, images, query, colors);
                if (fresh.Start(page) != reused.Start(page) || !actual.Links.SequenceEqual(reference.Links) ||
                    Pixels(actual) != Pixels(reference)) throw new Exception($"Different EPUB page {page} with {options}");
                if (original == null && actual.Links.Length > 0)
                {
                    original = actual;
                    signature = Pixels(actual);
                }
            }
            previous = reused;
        }

        await Compare(style, size, null);
        await Compare(style with { Paper = Paper.Black }, size, "창틀");
        await Compare(style with { Spacing = 130, Paper = Paper.Ivory }, size, "골목");
        await Compare(style with { Spacing = 220 }, new Size(480, 360), null);
        await Compare(style with { Justify = false, Margin = 2 }, new Size(412, 530), null);
        await Compare(style with { Font = ReadingFont.Serif, FontSize = 21 }, size, null);
        Check(original != null && Pixels(original) == signature,
            "Reused lines match fresh pagination, pixels and links, leaving the original drawing unchanged");

        var palette = new ReadingColors(style.Paper, true);
        var preview = new EpubLayout.Preview(palette, 3);
        using var canceled = new CancellationTokenSource();
        var abandoned = preview.Through(1, default, canceled.Token).AsTask();
        canceled.Cancel();
        try { await abandoned; throw new Exception("Abandoned turn was not canceled."); }
        catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
        var first = preview.Through(0, default, default);
        var full = await Task.Run(() =>
        {
            try { return new EpubLayout(book, size, style, palette, default, preview: preview); }
            finally { preview.Complete(); }
        });
        var prefix = await first;
        Check(prefix != null && prefix.Start(0) == full.Start(0), "Canceling a turn keeps the first page available");
        int middle = full.Count / 2;
        var resumed = await preview.Through(0, full.Start(middle), default);
        Check(resumed != null && resumed.PageOf(full.Start(middle)) == middle,
            "The saved passage is resolved from completed page boundaries");
        Check(await preview.Through(full.Count, default, default) == null &&
              await preview.Through(0, full.Start(full.Count - 1), default) == null,
            "A pending last spread and a final-page anchor defer to the complete book");
    }
}
