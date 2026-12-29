using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Viewer.Core;

namespace Viewer.App;

internal enum MediaArrowMode { Auto, Seek, Files }

internal sealed class ViewerSettings
{
    private const int MaxSettingsBytes = 65536;
    // Recognize the UTF-8 BOM here so StreamReader keeps the throwing decoder for BOM files too.
    private static readonly UTF8Encoding StrictUtf8 = new(true, true);
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    internal static readonly string DataPath = AppStorage.DataPath;
    private static string ConfigPath => Path.Combine(DataPath, "settings.json");
    public bool AlwaysOnTop { get; set; }
    public bool CompactControls { get; set; }
    public bool AutoHideFullscreen { get; set; } = true;
    public int MusicVolume { get; set; } = 30;
    public int TrackVolume { get; set; } = 30;
    internal static readonly int[] SeekChoices = [3, 5, 10, 15, 30, 60];
    internal static readonly int[] FineSeekChoices = [1, 3, 5, 10];
    internal static readonly int[] VolumeChoices = [1, 2, 5, 10];
    public MediaArrowMode MediaArrows { get; set; }
    public int SeekSeconds { get; set; } = 10;
    public int FineSeekSeconds { get; set; } = 5;
    public int VolumeStep { get; set; } = 5;
    public MusicRepeat MusicMode { get; set; }
    public bool Checker { get; set; } = true;
    public bool Thumbnails { get; set; }
    public bool DiskCache { get; set; }
    private bool _wrapChanged;
    public bool LoopFolder
    {
        get;
        set { _wrapChanged |= field != value; field = value; }
    } = true;
    public bool LoopFolderDefaultApplied { get; set; }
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

    private static ViewerSettings Defaults() => new() { LoopFolderDefaultApplied = true };
    public static ViewerSettings Load(out string? warning) => Load(ConfigPath, out warning, persistUpgrade: true);

    // PortableImport reads an external profile and serializes the result into its own staging folder.
    internal static ViewerSettings Load(string file, out string? warning, bool persistUpgrade = false)
    {
        warning = null;
        try
        {
            if (!File.Exists(file)) return Defaults();
            if (new FileInfo(file).Length > MaxSettingsBytes) throw new JsonException();
            string json = File.ReadAllText(file, StrictUtf8);
            var s = JsonSerializer.Deserialize<ViewerSettings>(json) ?? throw new JsonException();
            s.Interval = Math.Clamp(s.Interval, 1, 120);
            s.Volume = Math.Clamp(s.Volume, 0, 100);
            s.MusicVolume = Math.Clamp(s.MusicVolume, 0, 100);
            s.TrackVolume = Math.Clamp(s.TrackVolume, 0, 100);
            if (!Enum.IsDefined(s.MediaArrows)) s.MediaArrows = MediaArrowMode.Auto;
            if (!SeekChoices.Contains(s.SeekSeconds)) s.SeekSeconds = 10;
            if (!FineSeekChoices.Contains(s.FineSeekSeconds)) s.FineSeekSeconds = 5;
            if (!VolumeChoices.Contains(s.VolumeStep)) s.VolumeStep = 5;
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
            // 0.9.1 resets even an explicit legacy opt-out. Later choices belong to the user.
            if (!s.LoopFolderDefaultApplied)
            {
                s.LoopFolderDefaultApplied = true;
                if (!s.LoopFolder)
                {
                    s.LoopFolder = true;
                    if (persistUpgrade && !SaveWrapUpgrade(file, json))
                        warning = "‘마지막에서 처음으로’를 켰지만 설정 파일에 저장하지 못했습니다.";
                }
            }
            s._wrapChanged = false;
            return s;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException)
        {
            warning = "설정을 읽지 못해 기본값으로 열었습니다.";
            return Defaults();
        }
    }

    private static bool SaveWrapUpgrade(string file, string original)
    {
        // Preserve unrelated and unrecognized settings on an automatic upgrade.
        try
        {
            var profile = JsonNode.Parse(original)!.AsObject();
            profile[nameof(LoopFolder)] = true;
            profile[nameof(LoopFolderDefaultApplied)] = true;
            return Write(file, () => profile.ToJsonString(), original);
        }
        catch (ArgumentException) { return false; } // Ambiguous duplicate JSON keys.
    }

    public bool Save() => Save(ConfigPath);

    internal bool Save(string file)
    {
        bool saved = Write(file, () =>
        {
            // A different window may have toggled wrapping while this one was open.
            var profile = JsonSerializer.SerializeToNode(this)!;
            if (!_wrapChanged && File.Exists(file))
            {
                var latest = Load(file, out var warning);
                if (warning == null) profile[nameof(LoopFolder)] = latest.LoopFolder;
            }
            return profile.ToJsonString(Indented);
        });
        if (saved) _wrapChanged = false;
        return saved;
    }

    private static bool Write(string file, Func<string> contents, string? original = null)
    {
        try
        {
            using var gate = new Mutex(false, @"Local\MoaView.Settings");
            try { if (!gate.WaitOne(TimeSpan.FromSeconds(1))) return false; }
            catch (AbandonedMutexException) { /* The previous writer exited. Read the current file again. */ }
            try { return Replace(file, contents(), original); }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException or WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    private static bool Replace(string file, string json, string? original)
    {
        string? temp = null;
        try
        {
            if (StrictUtf8.GetByteCount(json) > MaxSettingsBytes) return false;
            string directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
            if (original == null) Directory.CreateDirectory(directory);
            else if (((File.GetAttributes(file) | File.GetAttributes(directory)) & FileAttributes.ReparsePoint) != 0)
                return false;
            temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, json);
            if (original != null && File.ReadAllText(file, StrictUtf8) != original) return false;
            File.Move(temp, file, true);
            temp = null;
            return true;
        }
        finally
        {
            try { if (temp != null) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
