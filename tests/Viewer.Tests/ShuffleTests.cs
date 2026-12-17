using Viewer.Core;

namespace Viewer.Tests;

public sealed class ShuffleTests
{
    [Fact]
    public void PresenterCanPreviewNextWithoutChangingHistory()
    {
        var order = new ShuffleOrder([1, 2, 3], 0, new Random(57));
        for (int i = 0; i < 42; i++)
        {
            int before = order.Current;
            int next = order.Peek(true);
            Assert.Equal(next, order.Peek(true));
            Assert.Equal(before, order.Current);
            Assert.Equal(next, order.Move(1, true));
            if (i == 0) Assert.False(order.CanGoBack);
        }
        int previous = order.Current;
        order.Move(-1, true);
        Assert.Equal(previous, order.Peek(true));
    }

    [Fact]
    public void ExcludedStartingVideoIsNotPartOfPhotoHistory()
    {
        var order = new ShuffleOrder([1, 3, 5], 7);
        Assert.Equal(7, order.Current);
        var first = order.Move(1, true);
        Assert.Contains(first, new[] { 1, 3, 5 });
        Assert.False(order.CanGoBack);
        Assert.Equal(-1, order.Move(-1, true));
        Assert.NotEqual(first, order.Move(1, true));
        Assert.Equal(first, order.Move(-1, true));
    }

    [Fact]
    public void NonRepeatingStartsAtCurrentAndHonoursHistory()
    {
        int[] choices = [0, 1, 4, 9, 20];
        for (int seed = 0; seed < 100; seed++)
        {
            var order = new ShuffleOrder(choices, 4, new Random(seed));
            Assert.Equal(-1, order.Move(-1, false));
            int next = order.Move(1, false);
            Assert.Equal(4, order.Move(-1, false));
            Assert.Equal(next, order.Move(1, false));
            var seen = new HashSet<int> { 4, next };
            while (order.CanAdvance(false)) Assert.True(seen.Add(order.Move(1, false)));
            Assert.Equal(choices, seen.Order().ToArray());
            Assert.Equal(-1, order.Move(1, false));
        }
    }

    [Fact]
    public void RepeatedRoundsDoNotRevisitTheLastItemAtTheBoundary()
    {
        int[] photos = [2, 4, 5, 8];
        var order = new ShuffleOrder(photos, 0, new Random(547));
        for (int pass = 0; pass < 100; pass++)
        {
            var seen = new HashSet<int>();
            foreach (int _ in photos)
            {
                int before = order.Current;
                int photo = order.Move(1, true);
                Assert.NotEqual(before, photo);
                Assert.True(seen.Add(photo));
            }
            Assert.Equal(photos, seen.Order().ToArray());
        }
    }

    [Fact]
    public void EmptyAndSinglePhotoCasesHaveNoSelfLoop()
    {
        Assert.Equal(-1, new ShuffleOrder([], 4).Move(1, true));
        Assert.Equal(-1, new ShuffleOrder([1], 1).Move(1, true));
        var order = new ShuffleOrder([7], 9);
        Assert.Equal(7, order.Move(1, false));
        Assert.Equal(-1, order.Move(1, true));
    }
}
