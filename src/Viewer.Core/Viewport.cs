namespace Viewer.Core;

public enum SizingMode { Fit, Width, Actual, Manual }

// X/Y are device-independent offsets from the viewport center. Scale is physical pixels per source pixel.
public sealed class Viewport
{
    private double _w = 1, _h = 1, _screenW = 1, _screenH = 1, _dpi = 1;
    public double Scale { get; private set; } = 1;
    public double X { get; private set; }
    public double Y { get; private set; }
    public int QuarterTurns { get; private set; }
    public int FlipX { get; private set; } = 1;
    public int FlipY { get; private set; } = 1;
    public SizingMode Mode { get; private set; }
    private double Width => QuarterTurns % 2 == 0 ? _w : _h;
    private double Height => QuarterTurns % 2 == 0 ? _h : _w;
    public double LogicalScale => Scale / _dpi;
    public bool Magnified => Mode == SizingMode.Actual || Scale > FitScale + 0.00001;
    public bool CanPan => Width * LogicalScale > _screenW + 0.5 || Height * LogicalScale > _screenH + 0.5;

    public void Resize(double width, double height, double screenWidth, double screenHeight, double dpi)
    {
        if (width <= 0 || height <= 0 || screenWidth <= 0 || screenHeight <= 0 || dpi <= 0) return;
        X *= _dpi / dpi;
        Y *= _dpi / dpi;
        (_w, _h, _screenW, _screenH, _dpi) = (width, height, screenWidth, screenHeight, dpi);
        Recalculate();
    }

    public void Fit(SizingMode mode)
    {
        X = Y = 0;
        Mode = mode;
        Recalculate();
    }

    public void Zoom(double amount, double fromCenterX, double fromCenterY)
    {
        double min = Math.Min(0.02, Math.Min(_screenW / Width, _screenH / Height) * _dpi);
        double max = Math.Max(64, Math.Max(_screenW / Width, _screenH / Height) * _dpi);
        double newScale = Math.Clamp(Scale * amount, min, max);
        double ratio = newScale / Scale;
        X = fromCenterX + (X - fromCenterX) * ratio;
        Y = fromCenterY + (Y - fromCenterY) * ratio;
        Mode = SizingMode.Manual;
        Scale = newScale;
        Clamp();
    }

    public void Pan(double dx, double dy) { X += dx; Y += dy; Clamp(); }
    private double FitScale => Math.Min(_screenW / Width, _screenH / Height) * _dpi;

    // Match the subject's relative location and magnification, even when
    // comparing different resolutions in unequal panes.
    public void Synchronize(Viewport source)
    {
        if (source == this) return;
        if (source.Mode != SizingMode.Manual)
            Fit(source.Mode);
        else
        {
            Mode = SizingMode.Manual;
            Scale = FitScale * (source.Scale / source.FitScale);
        }
        X = source.X * (Width * LogicalScale) / (source.Width * source.LogicalScale);
        Y = source.Y * (Height * LogicalScale) / (source.Height * source.LogicalScale);
        Clamp();
    }

    public void Rotate()
    {
        QuarterTurns = (QuarterTurns + 1) % 4;
        (FlipX, FlipY) = (FlipY, FlipX);
        (X, Y) = (-Y, X);
        Recalculate();
    }
    public void Mirror(bool horizontal)
    {
        if (horizontal) { FlipX = -FlipX; X = -X; }
        else { FlipY = -FlipY; Y = -Y; }
    }

    private void Recalculate()
    {
        Scale = Mode switch
        {
            SizingMode.Actual => 1,
            SizingMode.Width => _screenW * _dpi / Width,
            SizingMode.Fit => FitScale,
            _ => Scale
        };
        Clamp();
    }
    private void Clamp()
    {
        double dx = Math.Max(0, (Width * LogicalScale - _screenW) / 2);
        double dy = Math.Max(0, (Height * LogicalScale - _screenH) / 2);
        X = Math.Clamp(X, -dx, dx);
        Y = Math.Clamp(Y, -dy, dy);
    }
}
