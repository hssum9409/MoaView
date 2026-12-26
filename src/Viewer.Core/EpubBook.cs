using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Viewer.Core;

public sealed record EpubSection(string Label, int Block);
public sealed record EpubSpan(int Start, int Length, bool Bold, bool Italic, string? Link);
public sealed record EpubBlock(string Kind, string Text, EpubSpan[] Spans, int Image = -1, string[]? Cells = null,
    bool BreakBefore = false, bool Center = false);

// EPUB is data, not executable markup. The book passed to the layout engine has
// only text, local destinations and raster entry numbers. No URI is opened by WPF.
public sealed partial class EpubBook
{
    public string Title { get; private set; } = "";
    public string Author { get; private set; } = "";
    public string? PreferredFont { get; private set; }
    public bool RightToLeft { get; private set; }
    public IReadOnlyList<EpubBlock> Blocks => _blocks;
    public IReadOnlyList<EpubSection> Contents => _contents;
    public IReadOnlyDictionary<string, int> Targets => _targets;
    private readonly List<EpubBlock> _blocks = [];
    private readonly List<EpubSection> _contents = [];
    private readonly Dictionary<string, int> _targets = new(StringComparer.Ordinal);

    public static EpubBook Load(BookSource source, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var zip = new EpubArchive(source, token);
        var book = new EpubBook();
        try { new Parser(book, zip, token).Load(); }
        catch (XmlException ex)
        {
            throw new InvalidDataException("EPUB의 본문이나 목차를 읽을 수 없습니다. 손상되었거나 보호된 책인지 확인해 주세요.", ex);
        }
        return book;
    }

    internal static string? Resolve(string from, string? href)
    {
        if (string.IsNullOrWhiteSpace(href) || href.Length > 2048) return null;
        string[] reference = href.Trim().Split('#', 2);
        string path = Uri.UnescapeDataString(reference[0].Split('?', 2)[0]);
        if (path.StartsWith('/') || path.Contains(':') || path.Contains('\\') || path.Any(char.IsControl)) return null;
        string target = from;
        if (path.Length != 0)
        {
            var parts = new List<string>(from.Split('/').SkipLast(1));
            foreach (string part in path.Split('/'))
            {
                if (part is "" or ".") continue;
                if (part != "..") parts.Add(part);
                else if (parts.Count == 0) return null;
                else parts.RemoveAt(parts.Count - 1);
            }
            target = string.Join('/', parts);
        }
        if (target.Length is 0 or > 1024) return null;
        return reference.Length == 2 && reference[1].Length > 0
            ? target + "#" + Uri.UnescapeDataString(reference[1]) : target;
    }

    private static string Local(XElement node) => node.Name.LocalName.ToLowerInvariant();
    private static string Attr(XElement node, string name) =>
        node.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value.Trim() ?? "";
    private static bool HasWord(string words, string value) =>
        words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(value, StringComparer.OrdinalIgnoreCase);
    private static string Label(string text)
    {
        string value = Space().Replace(text, " ").Trim();
        return value[..Math.Min(240, value.Length)];
    }

    // Read only plain local family names for the body, never a font URI or @font-face.
    private static string? BodyFont(string css)
    {
        if (css.Length > 65536) return null;
        foreach (string rule in css.Split('}'))
        {
            int brace = rule.IndexOf('{');
            if (brace < 0 || !rule[..brace].Split(',').Any(selector =>
                selector.Trim().ToLowerInvariant() is "body" or "html" or "p" or ":root")) continue;
            foreach (string property in rule[(brace + 1)..].Split(';'))
            {
                int colon = property.IndexOf(':');
                if (colon < 0 || !property[..colon].Trim().Equals("font-family", StringComparison.OrdinalIgnoreCase)) continue;
                var names = property[(colon + 1)..].Split(',').Select(part => part.Trim().Trim('\'', '"'))
                    .Where(name => name.Length is > 0 and <= 64 &&
                        name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ')).Take(6).ToArray();
                if (names.Length > 0) return string.Join(", ", names);
            }
        }
        return null;
    }

    [GeneratedRegex(@"[ \t\r\n]+")]
    private static partial Regex Space();
    [GeneratedRegex(@"&[A-Za-z][A-Za-z0-9]{1,24};")]
    private static partial Regex Entity();

    private sealed class Parser(EpubBook book, EpubArchive zip, CancellationToken token)
    {
        private int _remaining = 24 * 1024 * 1024;
        private int _elements = 300_000;
        private const string TooLarge = "EPUB 본문이 너무 크거나 구조가 복잡합니다.";
        private static readonly XmlReaderSettings Settings = new()
        {
            DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true,
            IgnoreProcessingInstructions = true, MaxCharactersInDocument = 4 * 1024 * 1024
        };

        private XElement Xml(string name)
        {
            var bytes = zip.Read(name, Math.Min(_remaining, 4 * 1024 * 1024), token);
            _remaining -= bytes.Length;
            try { return Parse(bytes); }
            catch (XmlException) when (bytes.Contains((byte)'&'))
            {
                // Older XHTML books use named entities from an external DTD. Expand
                // the standard HTML names locally without loading a DTD or resolving URLs.
                string html = Entity().Replace(Encoding.UTF8.GetString(bytes), match =>
                {
                    string text = WebUtility.HtmlDecode(match.Value);
                    return text.Length == 1 ? $"&#{(int)text[0]};" : match.Value;
                });
                if (html.Length > 4 * 1024 * 1024) throw new InvalidDataException(TooLarge);
                return Parse(Encoding.UTF8.GetBytes(html));
            }
        }

        private XElement Parse(byte[] data)
        {
            using var stream = new MemoryStream(data, false);
            using (var check = XmlReader.Create(stream, Settings))
            {
                while (check.Read())
                {
                    if (check.NodeType != XmlNodeType.Element) continue;
                    if (--_elements < 0 || check.Depth > 80) throw new InvalidDataException(TooLarge);
                    if ((_elements & 255) == 0) token.ThrowIfCancellationRequested();
                }
            }
            stream.Position = 0;
            using var reader = XmlReader.Create(stream, Settings);
            return XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }

        private sealed record Item(string Path, string Media, string Properties);

        internal void Load()
        {
            var container = Xml("META-INF/container.xml");
            string package = container.Descendants().Where(e => Local(e) == "rootfile")
                .Select(e => Resolve("", Attr(e, "full-path"))).FirstOrDefault(p => p != null && zip.IndexOf(p) >= 0)
                ?? throw new InvalidDataException("EPUB의 패키지 문서를 찾을 수 없습니다.");
            var opf = Xml(package);
            var metadata = opf.Elements().FirstOrDefault(e => Local(e) == "metadata");
            string Meta(string tag) => Label(metadata?.Descendants().FirstOrDefault(e => Local(e) == tag)?.Value ?? "");
            book.Title = Meta("title");
            book.Author = Meta("creator");
            var spine = opf.Elements().FirstOrDefault(e => Local(e) == "spine")
                ?? throw new InvalidDataException("EPUB 읽기 순서가 없습니다.");
            book.RightToLeft = Attr(spine, "page-progression-direction") == "rtl";
            var items = new Dictionary<string, Item>(StringComparer.Ordinal);
            foreach (var entry in opf.Descendants().Where(e => Local(e) == "item"))
            {
                if (Resolve(package, Attr(entry, "href")) is not { } path) continue;
                items.TryAdd(Attr(entry, "id"), new(path, Attr(entry, "media-type"), Attr(entry, "properties")));
            }
            if (zip.IndexOf("META-INF/encryption.xml") >= 0)
            {
                var encryption = Xml("META-INF/encryption.xml");
                if (encryption.Descendants().Where(e => Local(e) == "cipherreference")
                    .Any(e => Path.GetExtension(Attr(e, "URI")).ToLowerInvariant() is not (".ttf" or ".otf" or ".woff" or ".woff2")))
                    throw new InvalidDataException("DRM으로 보호된 EPUB은 열 수 없습니다.");
            }

            foreach (var item in items.Values.Where(i => i.Media == "text/css").Take(4))
            {
                if (zip.IndexOf(item.Path) < 0) continue;
                try
                {
                    book.PreferredFont = BodyFont(Encoding.UTF8.GetString(zip.Read(item.Path, 65536, token)));
                    if (book.PreferredFont != null) break;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException) { }
            }

            string? coverId = metadata?.Descendants().Where(e => Local(e) == "meta" && Attr(e, "name") == "cover")
                .Select(e => Attr(e, "content")).FirstOrDefault();
            var cover = items.Values.FirstOrDefault(i => HasWord(i.Properties, "cover-image")) ?? items.GetValueOrDefault(coverId ?? "");
            int coverIndex = Image(cover?.Path);
            if (coverIndex >= 0) book._blocks.Add(new("cover", book.Title, [], coverIndex));
            var sections = new List<EpubSection>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in spine.Elements().Where(e => Local(e) == "itemref"))
            {
                token.ThrowIfCancellationRequested();
                if (!items.TryGetValue(Attr(entry, "idref"), out var item) || !visited.Add(item.Path) ||
                    Attr(entry, "linear") == "no" || HasWord(item.Properties, "nav")) continue;
                int first = book._blocks.Count;
                int image = Image(item.Path);
                if (image >= 0)
                    Add(new("image", "", [], image));
                else if (item.Media is "application/xhtml+xml" or "text/html" or "image/svg+xml" ||
                    Path.GetExtension(item.Path).ToLowerInvariant() is ".htm" or ".html" or ".xhtml")
                {
                    var chapter = Xml(item.Path);
                    var body = chapter.DescendantsAndSelf().FirstOrDefault(e => Local(e) == "body") ?? chapter;
                    if (book.PreferredFont == null && sections.Count == 0)
                    {
                        book.PreferredFont = BodyFont("body{" + Attr(body, "style") + "}") ??
                            chapter.Descendants().Where(n => Local(n) == "style").Take(4)
                                .Select(n => n.Value).Where(css => css.Length <= 65536).Select(BodyFont).FirstOrDefault(font => font != null);
                    }
                    new Chapter(this, item.Path).Add(body);
                }
                if (book._blocks.Count == first) continue;
                if (first == 1 && coverIndex >= 0 && book._blocks[1].Image == coverIndex)
                {
                    book._blocks.RemoveAt(1);
                    foreach (string target in book._targets.Where(p => p.Value >= first).Select(p => p.Key).ToList())
                        book._targets[target]--;
                    book._targets[item.Path] = 0;
                    if (book._blocks.Count == first) continue;
                }
                book._targets.TryAdd(item.Path, first);
                var start = book._blocks[first];
                bool plate = book._blocks.Count == first + 1 && start.Image >= 0;
                book._blocks[first] = start with { BreakBefore = true, Kind = plate ? "plate" : start.Kind };
                var heading = book._blocks.Skip(first).FirstOrDefault(b => b.Kind is "h1" or "h2" or "h3");
                sections.Add(new(heading == null ? Path.GetFileNameWithoutExtension(item.Path) : Label(heading.Text), first));
            }
            if (sections.Count == 0) throw new InvalidDataException("EPUB에 표시할 본문이 없습니다.");
            var toc = items.Values.FirstOrDefault(i => HasWord(i.Properties, "nav")) ??
                items.GetValueOrDefault(Attr(spine, "toc")) ?? items.Values.FirstOrDefault(i => i.Media == "application/x-dtbncx+xml");
            if (toc != null && zip.IndexOf(toc.Path) >= 0)
            {
                try { Navigation(toc.Path, Xml(toc.Path)); }
                catch (XmlException) { } // Malformed optional TOC: retain reading order.
            }
            if (book._contents.Count == 0) book._contents.AddRange(sections);
        }

        private void Navigation(string path, XElement xml)
        {
            var navs = xml.DescendantsAndSelf().Where(e => Local(e) == "nav");
            var nav = navs.FirstOrDefault(e => HasWord(Attr(e, "type"), "toc")) ?? navs.FirstOrDefault() ?? xml;
            foreach (var item in nav.Descendants().Where(n => Local(n) is "a" or "navpoint"))
            {
                string label, link;
                if (Local(item) == "a") { link = Attr(item, "href"); label = item.Value; }
                else
                {
                    if (item.Elements().FirstOrDefault(n => Local(n) == "content") is not { } content) continue;
                    link = Attr(content, "src");
                    label = item.Elements().FirstOrDefault(n => Local(n) == "navlabel")?.Value ?? "";
                }
                if (Resolve(path, link) is not { } target || string.IsNullOrWhiteSpace(label)) continue;
                if (!book._targets.TryGetValue(target, out int block) && !book._targets.TryGetValue(target.Split('#')[0], out block)) continue;
                if (block < book._blocks.Count) book._contents.Add(new(Label(label), block));
                if (book._contents.Count >= 4096) break;
            }
        }

        private int Image(string? path) => path != null && MediaLibrary.Classify(path) == MediaKind.Picture &&
            !MediaLibrary.IsRaw(path) ? zip.IndexOf(path) : -1;

        private sealed class Chapter(Parser owner, string path)
        {
            private readonly StringBuilder _text = new();
            private readonly List<EpubSpan> _spans = [];
            private string _kind = "p";
            private bool _center;

            public void Add(XElement body)
            {
                Visit(body, false, false, null);
                Flush();
            }

            private void Flush()
            {
                if (_text.Length == 0) return;
                var text = _text.ToString().TrimEnd();
                if (text.Length > 0) owner.Add(new(_kind, text, _spans.ToArray(), Center: _center));
                _text.Clear();
                _spans.Clear();
            }

            private void Visit(XElement node, bool bold, bool italic, string? link)
            {
                string tag = Local(node);
                if (tag is "head" or "script" or "style" or "iframe" or "object" or "embed" or "audio" or "video" or "form" or
                    "noscript" or "template" || node.Attribute("hidden") != null) return;
                bool block = tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "p" or "div" or "section" or
                    "article" or "blockquote" or "li" or "pre" or "figcaption" or "caption" or "tr" or "hr" or "figure" or "center";
                if (block) Flush();
                if (Attr(node, "id") is { Length: > 0 and <= 512 } id) owner.Anchor(path + "#" + id);
                if (tag == "br") { _text.Append('\n'); return; }
                if (tag is "img" or "image")
                {
                    Flush();
                    var src = Resolve(path, Attr(node, tag == "img" ? "src" : "href"));
                    int image = owner.Image(src);
                    string alt = Label(Attr(node, "alt"));
                    if (image >= 0) owner.Add(new("image", alt, [], image));
                    else if (alt != "") owner.Add(new("figcaption", alt, []));
                    return;
                }
                if (tag == "tr")
                {
                    var cells = node.Elements().Where(e => Local(e) is "th" or "td").ToArray();
                    string[] labels = cells.Select(e => Space().Replace(e.Value, " ").Trim()).ToArray();
                    if (cells.Length > 0)
                        owner.Add(new(cells.All(c => Local(c) == "th") ? "th" : "tr", string.Join("  ", labels), [], Cells: labels));
                    return;
                }
                if (tag == "hr") { owner.Add(new("hr", "", [])); return; }
                string old = _kind;
                bool centered = _center;
                if (block)
                {
                    if (tag is not ("div" or "section" or "article" or "figure" or "center")) _kind = tag;
                    if (HasWord(Attr(node, "class"), "caption")) _kind = "figcaption";
                    _center |= tag == "center" || Attr(node, "align") == "center" ||
                        Attr(node, "style").Replace(" ", "").Contains("text-align:center", StringComparison.OrdinalIgnoreCase);
                    if (tag == "li") _text.Append("•  ");
                }
                if (tag == "a") link = Resolve(path, Attr(node, "href"));
                bold |= tag is "b" or "strong";
                italic |= tag is "i" or "em";
                foreach (var child in node.Nodes())
                {
                    if (child is XElement element) { Visit(element, bold, italic, link); continue; }
                    if (child is not XText text) continue;
                    string value = _kind == "pre" ? text.Value : Space().Replace(text.Value, " ");
                    if (_kind != "pre" && (_text.Length == 0 || char.IsWhiteSpace(_text[^1]))) value = value.TrimStart();
                    if (value.Length == 0) continue;
                    if (bold || italic || link != null) _spans.Add(new(_text.Length, value.Length, bold, italic, link));
                    _text.Append(value);
                    if (_text.Length > 32768) Flush();
                }
                if (!block) return;
                Flush();
                _kind = old;
                _center = centered;
            }
        }

        private void Anchor(string target) => book._targets.TryAdd(target, book._blocks.Count);
        private void Add(EpubBlock block)
        {
            if (book._blocks.Count >= 60000) throw new InvalidDataException(TooLarge);
            book._blocks.Add(block);
        }
    }
}
