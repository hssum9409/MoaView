using Viewer.Core;

namespace Viewer.Tests;

public sealed class PlaybackArrowTests
{
    [Fact]
    public void OpeningAVideoMakesAllVideosInThatFolderSeekImmediately()
    {
        var arrows = new PlaybackArrows();
        arrows.Select(MediaKind.Video);
        Assert.False(arrows.Browsing);
        arrows.Select(MediaKind.Picture);
        arrows.Select(MediaKind.Video);
        Assert.False(arrows.Browsing);
    }

    [Fact]
    public void EachVideoInAPhotoFolderNeedsTenSecondsOfViewing()
    {
        var arrows = PhotoFirst();
        for (int ms = 0; ms < 10000; ms += 100) Assert.False(arrows.Observe(ms, ms, true));
        Assert.True(arrows.Browsing);
        Assert.True(arrows.Observe(10000, 10000, true));
        Assert.False(arrows.Browsing);
        Assert.False(arrows.Observe(10100, 10100, true));
        arrows.Select(MediaKind.Video);
        Assert.True(arrows.Browsing);
        arrows.Select(MediaKind.Audio);
        Assert.False(arrows.Browsing);
        arrows.BeginFolder();
        arrows.Select(MediaKind.Video);
        Assert.False(arrows.Browsing);
    }

    [Fact]
    public void PausingBufferingAndScrubbingCannotSkipTheViewingPeriod()
    {
        var arrows = PhotoFirst();
        arrows.Observe(0, 0, true);
        for (int ms = 100; ms <= 15000; ms += 100) arrows.Observe(ms, 0, true);
        arrows.Observe(15100, 82000, true);
        arrows.Observe(15200, 82000, false);
        arrows.Observe(40000, 92000, false);
        Assert.True(arrows.Browsing);
        for (int ms = 0; ms < 10000; ms += 100) arrows.Observe(41000 + ms, 92000 + ms * 2, true);
        Assert.True(arrows.Browsing);
        Assert.True(arrows.Observe(51000, 112000, true));
    }

    [Fact]
    public void ShortVideosAccumulateRealTimeAcrossLoopsOnlyInTheirOwnPane()
    {
        var a = PhotoFirst();
        var b = PhotoFirst();
        for (int n = 0; n < 5; n++)
        {
            for (int ms = 0; ms <= 2000; ms += 200) a.Observe(n * 3000 + ms, ms, true);
            a.Interrupt();
        }
        Assert.False(a.Browsing);
        Assert.True(b.Browsing);
        b.CopyFrom(a);
        Assert.False(b.Browsing);
        b.Select(MediaKind.Video);
        Assert.True(b.Browsing);
        Assert.False(a.Browsing);
    }

    private static PlaybackArrows PhotoFirst()
    {
        var arrows = new PlaybackArrows();
        arrows.Select(MediaKind.Picture);
        arrows.Select(MediaKind.Video);
        return arrows;
    }
}
