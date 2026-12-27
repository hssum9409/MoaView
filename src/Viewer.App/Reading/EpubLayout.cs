using System.Globalization;
using System.IO;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using Viewer.Core;

namespace Viewer.App;

internal sealed record PageLink(Rect Bounds, int Block);
internal sealed record PaperPage(ImageSource Art, PageLink[] Links, bool Illustration = false)
{
    public double Aspect => Art.Width / Art.Height;
}

// Keep only line breaks, not a WPF document tree or a bitmap of every page.
// The worker measures Korean and mixed-script runs with the same formatter used
// to draw the visible leaves. One logical anchor survives reflow and searching.
internal sealed class EpubLayout
{
    private sealed record Line(ReadingPoint At, Rect Bounds, double Size, TextAlignment Align, int Length, double Height);
    private readonly EpubBook _book;
    private readonly ReadingStyle _style;
    private readonly FontFamily _family;
    private readonly Size _size;
    private readonly List<List<Line>> _pages = [];
    public int Count => _pages.Count;
    internal bool CanRetain { get; }
    public ReadingPoint Start(int page) => _pages[page][0].At;
    public int[] Images(int page) => _pages[page].Select(l => _book.Blocks[l.At.Block].Image).Where(i => i >= 0).Distinct().ToArray();
    public bool HasImageOnly(int page) => _pages[page].Count == 1 && _book.Blocks[Start(page).Block].Kind is "plate" or "cover";
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

    internal int PageOf(ReadingPoint point)
    {
        int lo = 0, hi = Count;
        while (hi > lo + 1)
        {
            int mid = (hi + lo) / 2;
            if (Start(mid).CompareTo(point) > 0) hi = mid;
            else lo = mid;
        }
        return lo;
    }

    private static FontFamily FontFor(ReadingFont font, string? preferred)
    {
        const string sans = "Segoe UI Variable Text, Malgun Gothic", serif = "Noto Serif KR, Batang, 바탕, Georgia";
        if (font != ReadingFont.Publisher || preferred == null) return new(font == ReadingFont.Serif ? serif : sans);
        var names = preferred.Split(", ").Select(name => name.ToLowerInvariant() switch
        {
            "serif" => serif, "sans-serif" or "system-ui" => sans, "monospace" => "Consolas, D2Coding",
            _ => name
        });
        return new(string.Join(", ", names.Append(sans)));
    }

    private sealed class Ink(ReadingColors colors)
    {
        public ReadingColors Colors = colors;
    }

    private sealed class RunProps(FontFamily family, double size, Ink ink, bool bold, bool italic, bool link, bool muted = false)
        : TextRunProperties
    {
        public override Typeface Typeface { get; } = new(family, italic ? FontStyles.Italic : FontStyles.Normal,
            bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        public override double FontRenderingEmSize => size;
        public override double FontHintingEmSize => size;
        public override Brush ForegroundBrush => link ? ink.Colors.Accent : muted ? ink.Colors.Muted : ink.Colors.Ink;
        public override Brush? BackgroundBrush => null;
        public override CultureInfo CultureInfo => Korean;
        public override TextDecorationCollection? TextDecorations => link ? System.Windows.TextDecorations.Underline : null;
        public override TextEffectCollection? TextEffects => null;
    }

    private sealed class Paragraph(RunProps properties, TextAlignment align) : TextParagraphProperties
    {
        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;
        public override TextAlignment TextAlignment => align;
        public override double LineHeight => 0;
        public override bool FirstLineInParagraph => true;
        public override TextRunProperties DefaultTextRunProperties => properties;
        public override TextWrapping TextWrapping => TextWrapping.Wrap;
        public override TextMarkerProperties? TextMarkerProperties => null;
        public override double Indent => 0;
    }

    private sealed class Source(EpubBlock block, FontFamily family, Ink ink, double size, TextAlignment align)
        : TextSource
    {
        private static bool Bold(string kind) => kind is "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "th";
        public readonly Paragraph Paragraph = new(new RunProps(family, size, ink, Bold(block.Kind),
            false, false, block.Kind is "caption" or "figcaption"), align);

        public override TextRun GetTextRun(int start)
        {
            if (start >= block.Text.Length) return new TextEndOfParagraph(1);
            if (block.Text[start] == '\n') return new TextEndOfLine(1);
            int end = block.Text.Length;
            TextRunProperties props = Paragraph.DefaultTextRunProperties;
            int lo = 0, hi = block.Spans.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                var part = block.Spans[mid];
                if (part.Start + part.Length <= start) lo = mid + 1;
                else hi = mid;
            }
            if (lo < block.Spans.Length)
            {
                var run = block.Spans[lo];
                if (run.Start > start) end = run.Start;
                else
                {
                    end = Math.Min(end, run.Start + run.Length);
                    props = new RunProps(family, size, ink,
                        run.Bold || Bold(block.Kind), run.Italic, run.Link != null);
                }
            }
            int count = Math.Min(8192, end - start);
            if (char.IsHighSurrogate(block.Text[start + count - 1]) && start + count < end) count++;
            int next = block.Text.IndexOf('\n', start, count);
            return new TextCharacters(block.Text, start, next == -1 ? count : next - start, props);
        }

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int index)
        {
            int end = Math.Min(index, block.Text.Length);
            return new(end, new(Korean, new CharacterBufferRange(block.Text, 0, end)));
        }
        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) => index;
    }

    internal bool SameWrap(Size size, ReadingStyle style) =>
        size.Width == _size.Width && style.FontSize == _style.FontSize && style.Font == _style.Font &&
        style.Margin == _style.Margin && style.Justify == _style.Justify;

    internal bool Fits(Size size, ReadingStyle style) =>
        SameWrap(size, style) && size.Height == _size.Height && style.Spacing == _style.Spacing;

    internal EpubLayout(EpubBook book, Size size, ReadingStyle style, ReadingColors colors, CancellationToken token,
        EpubLayout? previous = null, Preview? preview = null)
    {
        _book = book;
        _style = style;
        _family = FontFor(style.Font, book.PreferredFont);
        _size = size;
        double em = style.FontSize;
        double margin = Math.Min(size.Width * (0.045 + 0.037 * style.Margin), em * (1.6 + style.Margin));
        double top = Math.Clamp(size.Height * 0.067, 24, 62), bottom = size.Height - top;
        double width = size.Width - 2 * margin, y = top;
        List<Line> lines = [];
        int total = 0;
        void Finish()
        {
            if (lines.Count > 0)
            {
                if (_pages.Count >= 20000) throw new InvalidDataException("EPUB의 페이지 수가 너무 많습니다.");
                _pages.Add(lines);
                preview?.Publish(this);
            }
            lines = [];
            y = top;
        }
        void Place(int i, int offset, double x, double w, double h, double font = 0,
            TextAlignment align = TextAlignment.Left, int length = 0, double height = 0)
        {
            if (++total > 300000) throw new InvalidDataException("EPUB의 본문이 너무 깁니다.");
            if (y + h > bottom && lines.Count > 0) Finish();
            lines.Add(new(new(i, offset), new Rect(x, y, w, h), font, align, length, height));
            y += h;
        }

        // Changing the page height or spacing moves lines but does not reshape
        // their glyphs. Tables can switch between cells and text as height changes.
        bool sameWrap = previous?._book == book && previous.SameWrap(size, style);
        _wrap = sameWrap ? previous!._wrap : new();
        var ink = new Ink(colors);
        using var prior = sameWrap ? previous!._pages.SelectMany(page => page).GetEnumerator() : null;
        bool more = prior?.MoveNext() == true;
        using var formatter = TextFormatter.Create();
        for (int i = 0; i < book.Blocks.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var block = book.Blocks[i];
            if (block.BreakBefore) Finish();
            if (block.Kind is "cover" or "plate")
            {
                Finish();
                Place(i, 0, 0, size.Width, size.Height - 2 * top);
                Finish();
                continue;
            }
            if (block.Image >= 0)
            {
                y += em * 0.55;
                Place(i, 0, margin, width, Math.Min(width * 0.64, (bottom - top) * 0.37));
                y += em * 0.45;
                continue;
            }
            if (block.Kind == "hr") { Place(i, 0, margin, width, em * 1.2); continue; }
            if (block.Cells is { Length: > 0 and <= 6 } cells && width / cells.Length >= em * 3 && block.Text.Length < 1200)
            {
                double cellHeight = cells.Max(c => Cell(c, block.Kind == "th", width / cells.Length, colors.Ink).Height) + em;
                if (cellHeight < (bottom - top) * 0.7)
                {
                    if (block.Kind == "th" && i + 1 < book.Blocks.Count &&
                        book.Blocks[i + 1] is { Kind: "tr", Cells: { Length: > 0 and <= 6 } row, Text.Length: < 1200 })
                    {
                        double rowHeight = row.Max(c => Cell(c, false, width / row.Length, colors.Ink).Height) + em;
                        if (y + cellHeight + rowHeight > bottom && cellHeight + rowHeight <= bottom - top) Finish();
                    }
                    Place(i, 0, margin, width, cellHeight);
                    continue;
                }
            }
            if (block.Text.Length == 0) continue;
            bool title = block.Kind == "h1", heading = block.Kind is "h2" or "h3" or "h4" or "h5" or "h6";
            bool caption = block.Kind is "figcaption" or "caption";
            double font = em * (title ? 1.55 : heading ? 1.18 : caption ? 0.84 : 1.0);
            double step = font * (title || heading ? 1.5 : style.Spacing / 100d);
            var align = block.Center || title || caption ? TextAlignment.Center :
                style.Justify && !heading && block.Kind == "p" ? TextAlignment.Justify : TextAlignment.Left;
            if ((title || heading) && y + step * 3 > bottom) Finish();
            if (title && lines.Count == 0) y += Math.Min((bottom - top) * 0.11, 3 * em);
            else if ((heading || title) && lines.Count > 0) y += em * 1.15;
            Source? source = null;
            int offset = 0;
            while (offset < block.Text.Length)
            {
                token.ThrowIfCancellationRequested();
                double indent = block.Kind == "blockquote" ? em :
                    offset == 0 && block.Kind == "p" && !block.Center ? em * 0.95 : 0;
                double lineWidth = Math.Max(em * 2, width - indent);
                while (more && prior!.Current.At.Block < i) more = prior.MoveNext();
                TextLine? line = null;
                try
                {
                    int length;
                    double height;
                    if (more && prior!.Current is { Length: > 0 } cached && cached.At == new ReadingPoint(i, offset))
                    {
                        length = cached.Length;
                        height = cached.Height;
                        more = prior.MoveNext();
                    }
                    else
                    {
                        source ??= new Source(block, _family, ink, font, align);
                        line = formatter.FormatLine(source, offset, lineWidth, source.Paragraph, null);
                        length = line.Length;
                        height = line.Height;
                        if (length <= 0) throw new InvalidDataException("EPUB의 글줄을 나눌 수 없습니다.");
                    }
                    Place(i, offset, margin + indent, lineWidth, Math.Max(height, step), font, align, length, height);
                    if (line != null && preview?.Hold(_pages.Count, line) == true) line = null;
                    offset += length;
                }
                finally { line?.Dispose(); }
            }
            y += title ? Math.Min((bottom - top) * 0.08, 2.3 * em) : heading || caption ? 0.65 * em : 0.15 * em;
        }
        Finish();
        CanRetain = total <= 32768;
        if (_pages.Count == 0) throw new InvalidDataException("EPUB에 표시할 내용이 없습니다.");
    }

    // The worker publishes only finished pages. The dispatcher alone reads
    // and grows its own prefix; it never enumerates the worker's mutable list.
    internal sealed class Preview(ReadingColors colors, int openingPages)
    {
        private readonly record struct Sheet(EpubLayout Source, List<Line> Lines, PaperPage? Art);
        // At most 20,000 references to the same finished page lists, bounded by Finish.
        private readonly Channel<Sheet> _ready = Channel.CreateUnbounded<Sheet>();
        private EpubLayout? _prefix;
        private readonly List<TextLine> _pending = [];

        // On a fresh start the formatter already has the exact glyphs for
        // the cover and next spread. Keep at most one page of native lines.
        // Only frozen drawings cross threads; the worker disposes the lines.
        internal bool Hold(int page, TextLine line)
        {
            if (page >= openingPages || _pending.Count >= 192) return false;
            _pending.Add(line);
            return true;
        }

        private void Clear()
        {
            foreach (var line in _pending) line.Dispose();
            _pending.Clear();
        }

        internal void Publish(EpubLayout source)
        {
            var lines = source._pages[^1];
            PaperPage? page = null;
            if (_pending.Count > 0 && _pending.Count == lines.Count(x => x.Length > 0)
                && !lines.Any(x => source._book.Blocks[x.At.Block].Image >= 0))
            {
                int n = 0;
                try
                {
                    page = source.Draw(source.Count - 1, new Dictionary<int, ImageSource>(), null, colors, _ => _pending[n++]);
                }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException or ArgumentException)
                {
                    // Let the dispatcher retry when the reader actually requests the page.
                }
            }
            Clear();
            _ready.Writer.TryWrite(new(source, lines, page));
        }

        internal void Complete()
        {
            Clear();
            _ready.Writer.TryComplete();
        }

        // A saved passage is certain once we have a page starting after it.
        internal async ValueTask<EpubLayout?> Through(int last, ReadingPoint anchor, CancellationToken token)
        {
            while (_prefix == null || _prefix.Count <= last ||
                (anchor != default && _prefix.Start(_prefix.Count - 1).CompareTo(anchor) <= 0))
            {
                if (!await _ready.Reader.WaitToReadAsync(token)) return null;
                while (_ready.Reader.TryRead(out var item))
                {
                    (_prefix ??= new EpubLayout(item.Source))._pages.Add(item.Lines);
                    if (item.Art != null) _prefix._recent.Put((_prefix.Count - 1, colors, null), item.Art, 1);
                }
            }
            return _prefix;
        }
    }

    private EpubLayout(EpubLayout source)
    {
        _book = source._book;
        _style = source._style;
        _family = source._family;
        _size = source._size;
        _wrap = source._wrap;
        _recent = source._recent;
    }

    private FormattedText Cell(string value, bool bold, double width, Brush ink) => new(value, Korean, FlowDirection.LeftToRight,
        new Typeface(_family, FontStyles.Normal,
            bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), _style.FontSize * 0.9, ink, 1)
        { MaxTextWidth = Math.Max(10, width - _style.FontSize), TextAlignment = TextAlignment.Left };

    private readonly object _wrap;
    private readonly ImageCache<(int Page, ReadingColors Palette, string? Query), PaperPage> _recent = new(4);

    // The dispatcher owns the formatted lines and their native resources.
    // The same wrap can be painted on any paper and at different coordinates.
    internal sealed class Painter : IDisposable
    {
        private readonly TextFormatter _formatter = TextFormatter.Create();
        private readonly Dictionary<ReadingPoint, TextLine> _lines = [];
        private readonly Queue<ReadingPoint> _order = [];
        private Ink? _ink;
        private object? _wrap;

        private void Clear()
        {
            foreach (var line in _lines.Values) line.Dispose();
            _lines.Clear();
            _order.Clear();
        }

        public void Dispose()
        {
            Clear();
            _formatter.Dispose();
        }

        internal PaperPage Draw(EpubLayout layout, int index, IReadOnlyDictionary<int, ImageSource> images,
            string? query, ReadingColors colors)
        {
            // Do not pin illustrations or cache a failed image decode.
            var key = (index, colors, query);
            if (layout._recent.Get(key) is { } hit) return hit;
            if (_wrap != layout._wrap)
            {
                Clear();
                _wrap = layout._wrap;
            }
            _ink ??= new Ink(colors);
            _ink.Colors = colors;
            TextLine Format(Line part)
            {
                if (_lines.TryGetValue(part.At, out var cached)) return cached;
                var source = new Source(layout._book.Blocks[part.At.Block], layout._family, _ink, part.Size, part.Align);
                var line = _formatter.FormatLine(source, part.At.Offset, part.Bounds.Width, source.Paragraph, null);
                if (_lines.Count >= 192 && _lines.Remove(_order.Dequeue(), out var oldest)) oldest.Dispose();
                _order.Enqueue(part.At);
                _lines.Add(part.At, line);
                return line;
            }
            var page = layout.Draw(index, images, query, colors, Format);
            if (!layout._pages[index].Any(line => layout._book.Blocks[line.At.Block].Image >= 0))
                layout._recent.Put(key, page, 1);
            return page;
        }
    }

    private PaperPage Draw(int index, IReadOnlyDictionary<int, ImageSource> images, string? query,
        ReadingColors colors, Func<Line, TextLine> format)
    {
        var art = new DrawingGroup();
        var links = new List<PageLink>();
        using (var dc = art.Open())
        {
            var border = new Rect(_size);
            dc.PushClip(new RectangleGeometry(border));
            dc.DrawRectangle(colors.Page, null, border);
            var rule = new Pen(colors.Line, 0.9);
            foreach (var part in _pages[index])
            {
                int i = part.At.Block;
                var block = _book.Blocks[i];
                var bounds = part.Bounds;
                if (block.Image >= 0)
                {
                    if (images.TryGetValue(block.Image, out var image))
                    {
                        var area = block.Kind == "plate" ? border : bounds;
                        double fit = Math.Min(area.Width / image.Width, area.Height / image.Height);
                        double w = fit * image.Width, h = fit * image.Height;
                        dc.DrawImage(image, new Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
                    }
                    else
                    {
                        var alt = Cell(string.IsNullOrWhiteSpace(block.Text) ? "삽화를 표시할 수 없습니다." : block.Text, false, bounds.Width, colors.Ink);
                        alt.TextAlignment = TextAlignment.Center;
                        dc.DrawText(alt, bounds.TopLeft + new Vector(0, bounds.Height / 2));
                    }
                    continue;
                }
                if (block.Kind == "hr")
                {
                    dc.DrawLine(rule, bounds.TopLeft, bounds.TopRight);
                    continue;
                }
                if (part.Size == 0 && block.Cells is { } cells)
                {
                    double w = bounds.Width / cells.Length;
                    dc.DrawLine(rule, bounds.TopLeft, bounds.TopRight);
                    for (int c = 0; c < cells.Length; c++)
                        dc.DrawText(Cell(cells[c], block.Kind == "th", w, colors.Ink),
                            bounds.TopLeft + new Vector(c * w + _style.FontSize / 2, _style.FontSize / 2));
                    dc.DrawLine(rule, bounds.BottomLeft, bounds.BottomRight);
                    continue;
                }
                int start = part.At.Offset;
                var line = format(part);
                var origin = bounds.TopLeft + new Vector(0, (bounds.Height - line.Height) / 2);
                void Mark(int at, int length, int? target)
                {
                    int lo = Math.Max(start, at);
                    int hi = Math.Min(at + length, start + line.Length);
                    if (lo >= hi) return;
                    foreach (var region in line.GetTextBounds(lo, hi - lo))
                    {
                        var rect = region.Rectangle;
                        rect.Offset(origin.X, origin.Y);
                        if (target is int to) links.Add(new(rect, to));
                        else dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(120, 255, 192, 45)), null, rect, 3, 3);
                    }
                }
                foreach (var span in block.Spans)
                    if (span.Start < start + line.Length && span.Start + span.Length > start && span.Link is { } link &&
                        _book.Targets.TryGetValue(link, out int target)) Mark(span.Start, span.Length, target);
                if (!string.IsNullOrEmpty(query))
                {
                    int from = Math.Max(0, start - query.Length + 1), end = Math.Min(block.Text.Length, start + line.Length + query.Length);
                    while (from < end && block.Text.IndexOf(query, from, end - from, StringComparison.OrdinalIgnoreCase) is int hit && hit >= 0)
                    {
                        Mark(hit, query.Length, null);
                        from = hit + query.Length;
                    }
                }
                line.Draw(dc, origin, InvertAxes.None);
            }
            if (!HasImageOnly(index))
            {
                var number = new FormattedText((index + 1).ToString(), Korean, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 11, colors.Muted, 1);
                dc.DrawText(number, new Point((_size.Width - number.Width) / 2, _size.Height - 24));
            }
            dc.Pop();
        }
        art.Freeze();
        var drawing = new DrawingImage(art);
        drawing.Freeze();
        return new(drawing, links.ToArray(), HasImageOnly(index));
    }
}
