namespace Viewer.Core;

public enum MediaKind { Unknown, Picture, Video }
public enum MediaSort { Name, NameDescending, Newest, Oldest, Biggest, Smallest }

public static class MediaLibrary
{
    public const string Pictures = "*.jpg;*.jpeg;*.jpe;*.jfif;*.png;*.apng;*.bmp;*.ico;*.tif;*.tiff;*.gif;*.webp;*.avif;*.avifs;*.heic;*.heif";
    public const string RawPictures = "*.3fr;*.3pr;*.ari;*.arq;*.arw;*.bay;*.bmq;*.cam;*.cap;*.cine;*.cr2;*.cr3;*.craw;*.crw;*.cs1;*.dc2;*.dcr;*.dcs;*.dng;*.drf;*.eip;*.erf;*.fff;*.gpr;*.ia;*.iiq;*.k25;*.kc2;*.kdc;*.lfp;*.lfr;*.lri;*.mdc;*.mef;*.mfw;*.mos;*.mrw;*.nef;*.nrw;*.obm;*.orf;*.ori;*.pef;*.ptx;*.pxn;*.qtk;*.raf;*.raw;*.rdc;*.rw1;*.rw2;*.rwl;*.rwz;*.sr2;*.srf;*.srw;*.sti;*.x3f";
    public const string AllPictures = Pictures + ";" + RawPictures;
    public const string Videos = "*.mp4;*.m4v;*.mov;*.mkv;*.webm;*.avi;*.wmv;*.mpg;*.mpeg;*.ts;*.m2ts";
    public const string Filter = "사진 및 동영상|" + AllPictures + ";" + Videos +
        "|사진|" + AllPictures + "|카메라 RAW|" + RawPictures + "|동영상|" + Videos + "|모든 파일|*.*";
    private static readonly HashSet<string> ImageFormats = Extensions(AllPictures);
    private static readonly HashSet<string> RawFormats = Extensions(RawPictures);
    public static bool IsRaw(string file) => RawFormats.Contains(Path.GetExtension(file));
    private static readonly HashSet<string> VideoFormats = Extensions(Videos);
    private static HashSet<string> Extensions(string filter) =>
        new(filter.Split(';').Select(x => x[1..]), StringComparer.OrdinalIgnoreCase);

    public static MediaKind Classify(string file)
    {
        var ext = Path.GetExtension(file);
        return ImageFormats.Contains(ext) ? MediaKind.Picture :
            VideoFormats.Contains(ext) ? MediaKind.Video : MediaKind.Unknown;
    }

    public static string[] Sort(IEnumerable<string> paths)
    {
        // A folder is a navigation unit. Do not merge identical file names
        // from different folders into one globally sorted stream.
        return paths.Where(p => Classify(p) != MediaKind.Unknown)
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
    private static int CompareNames(string left, string right)
    {
        var a = Path.GetFileName(left.AsSpan());
        var b = Path.GetFileName(right.AsSpan());
        int i = 0, j = 0, tie = 0;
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
        return rest != 0 ? rest : tie != 0 ? tie : string.CompareOrdinal(left, right);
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
