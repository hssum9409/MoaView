using System.IO.Compression;
using System.Security.Cryptography;
using Viewer.Core;

namespace Viewer.Tests;

public sealed class PlaybackComponentTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("MoaPlayback-test-");
    public void Dispose() => temp.Delete(true);

    [Theory]
    [InlineData("https://release-assets.githubusercontent.com/asset", true)]
    [InlineData("https://objects.githubusercontent.com/asset", true)]
    [InlineData("https://globalcdn.nuget.org/asset", true)]
    [InlineData("http://globalcdn.nuget.org/asset", false)]
    [InlineData("https://globalcdn.nuget.org.example.test/file", false)]
    [InlineData("https://example.test@globalcdn.nuget.org/file", false)]
    [InlineData("https://globalcdn.nuget.org:445/file", false)]
    [InlineData("file:///C:/example.zip", false)]
    [InlineData("/relative", false)]
    public void OnlyKnownHttpsDownloadMirrorsAreAccepted(string value, bool allowed)
    {
        Assert.Equal(allowed, PlaybackComponents.AllowedRedirect(new Uri(value, UriKind.RelativeOrAbsolute)));
    }

    [Fact]
    public void DefaultDeveloperBuildDoesNotActivateDownloadedCode()
    {
        Assert.False(PlaybackComponents.PublicBuild);
        Assert.False(PlaybackComponents.Windows);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "frames", "MoaView.FrameReader.exe"), PlaybackComponents.Reader);
    }

    [Fact]
    public void TheManifestIsEmbeddedAndTheTwoArchivesArePinned()
    {
        var packages = PlaybackComponents.Packages;
        Assert.Equal(["vlc", "ffmpeg"], packages.Select(p => p.Group).ToArray());
        Assert.Equal(226814715, packages.Sum(p => p.Length));
        Assert.All(packages, p =>
        {
            var uri = new Uri(p.Address);
            Assert.Equal("https", uri.Scheme);
            Assert.Equal(p.Group == "vlc" ? "api.nuget.org" : "github.com", uri.Host);
            Assert.Equal(32, Convert.FromHexString(p.Digest).Length);
        });
        using var stream = typeof(PlaybackComponents).Assembly.GetManifestResourceStream("PlaybackFiles");
        using var text = new StreamReader(stream!);
        var names = text.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(160, names.Length);
        Assert.Equal(152, names.Count(n => n.Contains("  vlc/plugins/")));
        Assert.DoesNotContain(names, n => n.Contains("plugins.dat") || n.Contains("libx264"));
    }

    [Fact]
    public async Task VerifyRejectsMissingFilesForeignPluginsAndChangedArchives()
    {
        string stage = Directory.CreateDirectory(Path.Combine(temp.FullName, "stage")).FullName;
        Assert.False(PlaybackComponents.Verify(stage));
        var file = Path.Combine(stage, "unlisted.dll");
        await File.WriteAllTextAsync(file, "dummy");
        Assert.False(PlaybackComponents.Verify(stage));
        File.Delete(file);
        var zipPath = Path.Combine(temp.FullName, "test.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            archive.CreateEntry("../unexpected");
            archive.CreateEntry("bin/avcodec-62.dll");
        }
        var data = await File.ReadAllBytesAsync(zipPath);
        var digest = Convert.ToHexString(SHA256.HashData(data));
        Assert.True(PlaybackComponents.VerifiedFile(zipPath, digest.ToLowerInvariant()));
        Assert.False(PlaybackComponents.VerifiedFile(zipPath, new string('0', 64)));
        var package = PlaybackComponents.Packages[1] with { Length = data.Length, Digest = digest, Prefix = "" };
        foreach (var bad in new[] { package with { Length = 1 }, package with { Digest = new string('0', 64) }, package })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                PlaybackComponents.ExtractAsync(bad, zipPath, stage, CancellationToken.None));
            Assert.Empty(Directory.EnumerateFileSystemEntries(stage));
            Assert.False(File.Exists(Path.Combine(temp.FullName, "unexpected")));
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PlaybackComponents.ExtractAsync(package, zipPath, stage, new CancellationToken(true)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(stage));
    }
}
