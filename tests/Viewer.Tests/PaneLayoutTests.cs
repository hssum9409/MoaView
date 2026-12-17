using Viewer.Core;

namespace Viewer.Tests;

public class PaneLayoutTests
{
    [Theory]
    [InlineData(0, 1, 0, 0, 2, 1)]
    [InlineData(1, 0, 0, 0, 2, 1)]
    [InlineData(2, 3, 0, 1, 2, 1)]
    [InlineData(3, 2, 0, 1, 2, 1)]
    [InlineData(0, 2, 0, 0, 1, 2)]
    [InlineData(2, 0, 0, 0, 1, 2)]
    [InlineData(1, 3, 1, 0, 1, 2)]
    [InlineData(3, 1, 1, 0, 1, 2)]
    public void GridCanKeepEitherSideOfAnySharedEdge(int keep, int hide, int x, int y, int width, int height)
    {
        var plan = new PaneLayout(4);
        Assert.True(plan.Merge(keep, hide));
        Assert.Equal(3, plan.Places.Count);
        Assert.Contains(new PanePlace(keep, x, y, width, height), plan.Places);
        Assert.DoesNotContain(plan.Places, p => p.Slot == hide);
        Assert.Empty(plan.Neighbors(keep));
        Assert.True(plan.Separate(keep));
        Assert.Equal(new PaneLayout(4).Places, plan.Places);
    }

    [Theory]
    [InlineData(0, 1, 2, 3)]
    [InlineData(1, 3, 2, 0)]
    public void SeparateEitherPairIndependently(int a, int b, int c, int d)
    {
        var plan = new PaneLayout(4);
        Assert.True(plan.Merge(a, b));
        Assert.True(plan.Merge(c, d));
        Assert.Equal(2, plan.Places.Count);
        Assert.False(plan.Merge(a, c));
        Assert.True(plan.Separate(a));
        Assert.True(plan.Places.Single(p => p.Slot == c).Merged);
        Assert.False(plan.Separate(a));
        plan.SeparateAll();
        Assert.Equal(new PaneLayout(4).Places, plan.Places);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void ThreeColumnsCanMergeBothWays(int keep, int hide)
    {
        var plan = new PaneLayout(3);
        Assert.False(plan.Merge(0, 2));
        Assert.True(plan.Merge(keep, hide));
        Assert.Equal(2, plan.Places.Count);
        Assert.Equal(2, plan.Places.Single(p => p.Slot == keep).Width);
        Assert.True(plan.Separate(keep));
        Assert.Equal(new[] { 0, 1, 2 }, plan.Places.Select(p => p.Slot));
    }

    [Fact]
    public void CannotCoverDiagonallyOrHideTheLastTwoOrUseAnUnknownSlot()
    {
        var plan = new PaneLayout(4);
        Assert.False(plan.Merge(0, 3));
        Assert.False(plan.Merge(1, 2));
        Assert.False(plan.Merge(0, 0));
        Assert.False(plan.Merge(0, -1));
        Assert.False(plan.Merge(4, 0));
        Assert.True(plan.Merge(1, 3));
        Assert.False(plan.Merge(3, 2));
        Assert.False(plan.Merge(2, 3));
        Assert.False(plan.Merge(0, 1));
        Assert.False(new PaneLayout(2).Merge(0, 1));
    }

    [Fact]
    public void CrossingHasFourSeparateButtonsAndTheyNeverCrossAMergedPicture()
    {
        var layout = new PaneLayout(4);
        Assert.Equal(new[] { (0, 1), (2, 3), (0, 2), (1, 3) },
            layout.Dividers().Where(d => d.CanMerge).Select(d => (d.First, d.Second)));
        layout.Merge(1, 3);
        var remaining = Assert.Single(layout.Dividers(), d => d.CanMerge);
        Assert.Equal((0, 2), (remaining.First, remaining.Second));
        Assert.DoesNotContain(layout.Dividers(), d => !d.Vertical && d.Offset == 1);
        layout.Merge(2, 0);
        var middle = Assert.Single(layout.Dividers());
        Assert.True(middle.Vertical);
        Assert.False(middle.CanMerge);
        Assert.Equal(2, middle.Span);
    }

    [Fact]
    public void ThreeColumnButtonsFollowTheirSharedBorders()
    {
        var layout = new PaneLayout(3);
        Assert.Equal(new[] { (0, 1), (1, 2) }, layout.Dividers().Select(d => (d.First, d.Second)));
        layout.Merge(1, 0);
        var remaining = Assert.Single(layout.Dividers());
        Assert.False(remaining.CanMerge);
        Assert.Equal(2, remaining.Line);
        Assert.False(Assert.Single(new PaneLayout(2, true).Dividers()).CanMerge);
    }
}
