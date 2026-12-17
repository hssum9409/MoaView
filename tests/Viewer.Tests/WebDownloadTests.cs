using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using Viewer.Web;

namespace Viewer.Tests;

public class WebDownloadTests
{
    private static readonly Uri Page = new("https://photos.example/index.html");
    private sealed class Handler(Func<string, CancellationToken, Task<HttpResponseMessage>> get) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Null(request.Headers.Authorization);
            Assert.Null(request.Headers.Referrer);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.Equal(HttpMethod.Get, request.Method);
            string name = request.RequestUri!.AbsolutePath;
            Requests.Enqueue(name);
            return get(name, ct);
        }
    }

    private static HttpResponseMessage Html(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, System.Text.Encoding.UTF8, "text/html") };
    private static HttpResponseMessage Image(string path) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(File.ReadAllBytes(PictureTests.Sample(path))) };
    private static HttpResponseMessage Redirect(string url) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(url, UriKind.RelativeOrAbsolute) } };

    [Fact]
    public async Task RealDecodeKeepsPageOrderAndDeduplicatesMatchingBytes()
    {
        var handler = new Handler(async (path, ct) =>
        {
            if (path == "/slow") await Task.Delay(140, ct);
            return path switch
            {
                "/index.html" => Redirect("story"),
                "/story" => Html("""
                    <img src="slow"><img src="next"><img src="same">
                    <picture><source srcset="bad.webp 2x"><img src="fallback"></picture>
                    <img src="missing"><img src="film"><img src="html">
                    """),
                "/slow" or "/same" => Image("corners.png"),
                "/next" => Image("한글 테스트/02.webp"),
                "/bad.webp" => Image("broken.avif"),
                "/fallback" => Image("reference.jpg"),
                "/film" => Image("한글 테스트/04.mp4"),
                "/html" => Html("<img src='recursive'>"),
                _ => new(HttpStatusCode.NotFound)
            };
        });
        using var client = new WebPhotos(handler);
        string folder;
        using (var result = await client.LoadAsync(Page, null, default))
        {
            folder = result.Folder;
            Assert.Equal(["001.png", "002.webp", "004.jpg"], result.Pictures.Select(Path.GetFileName));
            Assert.Equal(3, Directory.GetFiles(folder).Length);
            Assert.DoesNotContain("/recursive", handler.Requests);
            Assert.DoesNotContain("https:", string.Join("", result.Pictures));
        }
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task DirectImageHonorsBytesAndRemovesOnlyFilesTheApplicationCreated()
    {
        using var client = new WebPhotos(new Handler((_, _) => Task.FromResult(Image("한글 테스트/03.avif"))));
        var result = await client.LoadAsync(Page, null, default);
        string file = Assert.Single(result.Pictures);
        string foreign = Path.Combine(result.Folder, "keep.txt");
        File.WriteAllText(foreign, "keep");
        result.Dispose();
        Assert.EndsWith(".avif", file);
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(foreign));
        File.Delete(foreign);
        result.Dispose();
        Assert.False(Directory.Exists(result.Folder));
    }

    [Theory]
    [InlineData("http://example.org/insecure")]
    [InlineData("https://localhost/no")]
    [InlineData("https://192.168.1.7/test")]
    [InlineData("file:///C:/test.jpg")]
    public async Task RejectInvalidRedirectBeforeTheNextRequest(string location)
    {
        var handler = new Handler((_, _) => Task.FromResult(Redirect(location)));
        using var client = new WebPhotos(handler);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.LoadAsync(Page, null, default));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task SizeBoundsApplyBeforeReadingAndWhileStreaming()
    {
        using var first = new WebPhotos(new Handler((_, _) =>
        {
            var oversized = Image("corners.png");
            oversized.Content.Headers.ContentLength = WebPhotos.MaxImageBytes + 1;
            return Task.FromResult(oversized);
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => first.LoadAsync(Page, null, default));
        using var second = new WebPhotos(new Handler((_, _) =>
        {
            var html = Html(new string('a', PhotoPage.MaxHtmlBytes + 1));
            html.Content.Headers.ContentLength = null;
            return Task.FromResult(html);
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => second.LoadAsync(Page, null, default));
    }

    [Fact]
    public async Task CancelDoesNotCommitAndFinishEarlyReturnsOnlyValidatedImages()
    {
        using var stop = new CancellationTokenSource();
        using var client = new WebPhotos(new Handler(async (name, token) =>
        {
            if (name == "/index.html") return Html("<img src='fast'><img src='slow'>");
            if (name == "/slow") await Task.Delay(10000, token);
            return Image("corners.png");
        }));
        var progress = new Progress<WebProgress>(p => { if (p.Loaded > 0) stop.Cancel(); });
        using var result = await client.LoadAsync(Page, progress, default, stop.Token);
        Assert.Single(result.Pictures);
        Assert.True(result.Limited);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.LoadAsync(Page, null, cancel.Token));
    }
}
