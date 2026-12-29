using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

internal partial class ReadingView : UserControl, IWorkspace
{
    private readonly DecoderClient _decoder;
    private readonly bool _ownsDecoder;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(135) };
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(2.1) };
    private readonly DispatcherTimer _hint = new() { Interval = TimeSpan.FromMilliseconds(950) };
    private readonly ImageCache<(int Index, int Edge), BitmapSource> _cache = new(112L << 20);
    private readonly HashSet<int> _wide = [];
    private readonly BookSource? _source;
    private readonly ArchivePicture[]? _pictures;
    private readonly string _name;
    private readonly bool _text;
    private EpubBook? _epub;
    private EpubLayout? _layout, _alternate;
    private EpubLayout.Preview? _preview;
    private CancellationTokenSource? _previewTurn;
    private int? _requestedPage;
    private EpubLayout.Painter? _painter;
    private ReadingState _state = new();
    private ReadingColors _colors = new(Paper.Auto, true);
    private ReadingStyle OptionsNow => _state.Style;
    private ReadingPoint? _return;
    private BookSpread _spread;
    private CancellationTokenSource _load = new();
    private Task? _reflow;
    private int? _initial;
    private int _edge;
    private bool _started, _closed, _two, _thumbnails;
    private string? _query;
    private double _zoom = 1;
    internal int Count { get; private set; }
    internal int Index { get; private set; }
    internal BookSpread Spread => _spread;
    internal string? CurrentPicture => _source == null && _pictures != null ? _pictures[Index].Name : null;
    internal bool ImagePages { get; }
    private bool IsPdf => !_text && _pictures == null && !ImagePages;
    internal ReadingPoint CursorPoint => _state.Position;
    internal int BookmarkCount => _state.Marks.Count;
    internal bool Rendered { get; private set; }

    internal ReadingView(BookSource source, string name) : this(source, name, null) { }

    internal ReadingView(FileStamp image, int count, int first) : this(new BookSource(image), image.Path, null)
    {
        ImagePages = true;
        Count = count;
        _initial = first;
    }

    internal ReadingView(ArchivePicture[] pages, FileStamp? archive, int first, DecoderClient? decoder) :
        this(archive is { } file ? new BookSource(file) : null,
             Path.GetFileName(archive?.Path ?? Path.GetDirectoryName(pages[0].Name)) ?? "만화책", pages, decoder)
    {
        _initial = first;
    }

    private ReadingView(BookSource? source, string name, ArchivePicture[]? pages, DecoderClient? decoder = null)
    {
        // A suspended BookView stays on the reader stack until its child exits.
        // It owns the worker across the switch in both directions.
        _decoder = decoder ?? new();
        _ownsDecoder = decoder == null;
        _source = source;
        _pictures = pages;
        _name = Path.GetFileName(name);
        _text = pages == null && name.EndsWith(".epub", StringComparison.OrdinalIgnoreCase);
        InitializeComponent();
        _thumbnails = !_text;
        _hide.Tick += (_, _) => HideTools();
        _hint.Tick += (_, _) => { Hint.Visibility = Visibility.Collapsed; _hint.Stop(); };
        PdfFlow.Changed += PdfScrolled;
        _resize.Tick += async (_, _) =>
        {
            _resize.Stop();
            if (_closed || !_started) return;
            if (!Continuous) await Reflow();
            else if (_thumbnails && Chrome.IsVisible) await DrawStrip(_load.Token);
        };
        Progress.SizeChanged += (_, _) => PositionBar();
        BookTitle.Text = _name;
        ApplyInk();
        Chrome.Visibility = Visibility.Collapsed;
    }

    private void ApplyInk()
    {
        _colors = new(OptionsNow.Paper, _text);
        Resources["Paper"] = _colors.Page;
        Resources["Ink"] = _colors.Ink;
        Resources["AccentInk"] = _colors.Accent;
        Resources["MutedInk"] = _colors.Muted;
        Resources["Rule"] = _colors.Line;
        Resources["Hover"] = _colors.Hover;
        Resources["Card"] = _colors.Panel;
        SearchTab.Visibility = FindButton.Visibility = Visible(_text);
        Scale.Visibility = Film.Visibility = Visible(!_text);
        if (!_text)
        {
            Minus.Content = "−";
            Plus.Content = "+";
            StyleButton.Content = "•••";
            ContentsTab.Content = "쪽 목록";
        }
    }

    internal async Task Start()
    {
        var token = _lifetime.Token;
        try
        {
            if (_text)
            {
                _epub = await Task.Run(() => EpubBook.Load(_source!.Value, token), token);
                if (_epub.Title.Length > 0) BookTitle.Text = _epub.Title;
                Author.Text = _epub.Author;
            }
            else if (_pictures != null) Count = _pictures.Length;
            else if (!ImagePages)
            {
                int edge = Edge();
                var first = await MainWindow.ReadFrame(_decoder, _source!.Value.File, 0, edge, token, false, _source.Value.Entry, pdf: true);
                Count = first.Info.Count;
                PdfFlow.Initialize(Count, first.Bitmap.Height / first.Bitmap.Width);
                Remember(0, edge, first.Bitmap);
            }
            token.ThrowIfCancellationRequested();
            string identity = _source is { } source
                ? $"{source.File.Path.ToUpperInvariant()}|{source.File.Size}|{source.File.WriteTime}|{source.Entry}"
                : _pictures![0].Name + "|" + _pictures.Length + "|" + _pictures[^1].Name;
            _state = ReadingState.Load(identity, new ReadingStyle
            {
                Mode = _text || _initial != null ? PageMode.Double : PageMode.Single,
                PairFromFirst = _text ? _epub!.Blocks[0].Kind != "cover" : _source == null || ImagePages,
                Reverse = _epub?.RightToLeft ?? false
            });
            // Ordinary photos and archives open in the single-image viewer.
            // Entering through the two-page action is an explicit layout request.
            if (_initial is int initial)
            {
                _state.Position = new(initial);
                _state.Style = OptionsNow with { Mode = PageMode.Double };
            }
            Author.Visibility = Visible(Author.Text.Length > 0);
            ApplyInk();
            _started = true;
            await Reflow();
            if (!_closed && Rendered) ShowTools();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Failure(ex); }
    }

    private int Edge()
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double longest = Math.Max(ActualWidth, ActualHeight) * dpi * _zoom;
        return Math.Clamp((int)Math.Ceiling(longest / 192) * 192, 768, 4096);
    }

    private void Resized(object sender, SizeChangedEventArgs e)
    {
        if (!_started || _closed) return;
        _resize.Stop();
        _resize.Start();
    }

    private CancellationToken Begin()
    {
        if (_preview != null) EndPreview();
        _load.Cancel();
        _load.Dispose();
        _load = new();
        return _load.Token;
    }

    private Task Reflow() => _reflow = ReflowCore();

    private async Task ReflowCore()
    {
        if (_closed || !_started) return;
        var token = Begin();
        try
        {
            _two = !Continuous && (OptionsNow.Mode == PageMode.Double || OptionsNow.Mode == PageMode.Auto &&
                ActualWidth >= (_text ? 800 : 730) && ActualWidth >= ActualHeight * 1.10);
            if (!Continuous && _pdfActive)
            {
                _pdfActive = false;
                PdfScroller.Visibility = Visibility.Collapsed;
                PdfFlow.ReleaseImages();
                Surface.Visibility = Visibility.Visible;
            }
            _edge = Edge();
            if (_epub is { } book)
            {
                var size = new Size(Math.Max(270, Math.Min(ActualWidth / (_two ? 2 : 1), OptionsNow.FontSize * 39)),
                    Math.Max(305, ActualHeight));
                var style = OptionsNow;
                var previous = _layout;
                if (previous?.Fits(size, style) != true)
                {
                    bool rewrap = previous?.SameWrap(size, style) == false;
                    var basis = rewrap ? _alternate : previous;
                    var layout = basis?.Fits(size, style) == true ? basis :
                        await Format(book, size, style, basis, token);
                    token.ThrowIfCancellationRequested();
                    // A single bounded undo covers restoring the window, toggling
                    // spreads and comparing two font sizes. Never retain a chain.
                    if (rewrap) _alternate = previous!.CanRetain ? previous : null;
                    _layout = layout;
                    Count = layout.Count;
                }
            }
            if (Count <= 0) return;
            await Display(PageOf(_state.Position), token, anchor: _state.Position);
            if (!token.IsCancellationRequested && Aside.IsVisible) FillAside();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (!token.IsCancellationRequested) Failure(ex); }
    }

    private async Task<EpubLayout> Format(EpubBook book, Size size, ReadingStyle style,
        EpubLayout? basis, CancellationToken token)
    {
        var colors = _colors;
        int openingPages = _state.Position != default ? 0 : _two ? 3 : 2;
        var preview = _layout == null ? new EpubLayout.Preview(colors, openingPages) : null;
        var formatting = Task.Run(() =>
        {
            try { return new EpubLayout(book, size, style, colors, token, basis, preview); }
            finally { preview?.Complete(); }
        }, token);
        if (preview == null) return await formatting;

        try
        {
            if (await preview.Through(0, _state.Position, token) is { } pages && !formatting.IsCompleted)
            {
                int page = pages.PageOf(_state.Position);
                var pair = PreviewSpread(page);
                if (pair.Last >= pages.Count && await preview.Through(pair.Last, default, token) == null)
                    return await formatting;
                var (first, second) = await PreviewPages(pages, pair, token);
                token.ThrowIfCancellationRequested();
                if (!formatting.IsCompleted)
                {
                    _preview = preview;
                    _requestedPage = null;
                    Index = page;
                    _spread = pair;
                    Present(first, second, 0, false);
                    HintText.Text = "쪽 수 계산 중에도 책장을 넘길 수 있습니다.";
                    Hint.Visibility = Visibility.Visible;
                    Status.Visibility = Visibility.Collapsed;
                }
            }
            var layout = await formatting;
            token.ThrowIfCancellationRequested();
            // Honor a pending turn even if the worker reaches the end first.
            if (_preview == preview && _requestedPage is int target)
                _state.Position = layout.Start(At(layout.Count, target).First);
            return layout;
        }
        finally
        {
            if (_preview == preview) EndPreview();
        }
    }

    private void EndPreview()
    {
        _preview = null;
        _previewTurn?.Cancel();
        Hint.Visibility = Visibility.Collapsed;
    }

    private async ValueTask<(PaperPage, PaperPage?)> PreviewPages(EpubLayout pages, BookSpread pair, CancellationToken token)
    {
        var first = await TextPage(pages, pair.First, token);
        var second = pair.HasSecond ? await TextPage(pages, pair.Last, token) : null;
        return (first, second);
    }

    // While pagination is in progress the end is unknown. Use the same
    // navigation rules, and let the final layout resolve an incomplete pair.
    private BookSpread PreviewSpread(int page) => At(int.MaxValue, page);

    private async Task TurnPreview(EpubLayout.Preview preview, int delta)
    {
        var current = PreviewSpread(_requestedPage ?? _spread.First);
        int page = delta > 0 ? current.Next : current.Previous;
        if (page == current.First) return;
        _requestedPage = page;
        var pair = PreviewSpread(page);
        // Keep just one pending spread when key repeat outruns pagination.
        _previewTurn?.Cancel();
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(_load.Token);
        _previewTurn = turn;
        var token = turn.Token;
        try
        {
            var pages = await preview.Through(pair.Last, default, token);
            if (token.IsCancellationRequested || pages == null) return;
            var (first, second) = await PreviewPages(pages, pair, token);
            if (token.IsCancellationRequested) return;
            Index = page;
            _spread = pair;
            _state.Position = pages.Start(page);
            Present(first, second, OptionsNow.Animate ? delta : 0, false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (!token.IsCancellationRequested) Failure(ex); }
        finally { if (_previewTurn == turn) _previewTurn = null; }
    }

    private void Failure(Exception ex)
    {
        if (_closed) return;
        Hint.Visibility = Visibility.Collapsed;
        StatusText.Text = ex switch
        {
            InvalidDataException or TimeoutException when ex.Message.Length <= 180 => ex.Message,
            _ => "이 페이지를 읽을 수 없습니다. 파일을 확인하거나 다른 쪽으로 이동해 주세요."
        };
        Status.Visibility = Visibility.Visible;
        if (Count > 0) { UpdateControls(); ShowTools(); }
    }

    private void Remember(int index, int edge, BitmapSource bitmap)
    {
        _cache.Put((index, edge), bitmap, (long)bitmap.PixelWidth * bitmap.PixelHeight * 4);
        if (!_text && bitmap.PixelWidth > bitmap.PixelHeight * 1.08) _wide.Add(index);
    }

    private BitmapSource? CachedImage(int index, int edge) =>
        _cache.Get((index, edge)) ?? (edge <= 160 && !Continuous ? _cache.Get((index, _edge)) : null);

    private async ValueTask<BitmapSource> ImageAt(int index, int edge, CancellationToken token, FileInfo? archive = null)
    {
        if (CachedImage(index, edge) is { } cached)
        {
            // A promoted preview skips the worker's normal file stamp check.
            if (archive != null && _source is { } comic &&
                (archive.Length != comic.File.Size || archive.LastWriteTimeUtc.Ticks != comic.File.WriteTime))
                throw new IOException("압축 파일이 변경되었습니다.");
            return cached;
        }
        MainWindow.Shown result;
        if (_pictures != null)
        {
            var picture = _pictures[index];
            result = await MainWindow.ReadFrame(_decoder, _source?.File ?? FileStamp.Inspect(picture.Name),
                0, edge, token, false, picture.Ordinal);
        }
        else
        {
            var source = _source!.Value;
            result = await MainWindow.ReadFrame(_decoder, source.File, _text ? 0 : index, edge, token, false,
                source.Entry, pdf: !_text && !ImagePages, epubImage: _text ? index : -1);
        }
        token.ThrowIfCancellationRequested();
        Remember(index, edge, result.Bitmap);
        return result.Bitmap;
    }

    private static bool Unreadable(Exception ex) => ex is InvalidDataException or TimeoutException or IOException or UnauthorizedAccessException or NotSupportedException;

    private PaperPage MissingPage(int page)
    {
        var text = new FormattedText($"{page + 1}쪽을 표시할 수 없습니다.", System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, new Typeface("Malgun Gothic"), 16, _colors.Muted, 1);
        var art = new DrawingGroup();
        using (var dc = art.Open())
        {
            dc.DrawRectangle(_colors.Hover, null, new Rect(0, 0, 420, 600));
            dc.DrawText(text, new Point((420 - text.Width) / 2, (600 - text.Height) / 2));
        }
        art.Freeze();
        return new(new DrawingImage(art), [], true);
    }

    private async ValueTask<PaperPage> PageAt(int page, CancellationToken token, FileInfo? archive)
    {
        if (_layout is not { } layout)
        {
            try { return new(await ImageAt(page, _edge, token, archive), [], true); }
            catch (Exception ex) when (Unreadable(ex)) { return MissingPage(page); }
        }
        return await TextPage(layout, page, token);
    }

    private async Task<PaperPage> TextPage(EpubLayout layout, int page, CancellationToken token)
    {
        var images = new Dictionary<int, ImageSource>();
        foreach (int index in layout.Images(page))
        {
            try { images[index] = await ImageAt(index, _edge, token); }
            catch (Exception ex) when (Unreadable(ex)) { }
        }
        token.ThrowIfCancellationRequested();
        return (_painter ??= new()).Draw(layout, page, images, _query, _colors);
    }

    internal int PageOf(ReadingPoint point) => _layout?.PageOf(point) ?? Math.Clamp(point.Block, 0, Math.Max(0, Count - 1));
    internal ReadingPoint StartOf(int page) => _layout?.Start(page) ?? new(page);
    private BookSpread At(int count, int page) => new(count, page, _two,
        OptionsNow.SeparateWide && !_text ? _wide : null, !OptionsNow.PairFromFirst);
    private BookSpread At(int page) => At(Count, page);

    private async Task Display(int page, CancellationToken token, int turn = 0, ReadingPoint? anchor = null, bool preservePan = false)
    {
        page = Math.Clamp(page, 0, Count - 1);
        if (Continuous)
        {
            await DisplayScroll(anchor ?? new(page), token);
            return;
        }
        Index = page;
        _spread = At(page);
        UpdateControls();
        var pair = _spread;
        int knownWide = _wide.Count;
        // FileInfo fetches metadata lazily, at most once for the whole spread.
        var archive = _pictures != null && _source is { } source ? new FileInfo(source.File.Path) : null;
        var first = await PageAt(pair.First, token, archive);
        token.ThrowIfCancellationRequested();
        PaperPage? second = null;
        if (pair.HasSecond && (!OptionsNow.SeparateWide || !_wide.Contains(pair.First)))
            second = await PageAt(pair.Last, token, archive);
        token.ThrowIfCancellationRequested();
        // Newly discovered landscape pages consume an entire spread. Re-pair
        // before presenting either page, even after jumping directly to the right leaf.
        if (_wide.Count != knownWide && At(page) != pair)
        {
            await Display(page, token, turn, anchor, preservePan);
            return;
        }
        Present(first, second, turn, preservePan);
        _state.Position = anchor ?? StartOf(page);
        Rendered = true;
        Status.Visibility = Visibility.Collapsed;
        if (_thumbnails && Chrome.IsVisible) _ = DrawStrip(token);
        else if (_thumbnails && CanWarm && _spread.Next != _spread.First) _ = WarmNext(token);
    }

    private void Present(PaperPage first, PaperPage? second, int turn, bool preservePan)
    {
        if (OptionsNow.Reverse && second != null) (first, second) = (second, first);
        Surface.Present(first, second, _spread.SingleSlot(OptionsNow.Reverse), _colors.Page,
            OptionsNow.Reverse ? -turn : turn, _zoom, !preservePan);
    }

    internal async Task Go(int page, int direction = 0, bool remember = false, ReadingPoint? anchor = null, bool preservePan = false)
    {
        if (_closed || Count == 0) return;
        // A page turn during a font change must not cancel the new typography.
        if (_layout != null && _reflow is { IsCompleted: false } formatting)
        {
            anchor ??= StartOf(Math.Clamp(page, 0, Count - 1));
            await formatting;
            if (_closed || _reflow != formatting) return;
            page = PageOf(anchor.Value);
        }
        if (remember) _return = _state.Position;
        var token = Begin();
        try
        {
            int turn = OptionsNow.Animate && Rendered && page != Index ? direction : 0;
            await Display(page, token, turn, anchor, preservePan);
            if (token.IsCancellationRequested) return;
            if (Aside.IsVisible) FillAside();
            if (!Chrome.IsVisible) Flash(PageLabel.Content.ToString() ?? "");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (!token.IsCancellationRequested) Failure(ex); }
    }

    // At most two 1728px pages use less than a quarter of the 112 MiB budget.
    private bool CanWarm => _pictures != null && _source != null && _edge <= 1728;

    private async Task WarmNext(CancellationToken token)
    {
        try
        {
            // Do not compete with a held arrow key or an active preview strip.
            await Task.Delay(140, token);
            if (_closed || Chrome.IsVisible || !_thumbnails || token.IsCancellationRequested) return;
            Strip.Children.Clear();
            var next = At(_spread.Next);
            for (int page = next.First; page <= next.Last; page++)
            {
                if (_closed || Chrome.IsVisible || !_thumbnails || token.IsCancellationRequested) return;
                await ImageAt(page, _edge, token);
            }
        }
        catch (Exception ex) when (Unreadable(ex) || ex is OperationCanceledException or ObjectDisposedException) { }
    }

    private int _stripVersion;

    private async Task DrawStrip(CancellationToken token)
    {
        if (_text || !_thumbnails || Count <= 0) return;
        int count = Math.Clamp((int)(ActualWidth - 58) / 46, 1, Math.Min(17, Count));
        int start = Math.Clamp(_spread.First - count / 2, 0, Count - count);
        int version = ++_stripVersion;
        if (Strip.Children.Count > count) Strip.Children.RemoveRange(count, Strip.Children.Count - count);
        // The strip already requests the next spread.
        bool promote = CanWarm;
        var next = promote ? At(_spread.Next) : default;
        var targets = new List<(Button Button, Image Image, int Index, int Edge)>();
        for (int n = 0; n < count; n++)
        {
            int page = start + (OptionsNow.Reverse ? count - 1 - n : n);
            bool selected = page >= _spread.First && page <= _spread.Last;
            if (n == Strip.Children.Count)
                Strip.Children.Add(new Button { Padding = new Thickness(2), Width = 44, Height = 51,
                    Margin = new Thickness(1), Focusable = false });
            var button = (Button)Strip.Children[n];
            if (button.Content is not Image image)
            {
                image = new Image { Stretch = Stretch.Uniform, Width = 36, Height = 45 };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                button.Content = image;
            }
            button.Tag = page;
            button.ToolTip = $"{page + 1}쪽";
            button.Opacity = selected ? 1 : .78;
            button.Background = selected ? _colors.Accent : _colors.Panel;
            int edge = promote && page >= next.First && page <= next.Last ? _edge : 128;
            image.Source = CachedImage(page, edge);
            if (image.Source == null) targets.Add((button, image, page, edge));
        }
        try
        {
            if (targets.Count == 0) return;
            // Debounce large jumps. On a short turn, start just the missing
            // previews after pending input, without blanking cached neighbors.
            if (targets.Count > 4) await Task.Delay(100, token);
            else await Dispatcher.Yield(DispatcherPriority.Background);
            foreach (var (button, image, page, edge) in targets.OrderBy(p => Math.Abs(p.Index - Index)))
            {
                if (_closed || !Chrome.IsVisible || !_thumbnails || !image.IsVisible ||
                    version != _stripVersion || token.IsCancellationRequested) break;
                try
                {
                    var bitmap = await StripImage(page, edge, token);
                    if (version == _stripVersion) image.Source = bitmap;
                }
                catch (Exception ex) when (Unreadable(ex))
                {
                    if (version == _stripVersion) button.Content = $"{page + 1}쪽";
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task<BitmapSource> StripImage(int page, int edge, CancellationToken token)
    {
        try { return await ImageAt(page, edge, token); }
        catch (Exception ex) when (edge != 128 && Unreadable(ex))
        {
            return await ImageAt(page, 128, token);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_closed) return ValueTask.CompletedTask;
        _closed = true;
        _resize.Stop();
        _hide.Stop();
        _hint.Stop();
        Surface.Stop();
        PdfFlow.Changed -= PdfScrolled;
        PdfFlow.ReleaseImages();
        _lifetime.Cancel();
        _load.Cancel();
        _painter?.Dispose();
        if (_ownsDecoder) _decoder.Dispose();
        _load.Dispose();
        _lifetime.Dispose();
        _cache.Clear();
        if (Rendered) _state.Save();
        return ValueTask.CompletedTask;
    }
}
