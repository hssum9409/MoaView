using Viewer.Core;
namespace Viewer.Tests;

public class CacheTests
{
    [Fact]
    public void KeepsTheMostRecentlyReadElementAndEvictsByBytes()
    {
        var cache = new ImageCache<string, string>(10);
        cache.Put("a", "first", 6);
        cache.Put("b", "second", 4);
        Assert.Equal("first", cache.Get("a"));
        cache.Put("c", "third", 4);
        Assert.Null(cache.Get("b"));
        Assert.Equal("first", cache.Get("a"));
        cache.Put("a", "updated", 3);
        Assert.Equal(7, cache.Size);
        cache.Put("x", "too big", 11);
        Assert.Null(cache.Get("x"));
        cache.RemoveWhere(key => key == "c");
        Assert.Null(cache.Get("c"));
        Assert.Equal(3, cache.Size);
        Assert.Equal("updated", cache.Get("a"));
        cache.Clear();
        Assert.Equal(0, cache.Size);
    }

    [Fact]
    public void ReplacedFilesCannotReuseOldFrames()
    {
        var cache = new ImageCache<FileStamp, string>(1024);
        var first = new FileStamp("one.png", 128, 5);
        cache.Put(first, "image", 32);
        Assert.Null(cache.Get(first with { WriteTime = 6 }));
        Assert.Null(cache.Get(first with { Size = 256 }));
    }
}
