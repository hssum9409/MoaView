using System.Globalization;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Viewer.Web;

public static class PhotoPage
{
    public const int MaxPictures = 48;
    public const int MaxGroups = 80;
    public const int MaxHtmlBytes = 2 * 1024 * 1024;

    public static async Task<IReadOnlyList<Uri[]>> CollectAsync(Uri page, string html, CancellationToken token)
    {
        if (html.Length > MaxHtmlBytes) throw new InvalidDataException("웹 페이지가 너무 큽니다.");
        // A parser without a loader or a script engine. Extraction is separate
        // from all network requests, including images mentioned by a base tag.
        var parser = new HtmlParser(new HtmlParserOptions { IsScripting = false });
        using var document = await parser.ParseDocumentAsync(html, token).ConfigureAwait(false);
        var origin = page;
        Uri? Resolve(string? text)
        {
            text = text?.Trim();
            if (text is not { Length: > 0 and <= 8192 } || text[0] == '#' ||
                !Uri.TryCreate(origin, text, out var raw) || !WebLink.TryParse(raw.AbsoluteUri, out var target)) return null;
            return target;
        }
        if (Resolve(document.QuerySelector("base[href]")?.GetAttribute("href")) is { } baseUrl) origin = baseUrl;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var groups = new List<Uri[]>();
        void Add(IEnumerable<string?> values)
        {
            var choices = values.Take(24).Select(Resolve).OfType<Uri>().Where(u => !u.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                .DistinctBy(u => u.AbsoluteUri).Take(5).ToArray();
            if (choices.Length > 0 && seen.Add(choices[0].AbsoluteUri)) groups.Add(choices);
        }
        foreach (var image in document.QuerySelectorAll("img"))
        {
            token.ThrowIfCancellationRequested();
            if (groups.Count >= MaxGroups) break;
            if (image.HasAttribute("hidden") || image.GetAttribute("width") is "0" or "1" ||
                image.GetAttribute("height") is "0" or "1") continue;
            Add(Variants(image));
        }
        foreach (var meta in document.QuerySelectorAll("meta[content],link[rel]"))
        {
            if (groups.Count >= MaxGroups) break;
            string? key = meta.GetAttribute("property") ?? meta.GetAttribute("name") ?? meta.GetAttribute("rel");
            if (key?.ToLowerInvariant() is "og:image" or "og:image:url" or "og:image:secure_url" or "twitter:image" or "twitter:image:src" or "image_src")
                Add([meta.GetAttribute("content") ?? meta.GetAttribute("href")]);
        }
        return groups;
    }

    private static IEnumerable<string?> Variants(IElement image)
    {
        if (image.ParentElement is { LocalName: "picture" } picture)
        {
            foreach (var source in picture.Children.Where(c => c.LocalName == "source").Take(3))
                foreach (var src in Responsive(source).Take(2)) yield return src;
        }
        foreach (var src in Responsive(image).Take(2)) yield return src;
        foreach (string name in new[] { "data-original", "data-src", "data-lazy-src", "data-url", "src" })
            if (image.GetAttribute(name) is { } src) yield return src;
    }

    private static IEnumerable<string> Responsive(IElement element)
    {
        string? set = element.GetAttribute("data-srcset") ?? element.GetAttribute("srcset");
        if (string.IsNullOrWhiteSpace(set) || set.Length > 32768) return [];
        var choices = new List<(string Url, double Score)>();
        int i = 0;
        while (i < set.Length && choices.Count < 64)
        {
            while (i < set.Length && (set[i] == ',' || char.IsWhiteSpace(set[i]))) i++;
            int start = i;
            while (i < set.Length && !char.IsWhiteSpace(set[i])) i++;
            string raw = set[start..i];
            string url = raw.TrimEnd(',');
            int end = raw.EndsWith(',') ? i : set.IndexOf(',', i);
            if (end < 0) end = set.Length;
            string descriptor = set[i..end].Trim();
            double score = 1;
            if (descriptor.Length > 1 && descriptor[^1] is 'x' or 'w' &&
                double.TryParse(descriptor.AsSpan(0, descriptor.Length - 1), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out double n)) score = n;
            if (url.Length != 0 && !url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) choices.Add((url, score));
            i = end + 1;
        }
        return choices.OrderByDescending(pair => pair.Score).Select(pair => pair.Url);
    }
}
