using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

internal partial class BookView : UserControl, IWorkspace
{
    internal sealed record Page(int Index, string Name, string Folder, Visibility Boundary, int Ordinal);
    private readonly DecoderClient _reader = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly HashSet<Image> _visible = [];
    private readonly FileStamp? _archive;
    private readonly bool _repeatGif;
    private readonly DispatcherTimer _clock = new();
    private CancellationTokenSource _load = new();
    private MainWindow.Shown? _photo;
    private Viewport _view = new();
    private Point? _drag;
    private int _frame, _played;
    private bool _closed, _scrolling;
    private ScrollViewer? _scroll;
    private readonly ArchivePicture[] _pictures;
    private Page[]? _entries;
    internal Page[] Entries => _entries ??= CreateRows();
    internal int Index { get; private set; }
    internal int MountedImages => _visible.Count;
    internal int LoadedImages => _visible.Count(i => i.Source != null);
    internal bool Vertical => Pages.Visibility == Visibility.Visible;
    internal OverlayBar Footer { get; }

    internal BookView(IEnumerable<ArchivePicture> pictures, FileStamp? archive, bool repeatGif)
    {
        InitializeComponent();
        Footer = new OverlayBar(BookToolbar);
        _archive = archive;
        Shelf.Visibility = archive == null ? Visibility.Collapsed : Visibility.Visible;
        _repeatGif = repeatGif;
        _pictures = pictures as ArchivePicture[] ?? pictures.ToArray();
        Total.Text = "/ " + _pictures.Length.ToString("N0");
        _clock.Tick += async (_, _) => await Animate();
    }

    // Folder headings only appear in the continuous view or folder navigation.
    private Page[] CreateRows()
    {
        string? last = null;
        return _pictures.Select((picture, i) =>
        {
            string folder = Path.GetDirectoryName(picture.Name) ?? "";
            bool heading = last != folder && folder != "";
            last = folder;
            return new Page(i, picture.Name, Path.GetFileName(folder), heading ? Visibility.Visible : Visibility.Collapsed, picture.Ordinal);
        }).ToArray();
    }

    private void UpdatePosition(int index)
    {
        Index = index;
        Jump.Text = (index + 1).ToString();
        string name = _pictures[index].Name;
        PageTitle.Text = Path.GetFileName(name);
        PageTitle.ToolTip = name;
    }

    private Task<MainWindow.Shown> Decode(int index, int frame, int edge, CancellationToken token)
    {
        var page = _pictures[index];
        var stamp = _archive ?? FileStamp.Inspect(page.Name);
        return MainWindow.ReadFrame(_reader, stamp, frame, edge, token, false, page.Ordinal);
    }

    internal async Task Show(int index, bool vertical)
    {
        if (_closed || _pictures.Length == 0) return;
        index = Math.Clamp(index, 0, _pictures.Length - 1);
        _clock.Stop();
        _load.Cancel();
        _load.Dispose();
        _load = new();
        var token = _load.Token;
        UpdatePosition(index);
        _photo = null;
        Photo.Source = null;
        _frame = _played = 0;
        Pages.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
        SinglePage.Visibility = PageZoom.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        One.Foreground = (Brush)FindResource(vertical ? "Light" : "Accent");
        Many.Foreground = (Brush)FindResource(vertical ? "Accent" : "Light");
        if (vertical)
        {
            _scrolling = true;
            Pages.ItemsSource = Entries;
            Pages.UpdateLayout();
            Pages.SelectedIndex = index;
            Pages.ScrollIntoView(Entries[index]);
            Pages.UpdateLayout();
            if (Pages.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem item && _scroll != null)
            {
                var point = item.TranslatePoint(new Point(), Pages);
                _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + point.Y);
            }
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            if (!token.IsCancellationRequested) _scrolling = false;
            return;
        }
        _scrolling = false;
        Pages.ItemsSource = null;
        foreach (var image in _visible.ToArray()) Release(image);
        Notice.Text = "읽는 중…";
        try
        {
            var page = await Decode(index, 0, 0, token);
            if (token.IsCancellationRequested) return;
            _view = new Viewport();
            _photo = page;
            Notice.Text = "";
            Photo.Source = page.Bitmap;
            Photo.Width = page.Info.Width;
            Photo.Height = page.Info.Height;
            RenderPage();
            Schedule();
        }
        catch (Exception ex) { if (!token.IsCancellationRequested) Notice.Text = MainWindow.ErrorReason(ex); }
    }

    private void Schedule()
    {
        if (_photo?.Info.Animated != true || _closed) return;
        _clock.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_photo.Delay, 15, 60_000));
        _clock.Start();
    }

    private async Task Animate()
    {
        _clock.Stop();
        if (_photo == null || _closed || Vertical) return;
        var token = _load.Token;
        int next = (_frame + 1) % _photo.Info.Count;
        int limit = _photo.Info.PlaybackLimit(_repeatGif);
        if (next == 0 && limit > 0 && ++_played >= limit) return;
        try
        {
            var page = await Decode(Index, next, 0, token);
            if (token.IsCancellationRequested) return;
            _photo = page;
            _frame = next;
            Photo.Source = page.Bitmap;
            Schedule();
        }
        catch (Exception) { if (!token.IsCancellationRequested) Notice.Text = "애니메이션을 표시할 수 없습니다."; }
    }

    internal void Suspend()
    {
        _clock.Stop();
        _load.Cancel();
        Photo.Source = null;
        _photo = null;
        Footer.Hide();
    }

    public async Task Command(string action)
    {
        if (_closed) return;
        switch (action)
        {
            case "Spread" when Window.GetWindow(this) is MainWindow main:
                await main.OpenComic(_pictures, _archive, Index, _reader);
                break;
            case "Shelf" when _archive is { } stamp && Window.GetWindow(this) is MainWindow owner:
                await owner.BrowseArchive(stamp);
                break;
            case "Single" or "Continuous": await Show(Index, action == "Continuous"); break;
            case "Previous" or "Next": await Show(Index + (action == "Previous" ? -1 : 1), Vertical); break;
            case "Last" when Vertical && _scroll != null:
                // An absolute offset becomes stale as virtual pages replace their
                // placeholder heights. Let the scroll viewer target the end.
                UpdatePosition(_pictures.Length - 1);
                Pages.SelectedIndex = Index;
                _scroll.ScrollToBottom();
                break;
            case "First" or "Last": await Show(action == "First" ? 0 : _pictures.Length - 1, Vertical); break;
            case "PreviousFolder" or "NextFolder":
                int target = Index;
                if (action == "PreviousFolder")
                {
                    while (target > 0 && Entries[target].Boundary != Visibility.Visible) target--;
                    if (target > 0) target--;
                    while (target > 0 && Entries[target].Boundary != Visibility.Visible) target--;
                }
                else while (++target < _pictures.Length && Entries[target].Boundary != Visibility.Visible) { }
                if (target < _pictures.Length) await Show(target, Vertical);
                break;
            case "PageBack" or "PageNext":
                if (!Vertical) await Command(action == "PageNext" ? "Next" : "Previous");
                else if (action == "PageNext") _scroll?.PageDown();
                else _scroll?.PageUp();
                break;
            case "Full" when Window.GetWindow(this) is MainWindow window: await window.Execute("Full"); break;
            case "Width" when Vertical: break;
            case "Fit" or "Width" or "Actual":
                if (Vertical) await Show(Index, false);
                _view.Fit(action == "Actual" ? SizingMode.Actual : action == "Width" ? SizingMode.Width : SizingMode.Fit);
                RenderPage();
                break;
            case "Larger" or "Smaller" when !Vertical:
                _view.Zoom(action == "Larger" ? 1.2 : 1 / 1.2, 0, 0);
                RenderPage();
                break;
        }
    }

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string command }) return;
        e.Handled = true;
        await Command(command);
    }

    private async void JumpKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        if (e.Key == Key.Enter && int.TryParse(Jump.Text, out var n)) await Show(n - 1, Vertical);
        else UpdatePosition(Index);
        Window.GetWindow(this)?.Focus();
    }

    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_closed || e.OriginalSource is not ScrollViewer scroller) return;
        _scroll = scroller;
        if (_scrolling || !Vertical || Jump.IsKeyboardFocusWithin) return;
        // A recycled page can grow after the jump. Keep the bottom anchored
        // only when it was already in view and the reader did not scroll up.
        if (Index == _pictures.Length - 1 && Pages.SelectedIndex == Index && e.ViewportHeightChange == 0 &&
            e.VerticalChange >= 0 && e.ExtentHeightChange > e.VerticalChange)
        {
            double previousEnd = e.ExtentHeight - e.ExtentHeightChange - e.ViewportHeight;
            if (Math.Abs(previousEnd - (e.VerticalOffset - e.VerticalChange)) < 1)
            {
                scroller.ScrollToBottom();
                return;
            }
        }
        foreach (var image in _visible)
        {
            if (image.DataContext is not Page page || !Pages.IsAncestorOf(image)) continue;
            double y = image.TranslatePoint(new Point(), Pages).Y;
            if (y <= Pages.ActualHeight / 2 && y + image.ActualHeight > Pages.ActualHeight / 2)
            { UpdatePosition(page.Index); break; }
        }
    }

    private void Unrealized(object sender, RoutedEventArgs e) => Release((Image)sender);
    private void Realized(object sender, RoutedEventArgs e) => Load((Image)sender);
    private void Recycled(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Image { IsLoaded: true } image) Load(image);
    }
    private void Release(Image image)
    {
        _visible.Remove(image);
        if (image.Tag is CancellationTokenSource cts) { cts.Cancel(); cts.Dispose(); }
        image.Tag = null;
        image.Source = null;
    }

    // Recycling clears the bitmap and cancels its worker request. No decoded
    // pages are retained outside the current viewport and its small lookahead.
    private async void Load(Image image)
    {
        Release(image);
        if (_closed || !Vertical || image.DataContext is not Page page || image.Parent is not Grid parent) return;
        _visible.Add(image);
        var caption = (TextBlock)parent.Children[0];
        caption.Text = "읽는 중…";
        parent.MinHeight = 300;
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        image.Tag = cancel;
        var token = cancel.Token;
        try
        {
            var picture = await Decode(page.Index, 0, 4096, token);
            token.ThrowIfCancellationRequested();
            double width = ActualWidth * VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (picture.Bitmap.PixelWidth < width && picture.Bitmap.PixelWidth < picture.Info.Width &&
                picture.Info.Height > picture.Info.Width)
                picture = await Decode(page.Index, 0, Math.Min(32768, (int)Math.Ceiling(width * picture.Info.Height / picture.Info.Width)), token);
            if (token.IsCancellationRequested || image.Tag != cancel) return;
            image.Source = picture.Bitmap;
            caption.Text = "";
            parent.MinHeight = 0;
        }
        catch (Exception ex) { if (!token.IsCancellationRequested) caption.Text = Path.GetFileName(page.Name) + "\n" + MainWindow.ErrorReason(ex); }
    }

    private void RenderPage()
    {
        if (_photo == null || SinglePage.ActualWidth <= 0 || SinglePage.ActualHeight <= 0) return;
        double w = _photo.Info.Width, h = _photo.Info.Height;
        _view.Resize(w, h, SinglePage.ActualWidth, SinglePage.ActualHeight, VisualTreeHelper.GetDpi(this).DpiScaleX);
        double scale = _view.LogicalScale;
        Photo.RenderTransform = new MatrixTransform(scale, 0, 0, scale,
            (SinglePage.ActualWidth - w * scale) / 2 + _view.X, (SinglePage.ActualHeight - h * scale) / 2 + _view.Y);
        SinglePage.Cursor = _view.CanPan ? Cursors.Hand : Cursors.Arrow;
    }
    private void PageResized(object sender, SizeChangedEventArgs e) => RenderPage();
    private async void Wheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { await Command(e.Delta > 0 ? "Previous" : "Next"); return; }
        var p = e.GetPosition(SinglePage);
        _view.Zoom(Math.Pow(1.2, e.Delta / 120d), p.X - SinglePage.ActualWidth / 2, p.Y - SinglePage.ActualHeight / 2);
        RenderPage();
    }
    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        if (!_view.CanPan) return;
        _drag = e.GetPosition(SinglePage);
        SinglePage.CaptureMouse();
    }
    private void Drag(object sender, MouseEventArgs e)
    {
        if (_drag is not { } old || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(SinglePage);
        _view.Pan(pos.X - old.X, pos.Y - old.Y);
        _drag = pos;
        RenderPage();
    }
    private void EndDrag(object sender, MouseButtonEventArgs e) { _drag = null; SinglePage.ReleaseMouseCapture(); }

    public ValueTask DisposeAsync()
    {
        Footer.Hide();
        _closed = true;
        _clock.Stop();
        _load.Cancel();
        _lifetime.Cancel();
        foreach (var image in _visible.ToArray()) Release(image);
        _load.Dispose();
        _lifetime.Dispose();
        _reader.Dispose();
        Photo.Source = null;
        _photo = null;
        return ValueTask.CompletedTask;
    }
}
