using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

internal sealed record Registration(string? Executable, string[] Extensions, Version? FollowFrom = null);

internal readonly record struct ShellDefault(string? ProgId, string? Executable)
{
    private static readonly HashSet<string> ProgIds = FileAssociations.Formats.Select(FileAssociations.ProgId)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    public bool IsMoaView => string.Equals(ProgId, @"Applications\MoaView.exe", StringComparison.OrdinalIgnoreCase) ||
        ProgId != null && ProgIds.Contains(ProgId) ||
        string.Equals(Path.GetFileName(Executable), "MoaView.exe", StringComparison.OrdinalIgnoreCase);

    // Windows resolves the user's effective choice, including packaged and
    // Open With handlers. Reading an extension's registry default can disagree.
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint what, string extension, string? verb,
        StringBuilder output, ref uint length);

    public static ShellDefault Lookup(string extension)
    {
        string? Query(uint what)
        {
            uint size = 4096;
            var buffer = new StringBuilder((int)size);
            return AssocQueryString(0, what, extension, null, buffer, ref size) == 0 ? buffer.ToString() : null;
        }
        return new(Query(20), Query(2)); // ASSOCSTR_PROGID, ASSOCSTR_EXECUTABLE
    }
}

/// <summary>Per-user Open With and Default Apps candidates. Windows owns the user's actual defaults.</summary>
internal sealed class FileAssociations(RegistryKey user, string executable, Action refreshShell,
    Func<string, ShellDefault>? lookup = null, Version? version = null)
{
    public const string Name = "MoaView";
    public const string Capabilities = @"Software\MoaView\Capabilities";
    public const string Applications = @"Software\Classes\Applications\MoaView.exe";
    public const string RegisteredApps = @"Software\RegisteredApplications";
    public const string DefaultsUri = "ms-settings:defaultapps?registeredAppUser=MoaView";
    private const string Classes = @"Software\Classes\";
    private const string Created = "MoaViewCreatedKeys";
    private const string Owner = "MoaViewExecutable";
    private readonly record struct Slot(string Path, string Name);
    private sealed record ChangeSet(List<(Slot Slot, string? Before, string? After)> Values,
        string[] Missing, string[] Obsolete);
    private static readonly Slot Description = new(Capabilities, "ApplicationDescription");
    private const string LegacyDescription = "사진과 동영상을 한 창에서 탐색하고 재생합니다.";
    private static readonly Slot Journal = new(Capabilities, Created);
    private static readonly Slot Follow = new(Capabilities, "MoaViewFollowVersion");
    public string Executable { get; } = Path.GetFullPath(executable);
    private Version Release { get; } = version ?? typeof(FileAssociations).Assembly.GetName().Version!;
    public Action<bool> ShowSettings { get; init; } = OpenDefaults;
    public ShellDefault DefaultFor(string extension) => lookup?.Invoke(extension) ?? default;

    public static readonly string[] Pictures = MediaLibrary.Pictures.Split(';').Select(s => s[1..]).ToArray();
    public static readonly string[] Videos = MediaLibrary.Videos.Split(';').Select(s => s[1..]).ToArray();
    public static readonly string[] Raw = MediaLibrary.RawPictures.Split(';').Select(s => s[1..]).ToArray();
    public static readonly string[] Ebooks = MediaLibrary.Ebooks.Split(';').Select(s => s[1..]).ToArray();
    public static readonly string[] Audio = MediaLibrary.Audio.Split(';').Select(s => s[1..]).ToArray();
    public static readonly string[] Formats = [.. Pictures, .. Videos, .. Raw, .. Ebooks, .. Audio];

    public static FileAssociations CurrentUser() =>
        new(Registry.CurrentUser, Path.Combine(AppContext.BaseDirectory, "MoaView.exe"), NotifyWindows, ShellDefault.Lookup);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int change, uint flags, IntPtr item1, IntPtr item2);

    internal static void NotifyWindows() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

    public static void OpenDefaults(bool registered)
    {
        string uri = registered ? DefaultsUri : "ms-settings:defaultapps";
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
    }

    public static string ProgId(string extension) => Name + extension;

    // Negative indices refer to resource IDs, not list positions. Keep
    // existing registrations stable when formats are added or reordered.
    internal static int IconId(string extension)
    {
        int id = 0;
        foreach (char c in extension) id = (37 * id + c) % 30000;
        return id + 1;
    }

    private static Slot IconSlot(string ext) => new(Classes + ProgId(ext) + @"\DefaultIcon", "");
    internal static string FileIcon(string path, string ext) =>
        $"\"{Path.Combine(Path.GetDirectoryName(path)!, "MoaFileIcons.dll")}\",-{IconId(ext)}";

    private object? Get(Slot slot)
    {
        using var key = user.OpenSubKey(slot.Path);
        return key?.GetValue(slot.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    private bool Exists(string key)
    {
        using var handle = user.OpenSubKey(key);
        return handle != null;
    }

    public Registration Read()
    {
        string? location = Get(new(Capabilities, Owner)) as string;
        if (string.IsNullOrWhiteSpace(location)) return new(null, []);
        using var associations = user.OpenSubKey(Capabilities + @"\FileAssociations");
        Version.TryParse(Get(Follow) as string, out var follow);
        return new(location, Formats.Where(ext => associations?.GetValue(ext) as string == ProgId(ext)).ToArray(), follow);
    }

    private static Dictionary<Slot, string> Values(string? path, string[] formats)
    {
        Dictionary<Slot, string> plan = [];
        if (path == null) return plan;
        string icon = $"\"{path}\",0", command = $"\"{path}\" \"%1\"";
        plan[new(Capabilities, Owner)] = path;
        plan[new(Capabilities, "ApplicationName")] = Name;
        plan[Description] = "사진과 전자책을 보고 동영상과 오디오를 재생합니다.";
        plan[new(Capabilities, "ApplicationIcon")] = icon;
        plan[new(Applications, "FriendlyAppName")] = Name;
        plan[new(Applications + @"\DefaultIcon", "")] = icon;
        plan[new(Applications + @"\shell\open\command", "")] = command;
        foreach (string ext in formats)
        {
            string prog = ProgId(ext);
            string key = Classes + prog;
            string kind = Pictures.Contains(ext) ? "이미지" : Raw.Contains(ext) ? "RAW 사진" :
                Ebooks.Contains(ext) ? "전자책" : Audio.Contains(ext) ? "오디오" : "동영상";
            plan[new(key, "")] = $"{ext[1..].ToUpperInvariant()} {kind}";
            plan[IconSlot(ext)] = FileIcon(path, ext);
            plan[new(key + @"\Application", "ApplicationName")] = Name;
            plan[new(key + @"\Application", "ApplicationIcon")] = icon;
            plan[new(key + @"\shell\open\command", "")] = command;
            plan[new(Classes + ext + @"\OpenWithProgids", prog)] = "";
            plan[new(Applications + @"\SupportedTypes", ext)] = "";
            plan[new(Capabilities + @"\FileAssociations", ext)] = prog;
        }
        plan[new(RegisteredApps, Name)] = Capabilities;
        return plan;
    }

    private static HashSet<string> Paths(Dictionary<Slot, string> plan)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Slot slot in plan.Keys)
        {
            string path = slot.Path;
            while (path != "Software" && result.Add(path))
                path = path[..path.LastIndexOf('\\')];
        }
        return result;
    }

    private void Write(Slot slot, string? value)
    {
        if (value == null)
        {
            using var old = user.OpenSubKey(slot.Path, true);
            old?.DeleteValue(slot.Name, false);
            return;
        }
        using var key = user.CreateSubKey(slot.Path);
        key.SetValue(slot.Name, value, RegistryValueKind.String);
    }

    private void Prune(IEnumerable<string> candidates)
    {
        foreach (string path in candidates.OrderByDescending(p => p.Length))
        {
            using (var key = user.OpenSubKey(path))
                if (key == null || key.ValueCount != 0 || key.SubKeyCount != 0) continue;
            user.DeleteSubKey(path, false);
        }
    }

    // Only a previous explicit opt-in can authorize a launch-time change. Use
    // the same stable ProgIDs and the exact previous list, even if the old
    // folder was removed. An equal or older portable copy never claims it.
    public bool FollowNewVersion()
    {
        if (Get(Follow) == null) return false;
        return WithWriteLock(() =>
        {
            var previous = Read();
            if (previous.FollowFrom == null || Release <= previous.FollowFrom || previous.Extensions.Length == 0 ||
                previous.Executable == null || Get(Journal) is not string ||
                !Equals(Get(new(RegisteredApps, Name)), Capabilities)) return false;
            Commit(Prepare(previous.Extensions, previous, true));
            return true;
        });
    }

    public void Apply(IEnumerable<string> requested, bool? followUpdates = null) =>
        WithWriteLock(() =>
        {
            var previous = Read();
            Commit(Prepare(requested, previous, followUpdates ?? previous.FollowFrom != null));
            return true;
        });

    // Setup selections are additive. A fixed install path never opts into
    // automatic relocation when a newer portable copy happens to start.
    internal void RegisterInstallation(bool migrate, string[] additions) =>
        WithWriteLock(() =>
        {
            var previous = Read();
            if (additions.Length == 0 && (!migrate || previous.Extensions.Length == 0)) return false;
            if (!migrate && previous.Executable != null &&
                !string.Equals(previous.Executable, Executable, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("기존 모아뷰의 파일 연결을 먼저 이전해 주세요.");
            Commit(Prepare(previous.Extensions.Concat(additions), previous, false));
            return true;
        });

    // In-place installers may refresh only this copy's old stock icon.
    // Neither recreate a missing slot nor move a registration, change the
    // selected formats, follow preference, open command or Windows UserChoice.
    internal bool RefreshFileIcons(bool libraryReplaced = false) => WithWriteLock(() =>
    {
        var previous = Read();
        if (previous.Executable == null || !string.Equals(previous.Executable, Executable, StringComparison.OrdinalIgnoreCase) ||
            Get(Journal) is not string || !Equals(Get(new(RegisteredApps, Name)), Capabilities)) return false;
        var changes = new List<(Slot, string?, string?)>();
        bool usingLibrary = false;
        string stock = $"\"{previous.Executable}\",0";
        foreach (string ext in previous.Extensions)
        {
            if (!Equals(Get(new(Classes + ProgId(ext) + @"\shell\open\command", "")),
                $"\"{previous.Executable}\" \"%1\"")) continue;
            var slot = IconSlot(ext);
            string? current = Get(slot) as string;
            string fileIcon = FileIcon(previous.Executable, ext);
            if (current == stock) changes.Add((slot, stock, fileIcon));
            else if (current == fileIcon) usingLibrary = true;
        }
        if (changes.Count == 0)
        {
            // An in-place update can replace the artwork at the same DLL path
            // and resource IDs. Invalidate Explorer's cache without a write.
            if (libraryReplaced && usingLibrary) refreshShell();
            return false;
        }
        Commit(new(changes, [], []));
        return true;
    });

    internal bool RemoveInstallation() => WithWriteLock(() =>
    {
        var previous = Read();
        if (!string.Equals(previous.Executable, Executable, StringComparison.OrdinalIgnoreCase) ||
            Get(Journal) is not string || !Equals(Get(new(RegisteredApps, Name)), Capabilities)) return false;
        Commit(Prepare([], previous, false));
        return true;
    });

    private static bool WithWriteLock(Func<bool> action)
    {
        using var gate = new Mutex(false, @"Local\MoaView.FileAssociations");
        try
        {
            if (!gate.WaitOne(TimeSpan.FromSeconds(2)))
                throw new InvalidOperationException("다른 모아뷰 창에서 파일 연결을 바꾸고 있습니다. 잠시 후 다시 시도하세요.");
        }
        catch (AbandonedMutexException) { /* We now own it. Revalidate every field below. */ }
        try { return action(); }
        finally { gate.ReleaseMutex(); }
    }

    // Exercise the same conflict checks on a read-only handle without a write
    // or shell notification. This is also used to diagnose a moved copy.
    internal int CheckMigration(Registration previous) => Prepare(previous.Extensions, previous, true).Values.Count;

    private ChangeSet Prepare(IEnumerable<string> requested, Registration previous, bool followUpdates)
    {
        var selection = new HashSet<string>(requested, StringComparer.OrdinalIgnoreCase);
        string[] formats = Formats.Where(selection.Contains).ToArray();
        if (formats.Length != selection.Count) throw new ArgumentException("지원하지 않는 확장자입니다.");
        if (formats.Length > 0 && (!File.Exists(Executable) || MediaLibrary.LocalPath(Executable) == null ||
            !string.Equals(Path.GetFileName(Executable), "MoaView.exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("압축을 풀고 로컬 폴더의 MoaView.exe에서 등록해 주세요.");

        if (previous.Executable == null && formats.Length == 0) return new([], [], []);
        const string conflict = "기존 등록 정보가 다른 프로그램과 겹쳐 변경하지 않았습니다.";
        if (previous.Executable == null && (Exists(Applications) || Exists(Capabilities)))
            throw new InvalidOperationException(conflict);
        foreach (string ext in formats.Except(previous.Extensions))
            if (Exists(Classes + ProgId(ext))) throw new InvalidOperationException(conflict);

        var old = Values(previous.Executable, previous.Extensions);
        // Accept only the exact description we registered before adding audio.
        if (previous.Executable != null && Equals(Get(Description), LegacyDescription))
            old[Description] = LegacyDescription;
        // Versions through 0.10.1 used the application icon for every file.
        // Only the exact icon of that registered copy is a valid predecessor.
        foreach (var ext in previous.Extensions)
        {
            var slot = IconSlot(ext);
            string stock = $"\"{previous.Executable}\",0";
            if (Equals(Get(slot), stock)) old[slot] = stock;
        }
        var next = Values(formats.Length > 0 ? Executable : null, formats);
        if (previous.FollowFrom != null) old[Follow] = previous.FollowFrom.ToString();
        else if (Get(Follow) != null) throw new InvalidOperationException(conflict);
        if (formats.Length > 0 && followUpdates) next[Follow] = Release.ToString();
        var oldPaths = Paths(old);
        var nextPaths = Paths(next);
        var missing = nextPaths.Where(p => !Exists(p)).ToArray();
        // Remember which empty parent keys we created, including extension
        // keys shared with other apps. Never delete a pre-existing empty key.
        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (previous.Executable != null && Get(Journal) is string history)
        {
            old[Journal] = history;
            created.UnionWith(history.Split('\n').Where(oldPaths.Contains));
        }
        if (formats.Length > 0)
            next[Journal] = string.Join('\n', created.Where(nextPaths.Contains).Union(missing).Order(StringComparer.Ordinal));

        // Validate the entire selection before making the first change. Only
        // our own previous values are replaceable, even when moving the app.
        var changes = new List<(Slot Slot, string? Before, string? After)>();
        foreach (var field in old.Keys.Union(next.Keys))
        {
            object? value = Get(field);
            if (value != null && (!old.TryGetValue(field, out var known) || !Equals(value, known)))
                throw new InvalidOperationException(conflict);
            var replacement = next.GetValueOrDefault(field);
            if (!Equals(value, replacement)) changes.Add((field, value as string, replacement));
        }
        return new(changes, missing, created.Where(p => !nextPaths.Contains(p)).ToArray());
    }

    private void Commit(ChangeSet plan)
    {
        var changes = plan.Values;
        int completed = 0;
        try
        {
            foreach (var change in changes)
            {
                Write(change.Slot, change.After);
                completed++;
            }
            Prune(plan.Obsolete);
        }
        catch
        {
            for (int i = completed - 1; i >= 0; i--)
            {
                var change = changes[i];
                if (Equals(Get(change.Slot), change.After)) Write(change.Slot, change.Before);
            }
            Prune(plan.Missing);
            throw;
        }
        refreshShell();
    }
}
