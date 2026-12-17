using System.Net;
using System.Text;
using Viewer.Core;

namespace Viewer.Web;

public readonly record struct WebProgress(int Scanned, int Candidates, int Loaded);

public sealed class WebPhotos : IDisposable
{
    public const int MaxImageBytes = 32 * 1024 * 1024;
    public const int MaxTotalBytes = 128 * 1024 * 1024;
    private const int MaxRequests = 100;
    private readonly HttpClient _client;

    private sealed record Response(Uri Address, string? Mime, string? Encoding, byte[] Bytes);
    private sealed class Budget
    {
        public int Bytes, Requests;
        public bool Full => Bytes >= MaxTotalBytes || Requests >= MaxRequests;
    }

    public WebPhotos() : this(WebLink.Transport()) { }

    internal WebPhotos(HttpMessageHandler handler)
    {
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("MoaView/0.6");
        _client.DefaultRequestHeaders.Accept.ParseAdd("text/html, image/avif, image/webp, image/*, */*;q=0.5");
    }

    public async Task<WebAlbum> LoadAsync(Uri page, IProgress<WebProgress>? progress, CancellationToken cancel,
        CancellationToken finish = default)
    {
        if (!WebLink.TryParse(page.AbsoluteUri, out var start)) throw new InvalidDataException("공개 웹 페이지나 사진 주소를 붙여넣으세요.");
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancel, finish);
        timer.CancelAfter(TimeSpan.FromSeconds(75));
        var token = timer.Token;
        var budget = new Budget();
        var album = new WebAlbum(start.IdnHost);
        try
        {
            using var decoder = new DecoderClient(TimeSpan.FromSeconds(8));
            var first = await Get(start, budget, token).ConfigureAwait(false);
            if (MediaProbe.Identify(first.Bytes).Kind == MediaKind.Picture)
            {
                await album.TryAdd(first.Bytes, 1, true, decoder, token).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                return album;
            }
            if (first.Bytes.Length > PhotoPage.MaxHtmlBytes || !IsHtml(first.Mime))
                throw new InvalidDataException("지원하는 사진이나 2 MiB 이하의 웹 페이지를 열어 주세요.");
            string html = DecodeText(first);
            var choices = await PhotoPage.CollectAsync(first.Address, html, token).ConfigureAwait(false);
            if (choices.Count == 0) throw new InvalidDataException("공개된 사진 주소가 없습니다. 사진 자체의 링크를 시도해 보세요.");
            int scanned = 0;
            progress?.Report(new(0, choices.Count, 0));
            // Process a maximum of three at once, retaining document order even
            // when an image CDN completes later than the next image.
            for (int i = 0; i < choices.Count && album.Count < PhotoPage.MaxPictures && !budget.Full;)
            {
                int count = Math.Min(3, Math.Min(choices.Count - i, PhotoPage.MaxPictures - album.Count));
                await Task.WhenAll(Enumerable.Range(i, count).Select(Download)).ConfigureAwait(false);
                i += count;
            }
            cancel.ThrowIfCancellationRequested();
            album.Limited = scanned < choices.Count || budget.Full || choices.Count == PhotoPage.MaxGroups;
            if (album.Count == 0) throw new InvalidDataException("열 수 있는 사진이 없습니다. 로그인과 스크립트가 필요한 페이지는 지원하지 않습니다.");
            return album;

            async Task Download(int index)
            {
                foreach (var url in choices[index])
                {
                    token.ThrowIfCancellationRequested();
                    if (budget.Full) break;
                    try
                    {
                        var result = await Get(url, budget, token).ConfigureAwait(false);
                        if (await album.TryAdd(result.Bytes, index + 1, false, decoder, token).ConfigureAwait(false)) break;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or
                        TimeoutException or NotSupportedException or ArgumentException)
                    { /* Try the img fallback. */ }
                }
                progress?.Report(new(Interlocked.Increment(ref scanned), choices.Count, album.Count));
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            if (album.Count > 0) { album.Limited = true; return album; }
            album.Dispose();
            throw new TimeoutException("웹 사진을 가져오는 시간이 너무 깁니다.");
        }
        catch
        {
            album.Dispose();
            throw;
        }
    }

    private static bool IsHtml(string? type) => type?.ToLowerInvariant() is "text/html" or "application/xhtml+xml";

    private static string DecodeText(Response response)
    {
        Encoding preferred = Encoding.UTF8;
        if (!string.IsNullOrWhiteSpace(response.Encoding))
        {
            try
            {
                var name = response.Encoding.Trim(' ', '"', '\'');
                preferred = CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
            }
            catch (ArgumentException) { }
        }
        return preferred.GetString(response.Bytes);
    }

    private async Task<Response> Get(Uri address, Budget budget, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        var ct = deadline.Token;
        try
        {
            for (int redirect = 0; redirect <= 4; redirect++)
            {
                ct.ThrowIfCancellationRequested();
                if (Interlocked.Increment(ref budget.Requests) > MaxRequests) break;
                using var response = await _client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    if (response.Headers.Location is not { } move || !Uri.TryCreate(address, move, out var resolved) ||
                        !WebLink.TryParse(resolved.AbsoluteUri, out var next) || address.Scheme == "https" && next.Scheme != "https")
                        throw new InvalidDataException("허용되지 않는 이동 주소입니다.");
                    address = next;
                    continue;
                }
                if (!response.IsSuccessStatusCode) throw new HttpRequestException("요청 실패", null, response.StatusCode);
                var content = response.Content;
                string? mime = content.Headers.ContentType?.MediaType;
                int max = IsHtml(mime) ? PhotoPage.MaxHtmlBytes : MaxImageBytes;
                if (content.Headers.ContentLength is long length && (length > max || length > MaxTotalBytes - budget.Bytes))
                    throw new InvalidDataException("웹 페이지는 2 MiB, 사진은 한 장에 32 MiB까지 열 수 있습니다.");
                await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var buffer = new MemoryStream();
                byte[] chunk = new byte[65536];
                while (true)
                {
                    int read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
                    if (read == 0) break;
                    if (Interlocked.Add(ref budget.Bytes, read) > MaxTotalBytes || buffer.Length + read > max)
                        throw new InvalidDataException("웹 사진의 용량 한도를 넘었습니다.");
                    buffer.Write(chunk, 0, read);
                }
                return new(address, mime, content.Headers.ContentType?.CharSet, buffer.ToArray());
            }
            throw new InvalidDataException("페이지 이동 횟수가 너무 많습니다.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException("웹 서버 응답 시간이 너무 깁니다."); }
    }

    public void Dispose() => _client.Dispose();
}
