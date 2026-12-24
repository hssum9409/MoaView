using System.Text.Json;
using Viewer.Core;

namespace Viewer.App;

internal sealed class ViewerSettings
{
    internal static readonly string DataPath = AppStorage.DataPath;
    private static string ConfigPath => Path.Combine(DataPath, "settings.json");
    public bool AlwaysOnTop { get; set; }
    public bool CompactControls { get; set; }
    public bool AutoHideFullscreen { get; set; } = true;
    public int MusicVolume { get; set; } = 30;
    public int TrackVolume { get; set; } = 30;
    public MusicRepeat MusicMode { get; set; }
    public bool Checker { get; set; } = true;
    public bool Thumbnails { get; set; }
    public bool DiskCache { get; set; }
    public bool LoopFolder { get; set; } = true;
    public bool WheelNavigates { get; set; }
    public bool AutoPlay { get; set; } = true;
    public bool RepeatVideos { get; set; } = true;
    public bool RepeatGifs { get; set; } = true;
    public bool StartMuted { get; set; } = true;
    internal const int DefaultVolume = 55;
    public int Volume { get; set; } = DefaultVolume;
    public bool Hardware { get; set; } = true;
    public int Interval { get; set; } = 5;
    public bool ShufflePhotos { get; set; }
    public bool ShuffleSlides { get; set; }
    public bool PicturesOnly { get; set; }
    public bool WaitForVideoEnd { get; set; }
    public MediaSort Sort { get; set; }
    public bool MonitorIcc { get; set; } = true;
    public bool AutoHdr { get; set; } = true;
    public Dictionary<string, string> Keys { get; set; } = [];

    public static ViewerSettings Load(out string? warning) => Load(ConfigPath, out warning);

    internal static ViewerSettings Load(string file, out string? warning)
    {
        warning = null;
        try
        {
            if (!File.Exists(file)) return new();
            if (new FileInfo(file).Length > 65536) throw new JsonException();
            var s = JsonSerializer.Deserialize<ViewerSettings>(File.ReadAllText(file)) ?? throw new JsonException();
            s.Interval = Math.Clamp(s.Interval, 1, 120);
            s.Volume = Math.Clamp(s.Volume, 0, 100);
            s.MusicVolume = Math.Clamp(s.MusicVolume, 0, 100);
            s.TrackVolume = Math.Clamp(s.TrackVolume, 0, 100);
            if (!Enum.IsDefined(s.MusicMode)) s.MusicMode = MusicRepeat.All;
            if (!Enum.IsDefined(s.Sort)) s.Sort = MediaSort.Name;
            s.Keys ??= [];
            // Preserve shortcuts in profiles created before the new commands.
            foreach (var (name, key) in new[] { ("Repeat", "L"), ("RandomPhoto", "S"), ("StepBack", "OemComma"),
                ("Slower", "OemOpenBrackets"), ("Faster", "OemCloseBrackets"),
                ("Library", "Ctrl+G"), ("NextFolder", "Ctrl+Right"), ("PreviousFolder", "Ctrl+Left"),
                ("Tools","Ctrl+K"), ("Split2","Ctrl+D2"), ("Split3","Ctrl+D3"), ("Split4","Ctrl+D4"), ("Compare","Ctrl+B"),
                ("Music","Ctrl+M"), ("PlayMusic","Ctrl+Shift+M"),
                ("Organize","Ctrl+I"), ("Collections","Ctrl+J"), ("Bookmarks","B"), ("Favorite","F"), ("Hold","P") }
                .Concat(Enumerable.Range(0, 6).Select(i => ("Stars" + i, "Shift+D" + i))))
            {
                if (s.Keys.ContainsKey(name) || !s.Keys.ContainsValue(key)) continue;
                var alternatives = Enumerable.Range(1, 12).SelectMany(i => new[] { $"Shift+F{i}", $"Ctrl+Shift+F{i}" });
                if (alternatives.FirstOrDefault(k => !s.Keys.ContainsValue(k)) is { } free)
                    s.Keys[name] = free;
            }
            return s;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = "설정을 읽지 못해 기본값으로 열었습니다.";
            return new();
        }
    }

    public bool Save()
    {
        string temp = ConfigPath + "." + Environment.ProcessId + ".tmp";
        try
        {
            Directory.CreateDirectory(DataPath);
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, ConfigPath, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
