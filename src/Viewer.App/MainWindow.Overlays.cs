using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Viewer.App;

public partial class MainWindow
{
    private readonly DispatcherTimer _hoverTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(65) };
    private OverlayBar? _dockedBar, _mini, _floating;
    private bool _expandedBar, _atBottom;
    internal Func<Point?>? PointerOverride { get; set; }
    internal bool MiniVisible => _mini?.Open == true;
    internal bool FullBarVisible => _floating?.Open == true;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out System.Drawing.Point screenPoint);

    private void SetupOverlays()
    {
        ControllerFocus.Attach(this, this);
        ControllerFocus.Attach(WebPopup.Child, this);
        _dockedBar = new OverlayBar(Toolbar);
        _mini = new OverlayBar(MiniBar, true);
        MiniBar.Visibility = Visibility.Visible;
        _hoverTimer.Tick += (_, _) => TrackPointer();
        Activated += (_, _) => UpdateOverlays();
        Deactivated += (_, _) => StopOverlays();
        LocationChanged += (_, _) => TrackPointer();
        SizeChanged += (_, _) => TrackPointer();
    }

    private void UpdateOverlays()
    {
        if (_dockedBar == null || _closing) return;
        OverlayBar? target = Workspace switch
        {
            SplitView split => split.Footer,
            BookView book => book.Footer,
            null when Presenter == null && (Welcome.Visibility != Visibility.Visible || _full) => _dockedBar,
            _ => null
        };
        if (!_full && !_settings.CompactControls) target = null;
        if (target != _floating)
        {
            _floating?.Float(false);
            _floating = target;
            _floating?.Float(true);
            _expandedBar = _atBottom = false;
            _mini?.Hide();
        }
        if (_floating == null && Workspace is not (SplitView or DuplicateView) ||
            !IsActive && PointerOverride == null || WindowState == WindowState.Minimized)
        { StopOverlays(); return; }
        if (!_hoverTimer.IsEnabled) _hoverTimer.Start();
        TrackPointer();
    }

    private SplitView? VisibleDeck => Workspace switch
    {
        SplitView s => s,
        DuplicateView d => d.Comparison,
        _ => null
    };

    private void StopOverlays()
    {
        _hoverTimer.Stop();
        _floating?.Hide();
        _mini?.Hide();
        _atBottom = _expandedBar = false;
        if (VisibleDeck is not { } deck) return;
        deck.HideDivider();
        deck.MergeMenu.IsOpen = false;
        foreach (var pane in deck.Panes) pane.HideTools();
    }

    private void ExpandBar()
    {
        _expandedBar = true;
        _atBottom = true;
        TrackPointer();
    }

    private Point? Pointer()
    {
        if (PointerOverride != null) return PointerOverride();
        if (!IsActive || !GetCursorPos(out var p)) return null;
        return PointFromScreen(new Point(p.X, p.Y));
    }

    // Native video windows and WPF popups can receive the mouse instead of the
    // photo grid. Use client-space hit testing for all three surfaces.
    internal void TrackPointer()
    {
        if (!_hoverTimer.IsEnabled || _closing || !Root.IsLoaded || !IsVisible || _mini == null) return;
        Point? point = Pointer();
        bool inside = point is Point mouse && new Rect(Root.RenderSize).Contains(mouse);
        var deck = VisibleDeck;
        bool menu = deck?.MergeMenu.IsOpen == true || MusicPopup.IsOpen;
        bool holding = menu || _floating?.Captured == true || _mini.Captured ||
            Workspace is BookView book && book.Jump.IsKeyboardFocusWithin;
        bool compact = _settings.CompactControls;
        double distance = inside ? Root.ActualHeight - point!.Value.Y : double.PositiveInfinity;
        if (!holding && distance > Math.Max(70, (_floating?.Height ?? 0) + 12)) _expandedBar = false;
        if (_floating != null)
        {
            bool mini = compact && !_expandedBar;
            double reveal = _atBottom ? (mini ? 64 : Math.Max(65, _floating.Height + 12)) : 30;
            _atBottom = holding || distance <= reveal;
            bool show = !_full || !_settings.AutoHideFullscreen || _atBottom;
            if (mini && show)
            {
                _floating.Hide();
                var pane = deck?.Active;
                bool video = pane != null ? pane.Video.Session != null : Workspace == null && HasPlayback;
                bool play = pane?.CanPlay ?? (video || Workspace == null && _image?.Info.Animated == true);
                MiniPlay.Visibility = ShowIf(play);
                MiniSound.Visibility = ShowIf(video);
                MiniSpeaker.Data = (pane?.Muted ?? _isMuted) ? SoundOff : SoundOn;
                MiniPlayback.Data = (pane?.Playing ?? (_videoPlayer.Session?.IsPlaying ?? _animationPlaying)) ? PauseGlyph : PlayGlyph;
                MiniSlide.Visibility = ShowIf(Workspace is null or SplitView { Comparing: false });
                MiniSlide.Foreground = (Brush)FindResource((deck?.Running ?? _slides) ? "Accent" : "Light");
                _mini.Show(Root, 12, compact: true);
            }
            else
            {
                _mini.Hide();
                if (show) _floating.Show(Root);
                else _floating.Hide();
            }
        }
        if (deck == null) return;
        if (!deck.IsVisible) { deck.HideDivider(); foreach (var pane in deck.Panes) pane.HideTools(); return; }
        var captured = deck.Panes.FirstOrDefault(p => p.Footer.Captured || p.Header.Captured);
        bool onDivider = deck.TrackDivider(Root, !menu && captured == null && inside ? point : null);
        foreach (var pane in deck.Panes)
        {
            var box = new Rect(pane.TranslatePoint(new Point(), Root), pane.RenderSize);
            if (captured != null ? captured != pane : onDivider || menu || !inside || !box.Contains(point!.Value))
            { pane.HideTools(); continue; }
            // Leave a clear path to the fullscreen activation edge and to the
            // small controls. Nothing is subtracted from the actual viewport.
            double gap = 0;
            if (_floating != null && box.Bottom >= Root.ActualHeight - 10 &&
                (!compact || _expandedBar || box.Left < _mini.Width + 14))
                gap = compact && !_expandedBar ? 54 : 49;
            pane.ShowTools(gap);
        }
    }
}
