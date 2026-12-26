using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Viewer.Core;

// Decode plain text only. No browser, HTML renderer or subtitle plug-in is needed.
public sealed class SubtitleTrack
{
    public const int MaxBytes = 2 * 1024 * 1024;
    private const int MaxCues = 50000;
    private const int MaxCueText = 2048;
    private static readonly Regex Tags = new(
        @"<script\b[^>]*>.*?</script\s*>|<style\b[^>]*>.*?</style\s*>|<!--.*?-->|<br\s*/?>|</?[a-z][^<>]*>|<[0-9][0-9:.]*>",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private readonly record struct Cue(long Start, long End, string Text);
    private readonly Cue[] _cues;
    private readonly long[] _ends;
    public int Count => _cues.Length;

    private SubtitleTrack(List<Cue> cues)
    {
        _cues = cues.OrderBy(c => c.Start).ThenBy(c => c.End).ToArray();
        _ends = new long[_cues.Length];
        long end = 0;
        for (int i = 0; i < _cues.Length; i++)
            _ends[i] = end = Math.Max(end, _cues[i].End);
    }

    public static SubtitleTrack Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxBytes) throw new InvalidDataException("자막은 최대 2 MiB까지 지원합니다.");
        var cues = new List<Cue>();
        var body = new StringBuilder();
        int lines = 0;
        bool skip = false, timed = false;
        long start = 0, end = 0;
        void Finish()
        {
            if (timed && body.Length > 0)
            {
                string text = body.ToString();
                if (text.Contains('<')) text = Tags.Replace(text, m =>
                    m.Value.StartsWith("<br", StringComparison.OrdinalIgnoreCase) ? "\n" : "");
                text = WebUtility.HtmlDecode(text).Trim();
                if (text.Length > MaxCueText) text = text[..MaxCueText];
                if (text.Length > 0) cues.Add(new(start, end, text));
                if (cues.Count > MaxCues) throw new InvalidDataException("자막 구간이 너무 많습니다.");
            }
            body.Clear();
            lines = 0;
            timed = skip = false;
        }
        foreach (var raw in Decode(data).AsSpan().EnumerateLines())
        {
            var line = raw.Trim();
            if (line.IsEmpty) { Finish(); continue; }
            if (skip) continue;
            if (timed)
            {
                if (body.Length < 16384)
                {
                    if (body.Length > 0) body.Append('\n');
                    body.Append(line[..Math.Min(16384 - body.Length, line.Length)]);
                }
                continue;
            }
            // A cue can start with one optional line containing its identifier.
            if (++lines > 2 || line.StartsWith("WEBVTT") || line.StartsWith("NOTE") ||
                line.SequenceEqual("STYLE") || line.SequenceEqual("REGION")) { skip = true; continue; }
            int arrow = line.IndexOf("-->");
            if (arrow < 0) continue;
            var right = line[(arrow + 3)..].TrimStart();
            int settings = right.IndexOfAny(' ', '\t');
            if (settings >= 0) right = right[..settings];
            timed = Timestamp(line[..arrow].TrimEnd(), out start) && Timestamp(right, out end) && start < end;
            skip = !timed;
        }
        Finish();
        return new(cues);
    }

    private static string Decode(byte[] data)
    {
        var bytes = data.AsSpan();
        if (bytes.StartsWith(Encoding.Unicode.Preamble)) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.StartsWith(Encoding.BigEndianUnicode.Preamble)) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) return Encoding.UTF8.GetString(bytes[3..]);
        try { return new UTF8Encoding(false, true).GetString(data); }
        catch (DecoderFallbackException) { return (CodePagesEncodingProvider.Instance.GetEncoding(949) ?? Encoding.UTF8).GetString(data); }
    }

    private static bool Timestamp(ReadOnlySpan<char> s, out long result)
    {
        result = 0;
        if (s.Length is < 9 or > 15 || s[^4] is not (',' or '.') || s[^7] != ':') return false;
        static int Number(ReadOnlySpan<char> part)
        {
            int n = 0;
            foreach (char c in part)
            {
                if (!char.IsAsciiDigit(c)) return -1;
                n = n * 10 + (c - '0');
            }
            return n;
        }
        int h = 0, m = Number(s[^9..^7]), sec = Number(s[^6..^4]), ms = Number(s[^3..]);
        if (s.Length > 9)
        {
            if (s.Length < 11 || s[^10] != ':') return false;
            h = Number(s[..^10]);
        }
        if (h < 0 || (uint)m > 59 || (uint)sec > 59 || ms < 0) return false;
        result = ((h * 60L + m) * 60 + sec) * 1000 + ms;
        return true;
    }

    // Binary search works in both seek directions. Prefix maximum end times
    // retain a long cue underneath a shorter one that has already ended.
    public string TextAt(long milliseconds)
    {
        int lo = 0, hi = _cues.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_cues[mid].Start <= milliseconds) lo = mid + 1;
            else hi = mid;
        }
        Span<int> active = stackalloc int[16];
        int count = 0;
        for (int i = lo - 1; i >= 0 && _ends[i] > milliseconds && count < active.Length; i--)
            if (_cues[i].End > milliseconds) active[count++] = i;
        if (count == 0) return "";
        if (count == 1) return _cues[active[0]].Text;
        var text = new StringBuilder();
        while (count > 0 && text.Length < 4096)
        {
            if (text.Length > 0) text.Append('\n');
            text.Append(_cues[active[--count]].Text);
        }
        return text.ToString(0, Math.Min(text.Length, 4096));
    }
}
