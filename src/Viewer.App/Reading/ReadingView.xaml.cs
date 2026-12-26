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
    private readonly DecoderClient _decoder = new();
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
    private EpubLayout? _layout;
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
    internal ReadingPoint CursorPoint => _state.Position;
    internal int BookmarkCount => _state.Marks.Count;
    internal bool Rendered { get; private set; }

    internal ReadingView(BookSource source, string name) : this(source, name, null) { }

    internal ReadingView(ArchivePicture[] pages, FileStamp? archive, int first) :
        this(archive is { } file ? new BookSource(file) : null,
             Path.GetFileName(archive?.Path ?? Path.GetDirectoryName(pages[0].Name)) ?? "만화책", pages)
    {
        _initial = first;
    }

    private ReadingView(BookSource? source, string name, ArchivePicture[]? pages)
    {
        _source = source;
        _pictures = pages;
        _name = Path.GetFileName(name);
        _text = pages == null && name.EndsWith(".epub", StringComparison.OrdinalIgnoreCase);
        InitializeComponent();
        _thumbnails = !_text;
        _hide.Tick += (_, _) => HideTools();
        _hint.Tick += (_, _) => { Hint.Visibility = Visibility.Collapsed; _hint.Stop(); };
        _resize.Tick += async (_, _) => { _resize.Stop(); if (!_closed && _started) await Reflow(); };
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
            else
            {
                int edge = Edge();
                var first = await MainWindow.ReadFrame(_decoder, _source!.Value.File, 0, edge, token, false, _source.Value.Entry, pdf: true);
                Count = first.Info.Count;
                Remember(0, edge, first.Bitmap);
            }
            token.ThrowIfCancellationRequested();
            string identity = _source is { } source
                ? $"{source.File.Path.ToUpperInvariant()}|{source.File.Size}|{source.File.WriteTime}|{source.Entry}"
                : _pictures![0].Name + "|" + _pictures.Length + "|" + _pictures[^1].Name;
            _state = ReadingState.Load(identity, _epub?.RightToLeft ?? false);
            if (_initial is int initial) _state.Position = new(initial);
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
            _two = OptionsNow.Mode == PageMode.Double || OptionsNow.Mode == PageMode.Auto &&
                ActualWidth >= (_text ? 800 : 730) && ActualWidth >= ActualHeight * 1.10;
            _edge = Edge();
            if (_epub is { } book)
            {
                var size = new Size(Math.Max(270, Math.Min(ActualWidth / (_two ? 2 : 1), OptionsNow.FontSize * 39)),
                    Math.Max(305, ActualHeight));
                var style = OptionsNow;
                var colors = _colors;
                var layout = await Task.Run(() => new EpubLayout(book, size, style, colors, token), token);
                token.ThrowIfCancellationRequested();
                _layout = layout;
                Count = layout.Count;
            }
            if (Count <= 0) return;
            await Display(PageOf(_state.Position), token, anchor: _state.Position);
            if (!token.IsCancellationRequested && Aside.IsVisible) FillAside();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (!token.IsCancellationRequested) Failure(ex); }
    }

    private void Failure(Exception ex)
    {
        if (_closed) return;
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

    private async Task<BitmapSource> ImageAt(int index, int edge, CancellationToken token)
    {
        if (_cache.Get((index, edge)) is { } cached) return cached;
        if (edge <= 160 && _cache.Get((index, _edge)) is { } full) return full;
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
                source.Entry, pdf: !_text, epubImage: _text ? index : -1);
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

    private async Task<PaperPage> PageAt(int page, CancellationToken token)
    {
        if (_layout is not { } layout)
        {
            try { return new(await ImageAt(page, _edge, token), [], true); }
            catch (Exception ex) when (Unreadable(ex)) { return MissingPage(page); }
        }
        var images = new Dictionary<int, ImageSource>();
        foreach (int index in layout.Images(page))
        {
            try { images[index] = await ImageAt(index, _edge, token); }
            catch (Exception ex) when (Unreadable(ex)) { }
        }
        token.ThrowIfCancellationRequested();
        return layout.Draw(page, images, _query);
    }

    internal int PageOf(ReadingPoint point) => _layout?.PageOf(point) ?? Math.Clamp(point.Block, 0, Math.Max(0, Count - 1));
    internal ReadingPoint StartOf(int page) => _layout?.Start(page) ?? new(page);
    private BookSpread At(int page) => new(Count, page, _two, _wide);

    private async Task Display(int page, CancellationToken token, int turn = 0, ReadingPoint? anchor = null, bool preservePan = false)
    {
        page = Math.Clamp(page, 0, Count - 1);
        Index = page;
        _spread = At(page);
        UpdateControls();
        var pair = _spread;
        var first = await PageAt(pair.First, token);
        token.ThrowIfCancellationRequested();
        PaperPage? second = null;
        if (pair.HasSecond && !_wide.Contains(pair.First))
            second = await PageAt(pair.Last, token);
        token.ThrowIfCancellationRequested();
        // Newly discovered landscape pages consume an entire spread. Re-pair
        // before presenting either page, even after jumping directly to the right leaf.
        if (At(page) != pair)
        {
            await Display(page, token, turn, anchor, preservePan);
            return;
        }
        if (OptionsNow.Reverse && second != null) (first, second) = (second, first);
        Surface.Present(first, second, _colors.Page, OptionsNow.Reverse ? -turn : turn, _zoom, !preservePan);
        _state.Position = anchor ?? StartOf(page);
        Rendered = true;
        Status.Visibility = Visibility.Collapsed;
        UpdateControls();
        if (_thumbnails && Chrome.IsVisible) _ = DrawStrip(token);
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

    private async Task DrawStrip(CancellationToken token)
    {
        if (_text || !_thumbnails || Count <= 0) return;
        int count = Math.Clamp((int)(ActualWidth - 58) / 46, 1, Math.Min(17, Count));
        int start = Math.Clamp(_spread.First - count / 2, 0, Count - count);
        Strip.Children.Clear();
        var targets = new List<(Image Preview, int Index)>();
        for (int n = 0; n < count; n++)
        {
            int page = start + (OptionsNow.Reverse ? count - 1 - n : n);
            bool selected = page >= _spread.First && page <= _spread.Last;
            var image = new Image { Stretch = Stretch.Uniform, Width = 36, Height = 45 };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var button = new Button
            {
                Tag = page, ToolTip = $"{page + 1}쪽", Padding = new Thickness(2), Width = 44, Height = 51,
                Margin = new Thickness(1), Opacity = selected ? 1 : .78, Background = selected ? _colors.Accent : _colors.Panel,
                Content = image, Focusable = false
            };
            Strip.Children.Add(button);
            targets.Add((image, page));
        }
        try
        {
            await Task.Delay(100, token);
            foreach (var (image, page) in targets.OrderBy(p => Math.Abs(p.Index - Index)))
            {
                if (_closed || !Chrome.IsVisible || !_thumbnails || !image.IsVisible || token.IsCancellationRequested) break;
                try { image.Source = await ImageAt(page, 128, token); }
                catch (Exception ex) when (Unreadable(ex))
                {
                    if (image.Parent is Button button) button.Content = $"{page + 1}쪽";
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
    }

    public ValueTask DisposeAsync()
    {
        if (_closed) return ValueTask.CompletedTask;
        _closed = true;
        _resize.Stop();
        _hide.Stop();
        _hint.Stop();
        Surface.Stop();
        _lifetime.Cancel();
        _load.Cancel();
        _decoder.Dispose();
        _load.Dispose();
        _lifetime.Dispose();
        _cache.Clear();
        if (Rendered) _state.Save();
        return ValueTask.CompletedTask;
    }
}
