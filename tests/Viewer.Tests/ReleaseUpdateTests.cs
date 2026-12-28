using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Viewer.Core;

namespace Viewer.Tests;

public sealed class ReleaseUpdateTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("MoaUpdate-");
    private const string Setup = "MoaView-1.2.3-Setup-x64.exe";
    private static readonly byte[] Payload = "test bytes, never executed"u8.ToArray();
    private static readonly Version Current = new(0, 8, 0, 0);
    private static string Digest(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    private static byte[] Sums => Encoding.ASCII.GetBytes($"{Digest(Payload)}  {Setup}\n");
    public void Dispose() => _temp.Delete(true);

    private static byte[] Metadata(string tag = "v1.2.3", bool draft = false, bool prerelease = false,
        string? setupUrl = null, string? digest = null, bool duplicate = false, int? length = null, byte[]? manifest = null)
    {
        string Url(string name) => $"{ReleaseUpdates.Releases}/download/{tag}/{name}";
        var item = new { name = Setup, browser_download_url = setupUrl ?? Url(Setup), size = length ?? Payload.Length,
            digest = digest ?? "sha256:" + Digest(Payload), state = "uploaded" };
        byte[] sums = manifest ?? Sums;
        var list = new List<object> { item, new { name = "SHA256SUMS.txt", browser_download_url = Url("SHA256SUMS.txt"),
            size = sums.Length, digest = "sha256:" + Digest(sums), state = "uploaded" } };
        if (duplicate) list.Add(item);
        return JsonSerializer.SerializeToUtf8Bytes(new { tag_name = tag, draft, prerelease, assets = list,
            html_url = $"{ReleaseUpdates.Releases}/tag/{tag}" });
    }

    private sealed class Handler(Func<string, HttpResponseMessage> route) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            string url = request.RequestUri!.AbsoluteUri;
            Urls.Add(url);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(route(url));
        }
    }

    private static HttpResponseMessage Bytes(byte[] value) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(value) };
    private static HttpResponseMessage Redirect(string target) => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(target) } };

    [Theory]
    [InlineData("v1.2.3-beta")]
    [InlineData("v1.2")]
    [InlineData("v1.2.3.0")]
    [InlineData("v01.2.3")]
    [InlineData("1.2.3")]
    [InlineData("v1.2.3/../../x")]
    [InlineData("v65536.2.3")]
    [InlineData("v1.65536.3")]
    [InlineData("v1.2.65536")]
    public void RejectsAmbiguousReleaseTags(string tag) =>
        Assert.Throws<InvalidDataException>(() => ReleaseUpdates.Parse(Metadata(tag: tag), Current));

    [Fact]
    public void RejectsUnpublishedOrUnverifiableAssets()
    {
        foreach (byte[] data in new[] { Metadata(draft: true), Metadata(prerelease: true), Metadata(duplicate: true),
            Metadata(length: -1), Metadata(length: int.MaxValue), Metadata(digest: "sha1:bad"),
            Metadata(setupUrl: "https://github.com/other/project/asset.exe"), "{}"u8.ToArray(), "[]"u8.ToArray() })
            Assert.Throws<InvalidDataException>(() => ReleaseUpdates.Parse(data, Current));
    }

    [Fact]
    public void ComparesVersionsNumericallyAndIgnoresOlderOrEqual()
    {
        Assert.Null(ReleaseUpdates.Parse(Metadata("v0.8.0"), Current));
        Assert.Null(ReleaseUpdates.Parse(Metadata("v0.7.77"), Current));
        Assert.Equal(new Version(0, 12, 0), ReleaseUpdates.Parse(Metadata("v0.12.0"), Current)!.Version);
        Assert.False(ReleaseUpdates.Parse(Metadata("v0.12.0"), Current)!.CanInstall);
    }

    [Theory]
    [InlineData("https://globalcdn.nuget.org/file")]
    [InlineData("https://release-assets.githubusercontent.com.example.com/file")]
    [InlineData("https://other@release-assets.githubusercontent.com/file")]
    [InlineData("http://release-assets.githubusercontent.com/file")]
    public async Task RejectsThirdPartyRedirectsBeforeWriting(string target)
    {
        var handler = new Handler(_ => Redirect(target));
        using var client = new ReleaseUpdates(handler);
        var release = ReleaseUpdates.Parse(Metadata(), Current)!;
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(release, _temp.FullName, new Progress<int>(), default));
        Assert.Single(handler.Urls);
        Assert.Empty(_temp.GetFileSystemInfos());
    }

    [Fact]
    public async Task MetadataMustNotRedirectEvenToAssetServer()
    {
        var handler = new Handler(_ => Redirect("https://objects.githubusercontent.com/metadata"));
        using var client = new ReleaseUpdates(handler);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.CheckAsync(Current, default));
        Assert.Equal([ReleaseUpdates.Latest], handler.Urls);
    }

    [Fact]
    public async Task VerifiesManifestAndDigestAndDetectsTamperingBeforeLaunch()
    {
        var handler = new Handler(url => url switch
        {
            ReleaseUpdates.Latest => Bytes(Metadata()),
            "https://release-assets.githubusercontent.com/file" => Bytes(Payload),
            _ when url.EndsWith(Setup) => Redirect("https://release-assets.githubusercontent.com/file"),
            _ => Bytes(Sums)
        });
        using var client = new ReleaseUpdates(handler);
        var release = await client.CheckAsync(Current, default);
        Assert.True(release!.CanInstall);
        Assert.Single(handler.Urls);
        string path = await client.DownloadAsync(release, _temp.FullName, new Progress<int>(), default);
        Assert.Equal(Payload, File.ReadAllBytes(path));
        Assert.Contains("ZoneId=3", File.ReadAllText(path + ":Zone.Identifier"));
        using (release.OpenVerified(path)) Assert.Throws<IOException>(() => File.Delete(path));
        File.WriteAllBytes(path, new byte[Payload.Length]);
        Assert.Throws<InvalidDataException>(() => release.OpenVerified(path));
    }

    [Fact]
    public async Task CompletedDownloadCleanupSkipsNewerDifferentAndLockedFiles()
    {
        using var client = new ReleaseUpdates(new Handler(url => Bytes(url.EndsWith(Setup) ? Payload : Sums)));
        var release = ReleaseUpdates.Parse(Metadata(), Current)!;
        var cache = _temp.FullName;
        string path = await client.DownloadAsync(release, cache, new Progress<int>(), default);
        string unknown = Path.Combine(Path.GetDirectoryName(path)!, "keep.me");
        File.WriteAllText(unknown, "keep");
        ReleaseUpdates.CleanCompleted(cache, Current);
        Assert.True(File.Exists(path));
        using (release.OpenVerified(path)) ReleaseUpdates.CleanCompleted(cache, release.Version);
        Assert.True(File.Exists(path));
        string zone = File.ReadAllText(path + ":Zone.Identifier");
        File.WriteAllText(path + ":Zone.Identifier", "other download");
        ReleaseUpdates.CleanCompleted(cache, release.Version);
        Assert.True(File.Exists(path));
        File.WriteAllText(path + ":Zone.Identifier", zone);
        ReleaseUpdates.CleanCompleted(cache, release.Version);
        Assert.False(File.Exists(path));
        Assert.Equal("keep", File.ReadAllText(unknown));
    }

    [Fact]
    public async Task MismatchedOrDuplicateChecksumsNeverRequestTheInstaller()
    {
        foreach (var manifest in new[] { Sums.Concat(Sums).ToArray(), Encoding.ASCII.GetBytes($"{new string('a', 64)}  {Setup}\n") })
        {
            var handler = new Handler(_ => Bytes(manifest));
            using var client = new ReleaseUpdates(handler);
            var release = ReleaseUpdates.Parse(Metadata(manifest: manifest), Current)!;
            await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(release, _temp.FullName, new Progress<int>(), default));
            Assert.Single(handler.Urls);
        }
    }

    [Fact]
    public async Task RejectsTruncatedOversizedOrChangedBytesWithoutLeavingAFile()
    {
        foreach (var bytes in new[] { new byte[4], new byte[Payload.Length + 1], new byte[Payload.Length] })
        {
            using var client = new ReleaseUpdates(new Handler(url => Bytes(url.EndsWith(Setup) ? bytes : Sums)));
            await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(
                ReleaseUpdates.Parse(Metadata(), Current)!, _temp.FullName, new Progress<int>(), default));
            Assert.Empty(_temp.EnumerateFiles("*", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public async Task CancellationDuringDownloadCleansStaging()
    {
        using var source = new CancellationTokenSource();
        using var client = new ReleaseUpdates(new Handler(url =>
        {
            if (!url.EndsWith(Setup)) return Bytes(Sums);
            source.Cancel();
            return Bytes(Payload);
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadAsync(
            ReleaseUpdates.Parse(Metadata(), Current)!, _temp.FullName, new Progress<int>(), source.Token));
        Assert.Empty(_temp.EnumerateFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public void SetupAndViewerShareAnOptInThatDoesNotRewriteExistingSettings()
    {
        string data = Path.Combine(_temp.FullName, "설치 데이터");
        string marker = Path.Combine(data, "automatic-update-check");
        ReleaseUpdates.SetAutomaticCheck(data, false);
        Assert.False(Directory.Exists(data));
        Directory.CreateDirectory(data);
        string settings = Path.Combine(data, "settings.json");
        File.WriteAllText(settings, """{"Volume":55}""");
        ReleaseUpdates.SetAutomaticCheck(data, true);
        ReleaseUpdates.SetAutomaticCheck(data, true);
        Assert.True(File.Exists(marker));
        string onExit = Path.Combine(data, "install-updates-on-exit");
        File.WriteAllBytes(onExit, []);
        ReleaseUpdates.SetAutomaticCheck(data, false);
        Assert.False(File.Exists(marker));
        Assert.False(File.Exists(onExit));
        Assert.Equal("""{"Volume":55}""", File.ReadAllText(settings));
    }

    [Fact]
    public void AnInterruptedRequestCanBeRetriedImmediately()
    {
        DateTime now = DateTime.UtcNow;
        using (var first = ReleaseUpdates.BeginCheck(_temp.FullName, now))
        {
            Assert.NotNull(first);
            Assert.Null(ReleaseUpdates.BeginCheck(_temp.FullName, now));
        }
        using var retry = ReleaseUpdates.BeginCheck(_temp.FullName, now.AddSeconds(5));
        Assert.NotNull(retry);
    }

    [Fact]
    public void OnlyRecentSuccessSuppressesStartupChecksAndAClockResetRecovers()
    {
        DateTime now = DateTime.UtcNow;
        using (var first = ReleaseUpdates.BeginCheck(_temp.FullName, now))
            ReleaseUpdates.RecordCurrent(first!, now);
        Assert.Null(ReleaseUpdates.BeginCheck(_temp.FullName, now.AddMinutes(14)));
        using (var due = ReleaseUpdates.BeginCheck(_temp.FullName, now.AddMinutes(15))) Assert.NotNull(due);
        using var reset = ReleaseUpdates.BeginCheck(_temp.FullName, now.AddDays(-1));
        Assert.NotNull(reset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutomaticInstallationRequiresExplicitConsentAndCannotSurviveOptOut(bool installed)
    {
        string data = _temp.FullName;
        Assert.Equal(!installed, ReleaseUpdates.ChecksEnabled(data, installed));
        ReleaseUpdates.SetAutomaticCheck(data, true, installed);
        string marker = Path.Combine(data, "install-updates-on-exit");
        Assert.False(File.Exists(marker));
        ReleaseUpdates.SetInstallOnExit(data, true, installed);
        Assert.True(File.Exists(marker));
        ReleaseUpdates.SetAutomaticCheck(data, false, installed);
        Assert.False(ReleaseUpdates.ChecksEnabled(data, installed));
        Assert.False(File.Exists(marker));
        Assert.Throws<InvalidOperationException>(() => ReleaseUpdates.SetInstallOnExit(data, true, installed));
        ReleaseUpdates.SetAutomaticCheck(data, true, installed);
        Assert.True(ReleaseUpdates.ChecksEnabled(data, installed));
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task DigestAloneNeverAllowsAnUnrecognizedInstallerToRun()
    {
        using var client = new ReleaseUpdates(new Handler(url => Bytes(url.EndsWith(Setup) ? Payload : Sums)));
        var release = ReleaseUpdates.Parse(Metadata(), Current)!;
        await Assert.ThrowsAsync<InvalidDataException>(() => client.PrepareAsync(release, _temp.FullName,
            new Progress<int>(), default));
        Assert.Empty(_temp.EnumerateFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public void AccidentalFilesDoNotChangeTheStorageMode()
    {
        var marker = Path.Combine(_temp.FullName, AppStorage.Marker);
        Assert.False(AppStorage.IsInstallation(_temp.FullName));
        File.WriteAllText(marker, "unknown");
        Assert.False(AppStorage.IsInstallation(_temp.FullName));
        File.WriteAllText(marker, "MoaView.PerUser.v1");
        Assert.True(AppStorage.IsInstallation(_temp.FullName));
    }

    [Fact]
    public void PortableAndInstalledStorageAreDistinctAndVersionIndependent()
    {
        string local = _temp.FullName;
        string app = Path.Combine(local, "Programs", "MoaView");
        Assert.Equal(Path.Combine(app, "Data"), AppStorage.Resolve(app, local, false));
        Assert.Equal(Path.Combine(local, "MoaView"), AppStorage.Resolve(app, local, true));
        Assert.Throws<IOException>(() => AppStorage.Resolve(app, "", true));
    }

    [Fact]
    public void IsolatedInstallerProfileNeverRedirectsTheRegularInstallation()
    {
        string local = _temp.FullName;
        string qa = Path.Combine(local, "setup-" + Guid.NewGuid().ToString("N"));
        string fixture = Path.Combine(qa, "설치 테스트");
        string regular = Path.Combine(local, "Programs", "MoaView");
        Assert.Equal(Path.Combine(qa, "MoaView"), AppStorage.Resolve(fixture + Path.DirectorySeparatorChar, local, true, qa));
        Assert.Equal(Path.Combine(local, "MoaView"), AppStorage.Resolve(regular, local, true, qa));
        Assert.Equal(Path.Combine(fixture, "Data"), AppStorage.Resolve(fixture, local, false, qa));
        Assert.Equal(Path.Combine(local, "MoaView"), AppStorage.Resolve(fixture, local, true, local));
        string bad = Path.Combine(local, "setup-" + new string('x', 32));
        Assert.Equal(Path.Combine(local, "MoaView"), AppStorage.Resolve(Path.Combine(bad, "설치 테스트"), local, true, bad));
    }
}
