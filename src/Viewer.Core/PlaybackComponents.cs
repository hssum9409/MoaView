using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;

namespace Viewer.Core;

// The public application does not distribute a video codec package.
// Only an explicit choice in the setup wizard or Settings downloads these two upstream archives.
public static class PlaybackComponents
{
#if MOAVIEW_PUBLIC
    public static bool PublicBuild => true;
#else
    public static bool PublicBuild => false;
#endif
    private const string Version = "video-3.0.24-945159fc5b-v1";
    private const string Ffmpeg = "ffmpeg-n8.1.3-1018-g945159fc5b-win64-lgpl-shared-8.1";
    private static readonly string Root = Path.Combine(AppStorage.DataPath, "Playback");
    private static readonly string Folder = Path.Combine(Root, Version);
    private static readonly string Disabled = Path.Combine(Root, "windows-only");
    private static readonly Lazy<bool> Extension = new(() => Enabled && VerifyInstallation());
    private static readonly string[] Bridges = ["MoaView.FrameReader.exe", "MoaHeif.dll", "heif.dll"];
    private static readonly Lazy<Dictionary<string, string>> Files = new(ReadList);
    public static bool Installed => Directory.Exists(Folder);
    public static bool Enabled => Installed && !File.Exists(Disabled);
    public static bool Windows => PublicBuild && !Extension.Value;
    public static string VlcDirectory => PublicBuild ? Path.Combine(Folder, "vlc") :
        Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64");
    public static string CodecDirectory => Path.Combine(Folder, "ffmpeg");
    public static string Reader => Path.Combine(PublicBuild && !Windows ? CodecDirectory :
        Path.Combine(AppContext.BaseDirectory, "frames"), "MoaView.FrameReader.exe");

    internal sealed record Package(string Group, string Address, long Length, string Digest, string Prefix);
    internal static readonly Package[] Packages =
    [
        new("vlc", "https://api.nuget.org/v3-flatcontainer/videolan.libvlc.windows/3.0.24/videolan.libvlc.windows.3.0.24.nupkg",
            145225266, "3da3f37ee2b2b10e5c788d830a3b513658c36521ea1b0f966ed86eb69f41ef3c", "build/x64/"),
        new("ffmpeg", "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-11-30-12-45/" + Ffmpeg + ".zip",
            81589449, "ee25bbe9f737686b2184ff119cada3f3db3371e73d9a5839c63feaee84537d4e", Ffmpeg + "/")
    ];

    private static Dictionary<string, string> ReadList()
    {
        using var input = typeof(PlaybackComponents).Assembly.GetManifestResourceStream("PlaybackFiles")!;
        using var reader = new StreamReader(input);
        Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is string line)
        {
            if (line.Length <= 66) throw new InvalidDataException("잘못된 미디어 구성 파일 목록입니다.");
            string path = line[66..];
            if (line[64..66] != "  " || !line[..64].All(char.IsAsciiHexDigit) ||
                path.Split('/').Any(s => s is "." or ".." or "" || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                !Packages.Any(p => path.StartsWith(p.Group + "/", StringComparison.Ordinal)))
                throw new InvalidDataException("잘못된 미디어 구성 파일 목록입니다.");
            files.Add(path, line[..64]);
        }
        if (files.Count != 160) throw new InvalidDataException("미디어 구성 파일 목록이 누락되었습니다.");
        return files;
    }

    internal static bool VerifiedFile(string path, string digest)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file)).Equals(digest, StringComparison.OrdinalIgnoreCase);
    }

    private static bool VerifyInstallation()
    {
        try
        {
            return !File.GetAttributes(AppStorage.DataPath).HasFlag(FileAttributes.ReparsePoint)
                && !File.GetAttributes(Root).HasFlag(FileAttributes.ReparsePoint) && Verify(Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // Trust only the entries selected at build time. Do not load any extra DLL,
    // VLC plugin cache, symlink or nested plugin directory left in user data.
    internal static bool Verify(string folder) => Verify(folder, replacingBridges: false);

    private static bool Verify(string folder, bool replacingBridges)
    {
        try
        {
            var files = Files.Value;
            var expected = files.Keys.Concat(Bridges.Select(b => "ffmpeg/" + b)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.TryPop(out var current))
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return false;
                foreach (var entry in Directory.EnumerateFileSystemEntries(current))
                {
                    var attributes = File.GetAttributes(entry);
                    if (attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
                    string name = Path.GetRelativePath(folder, entry).Replace('\\', '/');
                    if (attributes.HasFlag(FileAttributes.Directory))
                    {
                        if (!files.Keys.Any(p => p.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase))) return false;
                        pending.Push(entry);
                        continue;
                    }
                    if (!expected.Remove(name)) return false;
                    if (!files.TryGetValue(name, out var hash))
                    {
                        // Imports and upgrades replace these three files from the current app.
                        if (replacingBridges) continue;
                        using var bridge = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "extensions", Path.GetFileName(name)));
                        hash = Convert.ToHexString(SHA256.HashData(bridge));
                    }
                    if (!VerifiedFile(entry, hash)) return false;
                }
            }
            return expected.Count == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { return false; }
    }

    // Copy only known upstream files into a fresh import. The native bridge DLLs/executable
    // always come from this release, never from the user's old portable directory.
    public static bool Import(string data, string stage)
    {
        string playback = Path.Combine(data, "Playback");
        string source = Path.Combine(playback, Version);
        if (!Directory.Exists(source)) return false;
        if (File.GetAttributes(playback).HasFlag(FileAttributes.ReparsePoint) ||
            !Verify(source, replacingBridges: true))
            throw new InvalidDataException("포터블 미디어 확장 파일을 확인하지 못했습니다.");
        string destination = Path.Combine(stage, "Playback", Version);
        foreach (string name in Files.Value.Keys)
        {
            string output = Path.Combine(destination, name);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.Copy(Path.Combine(source, name), output);
        }
        CopyBridges(destination);
        if (!Verify(destination)) throw new InvalidDataException("복사된 미디어 확장 파일을 확인하지 못했습니다.");
        if (File.Exists(Path.Combine(playback, "windows-only")))
            File.WriteAllText(Path.Combine(stage, "Playback", "windows-only"), "Use Windows media components after restart.");
        return true;
    }

    private static void CopyBridges(string destination)
    {
        foreach (var name in Bridges)
            File.Copy(Path.Combine(AppContext.BaseDirectory, "extensions", name), Path.Combine(destination, "ffmpeg", name));
    }

    public static bool RefreshBridges()
    {
        if (!Installed || VerifyInstallation()) return true;
        if (File.GetAttributes(AppStorage.DataPath).HasFlag(FileAttributes.ReparsePoint) ||
            File.GetAttributes(Root).HasFlag(FileAttributes.ReparsePoint) ||
            !Verify(Folder, replacingBridges: true)) return false;
        // The installer only invokes this while the installed viewer is closed.
        // Replace each file atomically. A failed repair still falls back to Windows.
        foreach (string name in Bridges)
        {
            string temp = Path.Combine(Root, Guid.NewGuid().ToString("N"));
            try
            {
                File.Copy(Path.Combine(AppContext.BaseDirectory, "extensions", name), temp);
                File.Move(temp, Path.Combine(CodecDirectory, name), overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        return VerifyInstallation();
    }

    internal static async Task ExtractAsync(Package package, string archive, string stage, CancellationToken token)
    {
        await using var source = File.OpenRead(archive);
        if (source.Length != package.Length ||
            !Convert.ToHexString(await SHA256.HashDataAsync(source, token)).Equals(package.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("다운로드한 미디어 구성 요소의 무결성을 확인할 수 없습니다.");
        source.Position = 0;
        using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var (path, digest) in Files.Value)
        {
            token.ThrowIfCancellationRequested();
            if (!path.StartsWith(package.Group + "/", StringComparison.Ordinal)) continue;
            var name = path[(package.Group.Length + 1)..];
            var key = package.Prefix + (package.Group == "ffmpeg" && name != "LICENSE.txt" ? "bin/" : "") + name;
            var entry = zip.GetEntry(key);
            if (entry == null || entry.Length is <= 0 or > 128 * 1024 * 1024)
                throw new InvalidDataException("미디어 구성 파일을 찾을 수 없습니다.");
            var output = Path.Combine(stage, path);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            await using (var input = entry.Open())
            await using (var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(target, token);
            if (!VerifiedFile(output, digest)) throw new InvalidDataException("미디어 구성 파일이 변경되었습니다.");
        }
    }

    internal static bool AllowedRedirect(Uri uri) =>
        uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.IdnHost is "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "globalcdn.nuget.org";

    private static async Task DownloadAsync(HttpClient http, Package package, string file, long offset,
        IProgress<int> progress, CancellationToken token)
    {
        var address = new Uri(package.Address);
        for (int redirects = 0; redirects < 4; ++redirects)
        {
            using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                if (response.Headers.Location is not { } next || !AllowedRedirect(next)) break;
                address = next;
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK ||
                response.Content.Headers.ContentLength is long length && length != package.Length) break;
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            var buffer = new byte[81920];
            long received = 0;
            long total = Packages.Sum(p => p.Length);
            int last = -1;
            while (await input.ReadAsync(buffer, token) is var read && read > 0)
            {
                received += read;
                if (received > package.Length) throw new InvalidDataException("예상 파일 크기를 초과했습니다.");
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                int percent = (int)((offset + received) * 99 / total);
                if (percent != last) progress.Report(last = percent);
            }
            if (received == package.Length) return;
            break;
        }
        throw new IOException("공급자의 다운로드 응답을 확인할 수 없습니다.");
    }

    public static Task InstallAsync(IProgress<int> progress, CancellationToken token) => Task.Run(async () =>
    {
        if (!PublicBuild) throw new InvalidOperationException();
        AppStorage.RequireDirectory(AppStorage.DataPath);
        AppStorage.RequireDirectory(Root);
        if (Installed)
        {
            if (!Verify(Folder)) throw new InvalidDataException("구성 파일이 변경되었습니다. 앱을 닫고 데이터 폴더의 Playback을 다른 곳으로 옮긴 뒤 다시 시도하세요.");
        }
        else
        {
            string stage = Path.Combine(Root, "install-" + Guid.NewGuid().ToString("N"));
            AppStorage.RequireDirectory(stage);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(15));
                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
                long offset = 0;
                foreach (var package in Packages)
                {
                    var file = Path.Combine(stage, package.Group + ".zip");
                    await DownloadAsync(http, package, file, offset, progress, timeout.Token);
                    await ExtractAsync(package, file, stage, timeout.Token);
                    File.Delete(file);
                    offset += package.Length;
                }
                CopyBridges(stage);
                if (!Verify(stage)) throw new InvalidDataException("미디어 구성 요소 검증에 실패했습니다.");
                token.ThrowIfCancellationRequested();
                Directory.Move(stage, Folder);
            }
            finally
            {
                if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
            }
        }
        token.ThrowIfCancellationRequested();
        File.Delete(Disabled);
        progress.Report(100);
    }, token);

    public static void UseWindows()
    {
        if (!PublicBuild || !Installed) return;
        AppStorage.RequireDirectory(AppStorage.DataPath);
        AppStorage.RequireDirectory(Root);
        if (!File.Exists(Disabled)) File.WriteAllText(Disabled, "Use Windows media components after restart.");
    }
}
