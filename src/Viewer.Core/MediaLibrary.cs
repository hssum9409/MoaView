namespace Viewer.Core;

public enum MediaKind { Unknown, Picture, Video, Audio }
public enum MediaSort { Name, NameDescending, Newest, Oldest, Biggest, Smallest }

public static class MediaLibrary
{
    public const string Pictures = "*.jpg;*.jpeg;*.jpe;*.jfif;*.png;*.apng;*.bmp;*.ico;*.tif;*.tiff;*.gif;*.webp;*.avif;*.avifs;*.heic;*.heif";
    public const string RawPictures = "*.3fr;*.3pr;*.ari;*.arq;*.arw;*.bay;*.bmq;*.cam;*.cap;*.cine;*.cr2;*.cr3;*.craw;*.crw;*.cs1;*.dc2;*.dcr;*.dcs;*.dng;*.drf;*.eip;*.erf;*.fff;*.gpr;*.ia;*.iiq;*.k25;*.kc2;*.kdc;*.lfp;*.lfr;*.lri;*.mdc;*.mef;*.mfw;*.mos;*.mrw;*.nef;*.nrw;*.obm;*.orf;*.ori;*.pef;*.ptx;*.pxn;*.qtk;*.raf;*.raw;*.rdc;*.rw1;*.rw2;*.rwl;*.rwz;*.sr2;*.srf;*.srw;*.sti;*.x3f";
    public const string AllPictures = Pictures + ";" + RawPictures;
    public const string Videos = "*.mp4;*.m4v;*.mov;*.mkv;*.webm;*.avi;*.wmv;*.mpg;*.mpeg;*.ts;*.m2ts";
    public const string Audio = "*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.aiff;*.aif";
    public const string Ebooks = "*.epub;*.pdf";
    public const string AllMedia = AllPictures + ";" + Videos + ";" + Audio;
    private static readonly HashSet<string> BookFormats = Extensions(Ebooks);
    public static bool IsEbook(string file) => BookFormats.Contains(Path.GetExtension(file));
    public const string Filter = "사진, 동영상 및 음악|" + AllMedia +
        "|사진|" + AllPictures + "|카메라 RAW|" + RawPictures + "|동영상|" + Videos +
        "|음악|" + Audio + "|모든 파일|*.*";
    private static readonly HashSet<string> ImageFormats = Extensions(AllPictures);
    private static readonly HashSet<string> RawFormats = Extensions(RawPictures);
    public static bool IsRaw(string file) => RawFormats.Contains(Path.GetExtension(file));
    private static readonly HashSet<string> VideoFormats = Extensions(Videos);
    private static readonly HashSet<string> AudioFormats = Extensions(Audio);
    private static HashSet<string> Extensions(string filter) =>
        new(filter.Split(';').Select(x => x[1..]), StringComparer.OrdinalIgnoreCase);

    public static MediaKind Classify(string file) => Classify(file.AsSpan());

    internal static MediaKind Classify(ReadOnlySpan<char> file)
    {
        var ext = Path.GetExtension(file);
        return ImageFormats.GetAlternateLookup<ReadOnlySpan<char>>().Contains(ext) ? MediaKind.Picture :
            VideoFormats.GetAlternateLookup<ReadOnlySpan<char>>().Contains(ext) ? MediaKind.Video :
            AudioFormats.GetAlternateLookup<ReadOnlySpan<char>>().Contains(ext) ? MediaKind.Audio : MediaKind.Unknown;
    }

    // Opening a song visits its album. Opening a photo must not start playing
    // the music files that happen to share a folder with it.
    public static bool IsCandidate(ReadOnlySpan<char> file, bool audioOnly) => Classify(file) switch
    {
        MediaKind.Audio => audioOnly,
        MediaKind.Picture or MediaKind.Video => !audioOnly,
        _ => false
    };

    public static string[] Sort(IEnumerable<string> paths)
    {
        // A folder is a navigation unit. Do not merge identical file names
        // from different folders into one globally sorted stream.
        return paths.Where(p => IsCandidate(p, false))
            .GroupBy(p => Path.GetDirectoryName(p), StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.Order(Names)).ToArray();
    }

    internal static readonly IComparer<string> Names = Comparer<string>.Create(CompareNames);

    public static string? LocalPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith(@"\\") || value.StartsWith("//") ||
            value.Contains("://") || value.AsSpan(Math.Min(value.Length, 2)).Contains(':')) return null;
        try
        {
            string path = Path.GetFullPath(value);
            if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':') return null;
            return new DriveInfo(path[..3]).DriveType == DriveType.Network ? null : path;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { return null; }
    }

    // Compare significant digit runs by length, so arbitrarily long numbers stay sortable.
    private static int CompareNames(string left, string right) =>
        CompareNames(left, right, -1);

    internal static int CompareNames(string left, string right, int nameStart)
    {
        var a = nameStart < 0 ? Path.GetFileName(left.AsSpan()) : left.AsSpan(nameStart);
        var b = nameStart < 0 ? Path.GetFileName(right.AsSpan()) : right.AsSpan(nameStart);
        int order = CompareNatural(a, b);
        return order != 0 ? order : string.CompareOrdinal(left, right);
    }

    internal static int CompareNatural(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int i = a.CommonPrefixLength(b);
        // Once the two numbers have the same number of leading zeros, the
        // longer run wins. For equal lengths we already know the first mismatch.
        if (i < a.Length && i < b.Length && char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[i]) &&
            ((a[i] != '0' && b[i] != '0') || (i > 0 && a[i - 1] is >= '1' and <= '9')))
        {
            int k = i + 1;
            while (k < a.Length && k < b.Length && char.IsAsciiDigit(a[k]) && char.IsAsciiDigit(b[k])) k++;
            if (k < a.Length && char.IsAsciiDigit(a[k])) return 1;
            if (k < b.Length && char.IsAsciiDigit(b[k])) return -1;
            return a[i] - b[i];
        }

        // A shared prefix can also end inside a zero-padded number. Compare
        // the complete run to defer zero-count ties until the rest is equal.
        if ((i < a.Length && char.IsAsciiDigit(a[i])) || (i < b.Length && char.IsAsciiDigit(b[i])))
            while (i > 0 && char.IsAsciiDigit(a[i - 1])) i--;
        int j = i, tie = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int startA = i, startB = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var na = a[startA..i].TrimStart('0');
                var nb = b[startB..j].TrimStart('0');
                int order = na.Length.CompareTo(nb.Length);
                if (order == 0) order = na.SequenceCompareTo(nb);
                if (order != 0) return order;
                if (tie == 0) tie = (i - startA).CompareTo(j - startB);
            }
            else
            {
                int order = char.ToUpperInvariant(a[i++]).CompareTo(char.ToUpperInvariant(b[j++]));
                if (order != 0) return order;
            }
        }
        int rest = (a.Length - i).CompareTo(b.Length - j);
        return rest != 0 ? rest : tie;
    }
}

// Lives on the UI dispatcher. Check again when dispatching background results.
public sealed class Selection
{
    private long _current;
    private int _bestWidth;
    public long Next() { _bestWidth = 0; return ++_current; }
    public bool IsCurrent(long sequence) => sequence == _current;
    public bool Accepts(long sequence, int pixelWidth)
    {
        if (!IsCurrent(sequence) || pixelWidth < _bestWidth) return false;
        _bestWidth = pixelWidth;
        return true;
    }
}
