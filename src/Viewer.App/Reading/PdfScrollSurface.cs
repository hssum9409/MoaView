using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Viewer.App;

// The scroll extent is geometry, not one WPF element per PDF page. The worker
// supplies sizes as it renders, so a jump never has to decode the preceding pages.
internal sealed class PdfScrollSurface : FrameworkElement, IScrollInfo
{
    private const double Gap = 12;
    private const int Precision = 1_000_000;
    private readonly Dictionary<int, (ImageSource Art, int Edge)> _tiles = [];
    private double[] _ratios = [], _starts = [];
    private double _pageWidth;
    private ReadingPoint? _target;

    public PdfScrollSurface()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    internal event Action? Changed;
    internal double Zoom { get; private set; } = 1;
    internal int MountedCount => _tiles.Count;
    internal bool HasImage(int index) => _tiles.ContainsKey(index);
    internal int FirstVisible => PageAt(VerticalOffset);
    internal int LastVisible => PageAt(VerticalOffset + ViewportHeight - .01);
    private double Bottom => Math.Max(0, ExtentHeight - ViewportHeight);
    private bool AtBottom => Bottom > 0 && VerticalOffset >= Bottom - .01;
    private double LeftEdge => Math.Max(Gap, (ViewportWidth - _pageWidth) / 2);
    private double Marker => Math.Min(ViewportHeight / 3, _pageWidth / 4);

    internal void Initialize(int count, double ratio)
    {
        _ratios = new double[count];
        Array.Fill(_ratios, ratio);
        _starts = new double[count + 1];
        LayoutPages();
    }

    private void LayoutPages()
    {
        _pageWidth = Math.Max(1, ViewportWidth - 2 * Gap) * Zoom;
        for (int i = 0; i < _ratios.Length; i++)
            _starts[i + 1] = _starts[i] + Gap + _ratios[i] * _pageWidth;
        ExtentHeight = _ratios.Length == 0 ? 0 : _starts[^1] + Gap;
        ExtentWidth = Math.Max(ViewportWidth, _pageWidth + 2 * Gap);
    }

    private int PageAt(double y)
    {
        int hit = Array.BinarySearch(_starts, y);
        return Math.Clamp(hit >= 0 ? hit : ~hit - 1, 0, _ratios.Length - 1);
    }

    private double Span(int page) => _starts[page + 1] - _starts[page];

    // Offset 0 keeps old page-only bookmarks meaningful. Other offsets describe
    // a point near the top third of the viewport, independent of DPI and zoom.
    internal ReadingPoint Position
    {
        get
        {
            if (_target is { } target) return target;
            if (_ratios.Length == 0 || VerticalOffset < .01) return default;
            if (AtBottom) return new(_ratios.Length - 1, Precision);
            double y = VerticalOffset + Marker;
            int page = PageAt(y);
            if (Math.Abs(VerticalOffset - _starts[page]) < .01) return new(page);
            int part = (int)Math.Round((y - _starts[page]) / Span(page) * Precision);
            return new(page, Math.Clamp(part, 1, Precision - 1));
        }
    }

    private double OffsetOf(ReadingPoint point) => point.Offset switch
    {
        0 => _starts[point.Block],
        Precision => Bottom,
        _ => _starts[point.Block] + Span(point.Block) * point.Offset / Precision - Marker
    };

    internal static ReadingPoint EndOf(int lastPage) => new(lastPage, Precision);

    internal void Jump(ReadingPoint point)
    {
        int page = Math.Clamp(point.Block, 0, _ratios.Length - 1);
        var target = new ReadingPoint(page,
            Math.Clamp(point.Offset, 0, page == _ratios.Length - 1 ? Precision : Precision - 1));
        _target = target;
        Move(HorizontalOffset, OffsetOf(target));
    }

    internal void ZoomAt(double scale, Point? pivot = null)
    {
        scale = Math.Clamp(scale, .5, 4);
        if (Math.Abs(scale - Zoom) < .0001) return;
        Point p = pivot ?? new Point(ViewportWidth / 2, ViewportHeight / 2);
        double x = (HorizontalOffset + p.X - LeftEdge) / _pageWidth;
        double y = VerticalOffset + p.Y;
        int page = PageAt(y);
        double part = (y - _starts[page] - Gap) / (_ratios[page] * _pageWidth);
        Zoom = scale;
        _target = null;
        LayoutPages();
        Move(LeftEdge + x * _pageWidth - p.X, _starts[page] + Gap + part * _ratios[page] * _pageWidth - p.Y);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (finalSize.Width == ViewportWidth && finalSize.Height == ViewportHeight) return finalSize;
        var position = Position;
        double center = ViewportWidth > 0 ? (HorizontalOffset + ViewportWidth / 2 - LeftEdge) / _pageWidth : .5;
        ViewportWidth = finalSize.Width;
        ViewportHeight = finalSize.Height;
        LayoutPages();
        if (_ratios.Length != 0)
            Move(LeftEdge + center * _pageWidth - ViewportWidth / 2, OffsetOf(position));
        return finalSize;
    }

    internal void Wheel(double steps, bool horizontal) =>
        ScrollBy(horizontal ? -96 * steps : 0, horizontal ? 0 : -96 * steps);

    internal void ScrollBy(double dx, double dy) => ScrollTo(HorizontalOffset + dx, VerticalOffset + dy);

    internal void ScrollTo(double x, double y)
    {
        if (_ratios.Length == 0) return;
        _target = null;
        Move(x, y);
    }

    private void Move(double x, double y)
    {
        HorizontalOffset = Math.Clamp(x, 0, ExtentWidth - ViewportWidth);
        VerticalOffset = Math.Clamp(y, 0, Bottom);
        int first = FirstVisible, last = LastVisible;
        foreach (int index in _tiles.Keys)
            if (index < first - 1 || index > last + 1) _tiles.Remove(index);
        ScrollOwner?.InvalidateScrollInfo();
        InvalidateVisual();
        Changed?.Invoke();
    }

    // Decode visible pages first. One neighbor per side is enough for smooth
    // crossings. Do not allocate another full 4096px image just for lookahead.
    internal (int Page, int Edge)? NextImage()
    {
        if (_ratios.Length == 0 || ViewportWidth < 1 || ViewportHeight < 1) return null;
        int first = FirstVisible, last = LastVisible;
        double pixels = _pageWidth * VisualTreeHelper.GetDpi(this).DpiScaleX;
        (int, int)? Need(int i, bool nearby = false)
        {
            if ((uint)i >= _ratios.Length) return null;
            double span = pixels * Math.Max(1, _ratios[i]);
            int edge = Math.Clamp((int)Math.Ceiling(span / 192) * 192, 384, nearby ? 1536 : 4096);
            if (_tiles.TryGetValue(i, out var tile) && tile.Edge >= edge) return null;
            return (i, edge);
        }
        int page = Position.Block;
        if (page >= first && page <= last && Need(page) is { } current) return current;
        for (int i = first; i <= last; i++)
            if (Need(i) is { } next) return next;
        return Need(last + 1, true) ?? Need(first - 1, true);
    }

    internal void SetImage(int page, int edge, ImageSource image)
    {
        if (page < FirstVisible - 1 || page > LastVisible + 1) return;
        _tiles[page] = (image, edge);
        double ratio = image.Height / image.Width;
        if (Math.Abs(_ratios[page] - ratio) * _pageWidth > .5)
        {
            // A landscape page above the viewport may shrink after it loads.
            // Keep the current page and its reading position pinned.
            var position = Position;
            _ratios[page] = ratio;
            LayoutPages();
            Move(HorizontalOffset, OffsetOf(position));
        }
        else InvalidateVisual();
    }

    internal void ReleaseImages()
    {
        _tiles.Clear();
        InvalidateVisual();
    }

    internal Rect BoundsOf(int page) => new(LeftEdge - HorizontalOffset, _starts[page] + Gap - VerticalOffset,
        _pageWidth, _pageWidth * _ratios[page]);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_ratios.Length == 0) return;
        var border = new Pen((Brush)FindResource("Rule"), 1);
        for (int i = FirstVisible; i <= LastVisible; i++)
        {
            var rect = BoundsOf(i);
            dc.DrawRectangle(null, border, rect);
            if (_tiles.TryGetValue(i, out var tile)) dc.DrawImage(tile.Art, rect);
            else
            {
                var label = new FormattedText($"{i + 1}쪽  ·  읽는 중…", CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface("Malgun Gothic"), 13, (Brush)FindResource("MutedInk"),
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                double top = Math.Max(0, rect.Top), bottom = Math.Min(ViewportHeight, rect.Bottom);
                if (bottom - top > label.Height)
                    dc.DrawText(label, new((ViewportWidth - label.Width) / 2, (top + bottom - label.Height) / 2));
            }
        }
    }

    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public ScrollViewer? ScrollOwner { get; set; }
    public double ExtentWidth { get; private set; }
    public double ExtentHeight { get; private set; }
    public double ViewportWidth { get; private set; }
    public double ViewportHeight { get; private set; }
    public double HorizontalOffset { get; private set; }
    public double VerticalOffset { get; private set; }
    public void SetVerticalOffset(double offset) => ScrollTo(HorizontalOffset, offset);
    public void SetHorizontalOffset(double offset) => ScrollTo(offset, VerticalOffset);
    public void LineUp() => ScrollBy(0, -40);
    public void LineDown() => ScrollBy(0, 40);
    public void LineLeft() => ScrollBy(-40, 0);
    public void LineRight() => ScrollBy(40, 0);
    public void MouseWheelUp() => Wheel(1, false);
    public void MouseWheelDown() => Wheel(-1, false);
    public void MouseWheelLeft() => Wheel(1, true);
    public void MouseWheelRight() => Wheel(-1, true);
    public void PageUp() => ScrollBy(0, -.9 * ViewportHeight);
    public void PageDown() => ScrollBy(0, .9 * ViewportHeight);
    public void PageLeft() => ScrollBy(-.9 * ViewportWidth, 0);
    public void PageRight() => ScrollBy(.9 * ViewportWidth, 0);
    public Rect MakeVisible(Visual visual, Rect rectangle) => rectangle;
}
