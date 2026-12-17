using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Viewer.Web;

public static class WebLink
{
    public static bool TryParse(string? text, [NotNullWhen(true)] out Uri? result)
    {
        result = null;
        text = text?.Trim();
        if (text is not { Length: > 0 and <= 8192 } || text.Any(char.IsControl) || text.Any(char.IsWhiteSpace) ||
            !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") ||
            !uri.IsDefaultPort || uri.UserInfo != "" || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return false;
        try
        {
            string host = uri.IdnHost.TrimEnd('.');
            if (IPAddress.TryParse(host, out var ip))
            {
                if (!IsPublic(ip)) return false;
            }
            else if (!host.Contains('.') || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".home.arpa", StringComparison.OrdinalIgnoreCase)) return false;
            result = uri.Fragment.Length == 0 ? uri : new Uri(uri.GetLeftPart(UriPartial.Query));
            return true;
        }
        catch (UriFormatException) { return false; }
    }

    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] is not (0 or 10 or 127 or >= 224)
                && !(b[0] == 100 && b[1] is >= 64 and <= 127)
                && !(b[0] == 169 && b[1] == 254)
                && !(b[0] == 172 && b[1] is >= 16 and <= 31)
                && !(b[0] == 192 && (b[1] == 168 || b[1] == 0 && b[2] is 0 or 2 || b[1] == 88 && b[2] == 99))
                && !(b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100))
                && !(b[0] == 203 && b[1] == 0 && b[2] == 113);
        }
        // Only global unicast, excluding special-purpose, documentation and tunnel prefixes.
        return b[0] is >= 0x20 and <= 0x3f && ip.ScopeId == 0
            && !(b[0] == 0x20 && (b[1] == 2 || b[1] == 1 && (b[2] < 2 || b[2] == 0x0d && b[3] == 0xb8)))
            && !(b[0] == 0x3f && b[1] == 0xff && b[2] < 16);
    }

    internal static HttpMessageHandler Transport() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        MaxResponseHeadersLength = 48,
        MaxConnectionsPerServer = 3,
        ConnectTimeout = TimeSpan.FromSeconds(6),
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        ConnectCallback = Connect
    };

    private static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token).ConfigureAwait(false);
        // Use the same numeric address we checked. Do not resolve a hostname a second
        // time between validation and connection. The HTTP layer retains the TLS name.
        foreach (var ip in addresses.Where(IsPublic).OrderBy(a => a.AddressFamily != AddressFamily.InterNetwork))
        {
            var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(ip, endpoint.Port), token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException) { socket.Dispose(); }
            catch { socket.Dispose(); throw; }
        }
        throw new HttpRequestException("공개 웹 서버에 연결할 수 없습니다.");
    }
}
