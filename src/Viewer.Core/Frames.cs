namespace Viewer.Core;

public enum RawRendering { None, Embedded, Developed, PreviewOnly, Reduced }

public sealed record PictureInfo(string Format, int Width, int Height, int Count = 1, int Plays = 1,
    int Depth = 8, string? Camera = null, string? Date = null, string? Details = null, string? Location = null,
    string? Color = null, int Transfer = 0)
{
    public RawRendering Raw { get; init; }
    public string DisplayFormat => Raw switch
    {
        RawRendering.Embedded => Format + " · 내장 미리보기",
        RawRendering.Developed when Format == "CAM" => "CAM · 카메라 원본",
        RawRendering.Developed when Format is "LFR" or "LFP" => Format + " · 센서 원본",
        RawRendering.Developed when Format == "LRI" => "LRI · 단일 센서",
        RawRendering.Developed when Format == "ARI" => "ARI · 근사 색상",
        RawRendering.Developed => Format + " · RAW 현상",
        RawRendering.Reduced => Format + " · RAW ½ 현상",
        RawRendering.PreviewOnly => Format + " · 미리보기만",
        _ => Format
    };
    public bool Animated => Count > 1 && Format is not ("TIFF" or "PDF");
    public bool AnimatedGif => Animated && Format == "GIF";
    public int PlaybackLimit(bool repeatGif) => AnimatedGif ? (repeatGif ? 0 : 1) : Plays;
    public bool Hdr => Transfer is 16 or 18;
}

public sealed record Frame(PictureInfo Info, int Width, int Height, int DelayMs, byte[] Pixels, byte[]? ScRgb = null);

public static class PixelLimits
{
    public const int MaxRawBytes = 512 * 1024 * 1024;
    public const int MaxBytes = 256 * 1024 * 1024;
    public const int MaxDimension = 64000;
    public const int MaxPixels = 100_000_000;
    public const int MaxFrames = 12000;
    public const int MaxHdrPixels = 32 * 1024 * 1024;
    public static int Length(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension || (long)width * height > MaxPixels)
            throw new InvalidDataException("표시 가능한 이미지 크기를 초과했습니다.");
        return checked(width * height * 4);
    }
}
