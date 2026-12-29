using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using Viewer.Core;

namespace Viewer.App;

internal readonly record struct ReadingPoint(int Block, int Offset = 0) : IComparable<ReadingPoint>
{
    public int CompareTo(ReadingPoint other) =>
        Block != other.Block ? Block.CompareTo(other.Block) : Offset.CompareTo(other.Offset);
}

// Value 0 used to mean automatic for every book. Old untouched records
// adopt the format default. An explicit new Auto choice remains distinct.
internal enum PageMode { Default, Single, Double, Auto }
internal enum Paper { Auto, White, Ivory, Black }
internal enum ReadingFont { Sans, Serif, Publisher }

internal sealed record ReadingStyle
{
    public int FontSize { get; init; } = 17;
    public int Spacing { get; init; } = 170;
    public int Margin { get; init; } = 1;
    public ReadingFont Font { get; init; }
    public bool Justify { get; init; } = true;
    public bool Reverse { get; init; }
    public bool PairFromFirst { get; init; }
    public bool SeparateWide { get; init; }
    public bool Animate { get; init; } = true;
    public Paper Paper { get; init; }
    public PageMode Mode { get; init; }
    public int PdfWheelNotches { get; init; } = 2;
    public bool PdfScroll { get; init; }

    internal ReadingStyle Checked() => this with
    {
        FontSize = Math.Clamp(FontSize, 12, 36),
        Spacing = Math.Clamp(Spacing, 130, 220),
        Margin = Math.Clamp(Margin, 0, 2),
        Font = Enum.IsDefined(Font) ? Font : ReadingFont.Sans,
        Paper = Enum.IsDefined(Paper) ? Paper : Paper.Auto,
        PdfWheelNotches = PdfWheelNotches is >= 0 and <= 3 ? PdfWheelNotches : 2,
        Mode = Enum.IsDefined(Mode) ? Mode : PageMode.Default
    };
}

internal sealed class ReadingColors(Paper paper, bool text)
{
    private static SolidColorBrush Color(string rgb)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(rgb)!;
        brush.Freeze();
        return brush;
    }
    private static bool IsDark(Paper paper, bool text) => paper == Paper.Black || paper == Paper.Auto && !text;
    public bool Dark { get; } = IsDark(paper, text);
    public SolidColorBrush Page { get; } = Color(IsDark(paper, text) ? "#141618" : paper == Paper.Ivory ? "#FAF2E1" : "#FCFCFB");
    public SolidColorBrush Ink { get; } = Color(IsDark(paper, text) ? "#EEEFEF" : "#1F2626");
    public SolidColorBrush Muted { get; } = Color(IsDark(paper, text) ? "#AFB3B7" : "#697472");
    public SolidColorBrush Accent { get; } = Color(IsDark(paper, text) ? "#77E3C4" : "#007D6D");
    public SolidColorBrush Line { get; } = Color(IsDark(paper, text) ? "#3B4146" : "#CED6D2");
    public SolidColorBrush Panel { get; } = Color(IsDark(paper, text) ? "#F222262B" : "#FCFFFFFF");
    public SolidColorBrush Hover { get; } = Color(IsDark(paper, text) ? "#334B47" : "#DCF2EB");
}

// Do not store book names, text or paths. A changed file and two books from the
// same archive have separate cursors. Anchor text by block and character, not by
// page number, so a different window or font still opens at the same passage.
internal sealed class ReadingState
{
    public ReadingPoint Position { get; set; }
    public List<ReadingPoint> Marks { get; set; } = [];
    public ReadingStyle Style { get; set; } = new();
    private string? _file;

    internal static ReadingState Load(string identity, ReadingStyle defaults)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        string file = Path.Combine(AppStorage.DataPath, "Books", key + ".json");
        var fallback = new ReadingState { _file = file, Style = defaults };
        try
        {
            var info = new FileInfo(file);
            if (info.Exists && info.Length <= 128 * 1024 && !info.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                JsonSerializer.Deserialize<ReadingState>(File.ReadAllBytes(file)) is { Marks: not null, Style: not null } saved)
            {
                saved._file = file;
                saved.Style = saved.Style.Checked();
                if (saved.Style.Mode == PageMode.Default)
                    saved.Style = saved.Style with { Mode = defaults.Mode, PairFromFirst = defaults.PairFromFirst };
                saved.Marks = saved.Marks.Where(p => p.Block >= 0 && p.Offset >= 0).Distinct().Order().Take(512).ToList();
                return saved;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return fallback;
    }

    internal bool Save()
    {
        if (_file == null) return false;
        string temp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            AppStorage.RequireDirectory(AppStorage.DataPath);
            AppStorage.RequireDirectory(Path.GetDirectoryName(_file)!);
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(this));
                File.Move(temp, _file, true);
                return true;
            }
            finally { File.Delete(temp); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
