using System.Net;
using Viewer.Web;

namespace Viewer.Tests;

public class WebPhotoTests
{
    [Theory]
    [InlineData("file:///c:/temp/x.jpg")]
    [InlineData("https://localhost/x.jpg")]
    [InlineData("https://printer.local/photo")]
    [InlineData("http://10.4.5.6/")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[::ffff:192.168.1.3]/")]
    [InlineData("http://[fe80::4]/")]
    [InlineData("http://[fc00::4]/")]
    [InlineData("http://100.67.10.1/")]
    [InlineData("https://foo:bar@photos.example/")]
    [InlineData("https://photos.example:8443/")]
    [InlineData("https://a.example/\nhttps://b.example/")]
    [InlineData("ftp://site.example/hello")]
    [InlineData("data:image/png,abc")]
    public void PublicLinksOnly(string value)
    {
        Assert.False(WebLink.TryParse(value, out _));
    }

    [Fact]
    public void DnsResultsMustBePublicAndOrdinaryWebAddresses()
    {
        Assert.True(WebLink.IsPublic(IPAddress.Parse("93.184.216.34")));
        Assert.True(WebLink.IsPublic(IPAddress.Parse("2606:4700:4700::1111")));
        foreach (string address in new[] { "::", "0.0.0.0", "169.254.11.9", "172.18.0.5", "192.0.2.5", "198.18.0.1", "224.0.0.9", "2001:db8::1", "2002:c0a8:101::", "ff02::1" })
            Assert.False(WebLink.IsPublic(IPAddress.Parse(address)));
        Assert.True(WebLink.TryParse("  https://pictures.example/pic?a=1&b=2#section  ", out var clean));
        Assert.Equal("https://pictures.example/pic?a=1&b=2", clean!.AbsoluteUri);
    }

    [Fact]
    public async Task ParseOnlyVisibleImageSourcesWithFallbacksInPageOrder()
    {
        const string html = """
            <base href="/gallery/">
            <meta property="og:image" content="/cover.webp">
            <script>const s = '<img src="private.jpg">'</script>
            <img src="one.jpg#foo"><img src="one.jpg">
            <picture><source type="image/avif" srcset="sm.avif 320w, big.avif 900w">
            <img src="fallback.jpeg"></picture>
            <img data-src="//cdn.example/three?x=1&amp;y=2" src="data:image/png,xyz">
            <img src="x.gif" width="1" height="1"><img src="http://localhost/hidden">
            <img srcset="b.jpg 1x, a.jpg 2x"><img src="file:///c:/unsafe">
            <img src="/case.PNG"><img src="/case.png">
            """;
        var groups = await PhotoPage.CollectAsync(new Uri("https://site.example/blog/"), html, default);
        Assert.Equal(["https://site.example/gallery/one.jpg", "https://site.example/gallery/big.avif",
            "https://cdn.example/three?x=1&y=2", "https://site.example/gallery/a.jpg", "https://site.example/case.PNG",
            "https://site.example/case.png", "https://site.example/cover.webp"], groups.Select(g => g[0].AbsoluteUri));
        Assert.Equal(["big.avif", "sm.avif", "fallback.jpeg"], groups[1].Select(u => u.Segments.Last()));
    }
}
