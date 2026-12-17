using Viewer.Core;
namespace Viewer.Tests;

public class ViewportTests
{
    [Theory]
    [InlineData(960, 540, 1920, 1080, 1)]
    [InlineData(150, 300, 1200, 780, 1.5)]
    [InlineData(3000, 4000, 1000, 800, 2)]
    public void FitFillsOneAxisWithoutCropping(double w, double h, double width, double height, double dpi)
    {
        var view = new Viewport();
        view.Resize(w, h, width, height, dpi);
        Assert.Equal(Math.Min(width / w, height / h), view.LogicalScale, 8);
        Assert.False(view.CanPan);
        view.Rotate();
        Assert.Equal(Math.Min(width / h, height / w), view.LogicalScale, 8);
        view.Fit(SizingMode.Actual);
        Assert.Equal(1, view.Scale);
    }

    [Fact]
    public void MovingBetweenDifferentDpisKeepsPhysicalZoomAndPan()
    {
        var view = new Viewport();
        view.Resize(4800, 3200, 900, 630, 1);
        view.Fit(SizingMode.Actual);
        view.Pan(140, -85);
        foreach (double scale in new[] { 1.25, 1.5, 1.75, 2, 1 })
        {
            view.Resize(4800, 3200, 900, 630, scale);
            Assert.Equal(1, view.LogicalScale * scale, 7);
            Assert.Equal(140, view.X * scale, 7);
            Assert.Equal(-85, view.Y * scale, 7);
        }
    }

    [Fact]
    public void AtHighDpiFitUsesPhysicalPixelsAndActualIsOneToOne()
    {
        var view = new Viewport();
        view.Resize(4000, 3000, 1000, 750, 2);
        Assert.Equal(0.5, view.Scale, 5);
        view.Fit(SizingMode.Actual);
        Assert.Equal(1, view.Scale);
        view.Pan(3000, -4000);
        Assert.Equal((500, -375), (view.X, view.Y));
    }

    [Fact]
    public void ZoomKeepsThePixelUnderThePointerFixed()
    {
        var view = new Viewport();
        view.Resize(1000, 800, 1000, 800, 1);
        view.Zoom(2, 150, -80);
        Assert.Equal((-150, 80), (view.X, view.Y));
        view.Zoom(0.5, 150, -80);
        Assert.Equal((0, 0), (view.X, view.Y));
    }

    [Fact]
    public void RotationSwapsFitAxes()
    {
        var view = new Viewport();
        view.Resize(1000, 500, 1000, 500, 1);
        view.Rotate();
        Assert.Equal(0.5, view.Scale);
        view.Fit(SizingMode.Width);
        Assert.Equal(2, view.Scale);
    }
}
