using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace Viewer.App;

// Popups have their own HWND, so the controls remain clickable above LibVLC
// and the HDR surface. Moving a bar here removes its footprint from the photo.
internal sealed class OverlayBar
{
    private readonly FrameworkElement _bar;
    private readonly Panel _dock;
    private readonly int _index;
    private readonly Popup _popup = new()
    {
        Placement = PlacementMode.Relative,
        StaysOpen = true,
        AllowsTransparency = true,
        PopupAnimation = PopupAnimation.None,
        Focusable = false
    };
    private Point? _origin;
    internal bool Open => _popup.IsOpen;
    internal bool Captured => _bar.IsMouseCaptureWithin;
    internal bool Floating => _popup.Child != null;
    internal double Height => _bar.ActualHeight;
    internal double Width => _bar.ActualWidth;

    internal OverlayBar(FrameworkElement bar, bool floating = false)
    {
        _bar = bar;
        _dock = (Panel)bar.Parent;
        _index = _dock.Children.IndexOf(bar);
        ControllerFocus.Attach(bar, _dock);
        TextElement.SetFontFamily(bar, new FontFamily("Segoe UI Variable Text, Malgun Gothic"));
        TextElement.SetFontSize(bar, 13);
        TextElement.SetForeground(bar, (Brush)bar.FindResource("Light"));
        Float(floating);
    }

    internal void Float(bool floating)
    {
        if (Floating == floating) return;
        if (floating)
        {
            _dock.Children.Remove(_bar);
            _popup.Child = _bar;
        }
        else
        {
            Hide();
            _popup.Child = null;
            _bar.ClearValue(FrameworkElement.WidthProperty);
            _dock.Children.Insert(Math.Min(_index, _dock.Children.Count), _bar);
        }
    }

    internal void Hide()
    {
        if (_popup.IsOpen) _popup.IsOpen = false;
        _popup.PlacementTarget = null;
        _origin = null;
    }

    internal void Show(FrameworkElement anchor, double gap = 0, bool top = false, bool compact = false, double bottomInset = 0)
    {
        if (!Floating || !anchor.IsVisible || !anchor.IsLoaded || anchor.ActualWidth <= 2 * gap ||
            anchor.ActualHeight <= 2 * gap || PresentationSource.FromVisual(anchor) == null)
        { Hide(); return; }
        if (!compact) _bar.Width = Math.Floor(anchor.ActualWidth - 2 * gap);
        _bar.Measure(new Size(anchor.ActualWidth, double.PositiveInfinity));
        double y = top ? gap : Math.Max(0, anchor.ActualHeight - gap - bottomInset - _bar.DesiredSize.Height);
        var origin = anchor.PointToScreen(new Point(0, 0));
        _popup.PlacementTarget = anchor;
        _popup.HorizontalOffset = gap;
        _popup.VerticalOffset = y;
        if (_origin != origin && _popup.IsOpen)
        {
            // A relative popup otherwise stays behind when the host window moves.
            _popup.HorizontalOffset = gap + .01;
            _popup.HorizontalOffset = gap;
        }
        _origin = origin;
        _popup.IsOpen = true;
    }
}
