using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Viewer.Core;

namespace Viewer.App;

internal partial class SplitView
{
    private GridSplitter? _hovered;
    private bool _dragging;

    private void AddDivider(PaneDivider edge)
    {
        bool vertical = edge.Vertical;
        var divider = new GridSplitter
        {
            Tag = edge,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = vertical ? GridResizeDirection.Columns : GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Focusable = false,
            Cursor = vertical ? Cursors.SizeWE : Cursors.SizeNS,
            ToolTip = "드래그로 크기 조절 · 두 번 클릭으로 균등하게"
        };
        Grid.SetColumn(divider, vertical ? 2 * edge.Line - 1 : edge.Offset * 2);
        Grid.SetRow(divider, vertical ? edge.Offset * 2 : 2 * edge.Line - 1);
        if (vertical) Grid.SetRowSpan(divider, edge.Span * 2 - 1);
        else Grid.SetColumnSpan(divider, edge.Span * 2 - 1);
        divider.MouseEnter += (_, _) => ShowDivider(divider);
        divider.DragStarted += (_, _) => { _dragging = true; HideDivider(); };
        divider.DragCompleted += (_, _) => _dragging = false;
        divider.PreviewMouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left) return;
            e.Handled = true;
            RenderLayout(true);
        };
        Cells.Children.Add(divider);
    }

    internal bool TrackDivider(FrameworkElement root, Point? point)
    {
        if (_closed || _dragging || MergeMenu.IsOpen || point is not Point mouse)
        { HideDivider(); return false; }
        if (_hovered != null && EdgePopup.IsOpen)
        {
            var middle = _hovered.TranslatePoint(new Point(_hovered.ActualWidth / 2, _hovered.ActualHeight / 2), root);
            if (EdgePopup.IsMouseOver || JoinEdge.IsMouseCaptureWithin ||
                Math.Abs(mouse.X - middle.X) <= 33 && Math.Abs(mouse.Y - middle.Y) <= 20) return true;
        }
        foreach (var divider in Cells.Children.OfType<GridSplitter>())
        {
            var rect = new Rect(divider.TranslatePoint(new Point(), root), divider.RenderSize);
            if (!rect.Contains(mouse)) continue;
            ShowDivider(divider);
            return true;
        }
        HideDivider();
        return false;
    }

    private void ShowDivider(GridSplitter divider)
    {
        if (_dragging || _closed || MergeMenu.IsOpen || _hovered == divider) return;
        HideDivider();
        _hovered = divider;
        divider.Background = (Brush)FindResource("Pinned");
        if (Comparing || divider.Tag is not PaneDivider { CanMerge: true } edge) return;
        int keep = Keeper(edge);
        JoinEdge.ToolTip = $"{edge.First + 1}번과 {edge.Second + 1}번 병합 · {keep + 1}번 유지 · 우클릭으로 분리";
        EdgePopup.PlacementTarget = divider;
        EdgePopup.IsOpen = true;
    }

    internal void HideDivider()
    {
        if (_hovered != null) _hovered.Background = Brushes.Transparent;
        _hovered = null;
        EdgePopup.IsOpen = false;
        EdgePopup.PlacementTarget = null;
    }

    private int Keeper(PaneDivider edge)
    {
        var a = _slots[edge.First];
        var b = _slots[edge.Second];
        if (a.Current == null && b.Current != null) return edge.Second;
        if (a.Current != null && b.Current == null) return edge.First;
        return Active == b ? edge.Second : edge.First;
    }

    private void JoinEdgeClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_closed || Comparing || _hovered?.Tag is not PaneDivider { CanMerge: true } edge) return;
        int keep = Keeper(edge);
        if (!_layout.Merge(keep, keep == edge.First ? edge.Second : edge.First)) return;
        Activate(_slots[keep]);
        RenderLayout();
    }

    internal void PaneContext(MediaPane pane, MouseButtonEventArgs e)
    {
        if (_closed || Comparing || !_panes.Contains(pane)) return;
        Activate(pane);
        if (!_layout.Places.Any(p => p.Slot == _slots.IndexOf(pane) && p.Merged)) return;
        e.Handled = true;
        ShowMergeMenu(fromPane: true);
    }
}
