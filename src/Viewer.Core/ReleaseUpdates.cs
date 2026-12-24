using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Viewer.Core;

/// <summary>Only the stable release of this repository is eligible. No tokens or device identifiers.</summary>
public sealed class ReleaseUpdates : IDisposable
{
    public const string Releases = "https://github.com/hssum9409/MoaView/releases";
    internal const string Latest = "https://api.github.com/repos/hssum9409/MoaView/releases/latest";
    public static string Cache => Path.Combine(Path.GetTempPath(), "MoaView");
    internal sealed record Asset(string Name, string Url, long Size, string Digest);
    private readonly HttpClient _client;

    public ReleaseUpdates() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { }

    internal ReleaseUpdates(HttpMessageHandler handler)
    {
        _client = new(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("MoaView-UpdateCheck");
    }

    public void Dispose() => _client.Dispose();

    public sealed class Release
    {
        internal Release(Version version, Asset? setup, Asset? sums)
        {
            Version = version;
            Setup = setup;
            Sums = sums;
        }

        public Version Version { get; }
        public string Page => $"{Releases}/tag/v{Version}";
        public bool CanInstall => Setup != null && Sums != null;
        public long Size => Setup?.Size ?? 0;
        internal Asset? Setup { get; }
        internal Asset? Sums { get; }

        // Keep a read lock through Process.Start so the verified file cannot be replaced.
        public FileStream OpenVerified(string file)
        {
            var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (Setup == null || Path.GetFileName(file) != Setup.Name || stream.Length != Setup.Size ||
                    File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint) ||
                    !Convert.ToHexString(SHA256.HashData(stream)).Equals(Setup.Digest, StringComparison.OrdinalIgnoreCase))
                    throw InvalidRelease();
                stream.Position = 0;
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }
    }

    private static InvalidDataException InvalidRelease() =>
        new("공식 릴리스 정보 또는 설치 파일의 무결성을 확인하지 못했습니다.");

    public sealed class VerifiedSetup : IDisposable
    {
        private readonly FileStream _file;
        private bool _started;

        internal VerifiedSetup(Release release, string path)
        {
            _file = release.OpenVerified(path);
            try
            {
                // Older installers ignore the portable switch. Never let them
                // silently convert a portable viewer into a registered installation.
                var info = FileVersionInfo.GetVersionInfo(path);
                if (info.FileDescription?.TrimEnd(' ') != "MoaView Setup (Update v1)" ||
                    new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) != release.Version ||
                    info.FilePrivatePart != 0)
                    throw new InvalidDataException("이 설치 파일은 자동 업데이트를 지원하지 않습니다. 릴리스 페이지에서 확인하세요.");
            }
            catch { _file.Dispose(); throw; }
        }

        internal ProcessStartInfo Command(string directory, bool installed, bool restart)
        {
            ObjectDisposedException.ThrowIf(!_file.CanRead, this);
            return new ProcessStartInfo(_file.Name)
            {
                UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(_file.Name)!,
                ArgumentList =
                {
                    restart ? "/SILENT" : "/VERYSILENT", "/SP-", "/NORESTART", "/NOCLOSEAPPLICATIONS",
                    installed ? "/MOAUPDATE=installed" : "/MOAUPDATE=portable",
                    restart ? "/MOARESTART=1" : "/MOARESTART=0",
                    "/DIR=" + Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))
                }
            };
        }

        public void Start(bool restart)
        {
            using var process = Process.Start(Command(AppContext.BaseDirectory, AppStorage.Installed, restart));
            _started = process != null;
            if (!_started) throw new InvalidOperationException();
        }

        public void Dispose()
        {
            _file.Dispose();
            if (!_started) Discard(_file.Name);
        }
    }

    private static void Discard(string path)
    {
        try
        {
            File.Delete(path);
            Directory.Delete(Path.GetDirectoryName(path)!); // only if empty
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string Zone(string url) => $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={url}\r\n";

    // The running installer cannot delete itself. On a subsequent launch, remove
    // only our marked download of this exact version. Never recurse into a stage.
    public static void CleanCompleted(string cache, Version current)
    {
        try
        {
            var root = new DirectoryInfo(Path.Combine(cache, "Updates"));
            if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                root.Parent!.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            string version = current.ToString(3);
            string name = $"MoaView-{version}-Setup-x64.exe";
            string zone = Zone($"{Releases}/download/v{version}/{name}");
            foreach (var stage in root.EnumerateDirectories())
            {
                if (stage.Attributes.HasFlag(FileAttributes.ReparsePoint) || !Guid.TryParseExact(stage.Name, "N", out _)) continue;
                var file = new FileInfo(Path.Combine(stage.FullName, name));
                if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                try
                {
                    using (var source = File.OpenRead(file.FullName + ":Zone.Identifier"))
                    {
                        if (source.Length != zone.Length || new StreamReader(source).ReadToEnd() != zone) continue;
                    }
                    Discard(file.FullName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public async Task<VerifiedSetup> PrepareAsync(Release release, string cache, IProgress<int> progress, CancellationToken token)
    {
        string file = await DownloadAsync(release, cache, progress, token).ConfigureAwait(false);
        try { return await Task.Run(() => new VerifiedSetup(release, file), token).ConfigureAwait(false); }
        catch { Discard(file); throw; }
    }

    // Keep one request in flight per profile. Only a successful up-to-date result
    // is cached. An offline launch or a missed upgrade must not suppress the next check.
    internal static FileStream? BeginCheck(string data, DateTime utc)
    {
        AppStorage.RequireDirectory(data);
        string path = Path.Combine(data, "last-update-check");
        if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
        FileStream file;
        try { file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) when ((ex.HResult & 0xffff) == 32) { return null; }
        try
        {
            if (file.Length != sizeof(long)) return file;
            using var input = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
            long previous = input.ReadInt64();
            if (previous > utc.Ticks || previous <= utc.AddMinutes(-15).Ticks) return file;
            file.Dispose();
            return null;
        }
        catch { file.Dispose(); throw; }
    }

    internal static void RecordCurrent(FileStream check, DateTime utc)
    {
        check.Position = 0;
        using var output = new BinaryWriter(check, Encoding.UTF8, leaveOpen: true);
        output.Write(utc.Ticks);
        check.SetLength(sizeof(long));
    }

    public async Task<(bool Checked, Release? Available)> CheckIfDueAsync(Version current, CancellationToken token)
    {
        // A check alone must not create Data beside a portable executable (or
        // prevent checking on a read-only volume). Different versions can coexist.
        string data = AppStorage.DataPath;
        if (!AppStorage.Installed)
        {
            AppStorage.RequireDirectory(Cache);
            data = Path.Combine(Cache, "Check-" + current.ToString(3));
        }
        using var check = BeginCheck(data, DateTime.UtcNow);
        if (check == null) return (false, null);
        var release = await CheckAsync(current, token).ConfigureAwait(false);
        if (release == null) RecordCurrent(check, DateTime.UtcNow);
        return (true, release);
    }

    // Respect the installer's stored choice. Portable opt-out and permission to
    // install are separate from settings.json and are not imported by the wizard.
    private const string Automatic = "automatic-update-check";
    private const string Disabled = "disable-update-check";
    private const string Install = "install-updates-on-exit";
    public static bool AutomaticCheck => ChecksEnabled(AppStorage.DataPath, AppStorage.Installed);
    public static bool InstallOnExit => AutomaticCheck && HasFlag(AppStorage.DataPath, Install);
    public static void SetAutomaticCheck(bool enabled) => SetAutomaticCheck(AppStorage.DataPath, enabled, AppStorage.Installed);
    public static void SetInstallOnExit(bool enabled) => SetInstallOnExit(AppStorage.DataPath, enabled, AppStorage.Installed);
    internal static bool ChecksEnabled(string data, bool installed) =>
        installed ? HasFlag(data, Automatic) : !File.Exists(Path.Combine(data, Disabled));

    private static bool HasFlag(string data, string name)
    {
        var file = new FileInfo(Path.Combine(data, name));
        return file.Exists && file.Length == 0 && !file.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    internal static void SetAutomaticCheck(string data, bool enabled, bool installed = true)
    {
        if (!enabled) SetFlag(data, Install, false);
        SetFlag(data, installed ? Automatic : Disabled, installed == enabled);
    }

    internal static void SetInstallOnExit(string data, bool enabled, bool installed)
    {
        if (enabled && !ChecksEnabled(data, installed)) throw new InvalidOperationException();
        SetFlag(data, Install, enabled);
    }

    private static void SetFlag(string data, string name, bool enabled)
    {
        string path = Path.Combine(data, name);
        if (!enabled && !File.Exists(path)) return;
        AppStorage.RequireDirectory(data);
        if (enabled)
        {
            if (!HasFlag(data, name)) File.Open(path, FileMode.CreateNew, FileAccess.Write).Dispose();
        }
        else File.Delete(path);
    }

    public async Task<Release?> CheckAsync(Version current, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var data = new MemoryStream();
        await FetchAsync(Latest, null, data, null, timeout.Token).ConfigureAwait(false);
        return Parse(data.ToArray(), current);
    }

    internal static Release? Parse(byte[] data, Version current)
    {
        try
        {
            using var document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 24 });
            var root = document.RootElement;
            string? tag = root.GetProperty("tag_name").GetString();
            if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
                tag is not { Length: >= 6 and <= 24 } || !Version.TryParse(tag.AsSpan(1), out var version) ||
                version.Major > ushort.MaxValue || version.Minor > ushort.MaxValue ||
                version.Build is < 0 or > ushort.MaxValue || version.Revision != -1 || tag != "v" + version ||
                root.GetProperty("html_url").GetString() != $"{Releases}/tag/{tag}") throw InvalidRelease();
            if (version <= current) return null;
            var assets = root.GetProperty("assets");
            Asset? Find(string name, long limit)
            {
                Asset? match = null;
                string url = $"{Releases}/download/{tag}/{name}";
                foreach (var item in assets.EnumerateArray())
                {
                    if (item.GetProperty("name").GetString() != name) continue;
                    string? hash = item.GetProperty("digest").GetString();
                    if (match != null || item.GetProperty("state").GetString() != "uploaded" ||
                        item.GetProperty("browser_download_url").GetString() != url ||
                        !item.GetProperty("size").TryGetInt64(out long size) || size <= 0 || size > limit ||
                        hash is not { Length: 71 } || !hash.StartsWith("sha256:", StringComparison.Ordinal) ||
                        !hash[7..].All(char.IsAsciiHexDigit)) throw InvalidRelease();
                    match = new(name, url, size, hash[7..]);
                }
                return match;
            }
            return new(version, Find($"MoaView-{version}-Setup-x64.exe", 384L * 1024 * 1024), Find("SHA256SUMS.txt", 16384));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw InvalidRelease();
        }
    }

    // Both the manifest's digest and the setup's digest come from the fixed API endpoint.
    // An absent installer (e.g. a source-only release) can only be opened in the browser.
    public async Task<string> DownloadAsync(Release release, string dataPath, IProgress<int> progress, CancellationToken token)
    {
        if (release.Setup is not { } setup || release.Sums is not { } sums) throw InvalidRelease();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(12));
        using var manifest = new MemoryStream();
        await FetchAsync(sums.Url, sums, manifest, null, timeout.Token).ConfigureAwait(false);
        string[] lines = Encoding.ASCII.GetString(manifest.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var matches = lines.Select(s => s.TrimEnd('\r')).Where(s => s.EndsWith("  " + setup.Name, StringComparison.Ordinal)).ToArray();
        if (matches.Length != 1) throw InvalidRelease();
        string line = matches[0];
        if (line.Length != 66 + setup.Name.Length || line[64..] != "  " + setup.Name ||
            !line[..64].Equals(setup.Digest, StringComparison.OrdinalIgnoreCase)) throw InvalidRelease();

        AppStorage.RequireDirectory(dataPath);
        string root = Path.Combine(dataPath, "Updates");
        AppStorage.RequireDirectory(root);
        string stage = Path.Combine(root, Guid.NewGuid().ToString("N"));
        AppStorage.RequireDirectory(stage);
        string target = Path.Combine(stage, setup.Name);
        string part = target + ".part";
        try
        {
            await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await FetchAsync(setup.Url, setup, output, progress, timeout.Token).ConfigureAwait(false);
            timeout.Token.ThrowIfCancellationRequested();
            // Retain the Internet zone when handing the download to the Windows shell.
            File.WriteAllText(part + ":Zone.Identifier", Zone(setup.Url));
            File.Move(part, target);
            progress.Report(100);
            return target;
        }
        catch
        {
            if (File.Exists(part)) File.Delete(part);
            if (!Directory.EnumerateFileSystemEntries(stage).Any()) Directory.Delete(stage);
            throw;
        }
    }

    private async Task FetchAsync(string url, Asset? asset, Stream output, IProgress<int>? progress, CancellationToken token)
    {
        var address = new Uri(url);
        long limit = asset?.Size ?? 512 * 1024;
        for (int n = 0; n < 4; n++)
        {
            using var response = await _client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                if (asset == null || response.Headers.Location is not { } next ||
                    !PlaybackComponents.AllowedRedirect(next) ||
                    next.IdnHost is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw InvalidRelease();
                address = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.StatusCode != HttpStatusCode.OK ||
                response.Content.Headers.ContentLength is long length && (length > limit || asset != null && length != limit))
                throw InvalidRelease();
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            long received = 0;
            int last = -1;
            while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is int count && count > 0)
            {
                received += count;
                if (received > limit) throw InvalidRelease();
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                int percent = (int)(received * 99 / limit);
                if (percent != last) progress?.Report(last = percent);
            }
            if (asset != null && (received != limit ||
                !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Digest, StringComparison.OrdinalIgnoreCase)))
                throw InvalidRelease();
            return;
        }
        throw InvalidRelease();
    }
}
