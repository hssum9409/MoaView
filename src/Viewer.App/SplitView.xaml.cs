using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

internal partial class SplitView : UserControl, IWorkspace
{
    private readonly List<MediaPane> _slots = [];
    private PaneLayout _layout = new(2);
    private int _preset;
    internal OverlayBar Footer { get; }
    internal MediaPane? First => _slots.FirstOrDefault();
    internal bool UsesFolder(string folder) => _slots.Any(p =>
        string.Equals(Path.GetDirectoryName(p.Current), folder, StringComparison.OrdinalIgnoreCase));
    private readonly List<MediaPane> _panes = [];
    private readonly VideoPlayback _original;
    private readonly DispatcherTimer _clock = new();
    private bool _closed, _ticking, _alternate;
    private int _seconds;
    internal readonly ViewerSettings Preferences;
    internal IReadOnlyList<MediaPane> Panes => _panes;
    internal MediaPane Active { get; private set; } = null!;
    internal bool Comparing { get; }
    internal bool RandomSlides { get; private set; }
    internal bool Linked => Link.IsChecked == true;
    internal bool Running => _panes.Any(p => p.Sliding);

    internal SplitView(ViewerSettings settings, VideoPlayback original, bool comparing)
    {
        Preferences = settings;
        _original = original;
        Comparing = comparing;
        _seconds = settings.Interval;
        RandomSlides = settings.ShuffleSlides;
        InitializeComponent();
        ControllerFocus.Attach(MergeActions, this);
        Footer = new OverlayBar(DeckToolbar);
        Link.IsChecked = comparing;
        if (Comparing)
        {
            LayoutTools.Visibility = SlideTools.Visibility = Visibility.Collapsed;
            Hint.Text = "휠로 확대 · 드래그로 이동 · 두 번 클릭으로 원본 크기";
        }
        SizeChanged += (_, _) =>
        {
            Hint.Visibility = ActualWidth >= (Comparing ? 710 : 1100) ? Visibility.Visible : Visibility.Collapsed;
            EqualButton.Visibility = ActualWidth >= 870 ? Visibility.Visible : Visibility.Collapsed;
            Link.Visibility = Comparing || ActualWidth >= 935 ? Visibility.Visible : Visibility.Collapsed;
            Shuffle.Visibility = ActualWidth >= 790 ? Visibility.Visible : Visibility.Collapsed;
        };
        _clock.Tick += async (_, _) =>
        {
            if (_ticking || _closed) return;
            _ticking = true;
            try { await Task.WhenAll(_panes.ToArray().Select(p => p.Tick())); }
            finally { _ticking = false; UpdateControls(); }
        };
    }

    internal Task ArrangePanes(int count, bool alternate = false)
    {
        if (_closed || count is < 2 or > 4) return Task.CompletedTask;
        _preset = count;
        _alternate = alternate;
        _layout = new PaneLayout(count, alternate);
        while (_slots.Count < _layout.Capacity)
        {
            var pane = new MediaPane(this, _slots.Count + 1);
            _original.ConfigureSibling(pane.Video);
            _slots.Add(pane);
            Cells.Children.Add(pane);
        }
        RenderLayout(true, alternate && count == 3);
        return Task.CompletedTask;
    }

    private void RenderLayout(bool rebuild = false, bool wide = false)
    {
        HideDivider();
        MergeMenu.IsOpen = false;
        _panes.Clear();
        _panes.AddRange(_layout.Places.Select(p => _slots[p.Slot]));
        foreach (var pane in _slots) pane.Cover(!_panes.Contains(pane));
        foreach (var splitter in Cells.Children.OfType<GridSplitter>().ToArray()) Cells.Children.Remove(splitter);
        int columns = _layout.Columns, rows = _layout.Rows;
        if (rebuild)
        {
            Cells.ColumnDefinitions.Clear();
            Cells.RowDefinitions.Clear();
            for (int i = 0; i < columns * 2 - 1; i++)
                Cells.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = wide && i == 0 ? new GridLength(1.7, GridUnitType.Star) : Unit(i),
                    MinWidth = i % 2 == 0 ? (Comparing ? 150 : 184) : 0
                });
            for (int i = 0; i < rows * 2 - 1; i++)
                Cells.RowDefinitions.Add(new RowDefinition { Height = Unit(i), MinHeight = i % 2 == 0 ? 124 : 0 });
        }
        foreach (var place in _layout.Places)
        {
            var pane = _slots[place.Slot];
            Grid.SetRow(pane, 2 * place.Y);
            Grid.SetColumn(pane, 2 * place.X);
            Grid.SetRowSpan(pane, 2 * place.Height - 1);
            Grid.SetColumnSpan(pane, 2 * place.Width - 1);
        }
        foreach (var edge in _layout.Dividers()) AddDivider(edge);
        ArrangeButton.Visibility = _preset == 4 ? Visibility.Collapsed : Visibility.Visible;
        ArrangeButton.ToolTip = _alternate ? "나란히 보기" : _preset == 3 ? "첫 칸 크게 · 오른쪽 위아래로 나누기" : "위아래로 나누기";
        MergeButton.Visibility = _layout.Capacity > 2 ? Visibility.Visible : Visibility.Collapsed;
        Activate(_panes.Contains(Active) ? Active : _panes[0]);
        UpdateControls();
        UpdateLayout();

        static GridLength Unit(int i) => i % 2 == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(9);
    }

    private void ShowMergeMenu(bool fromPane = false)
    {
        HideDivider();
        int slot = _slots.IndexOf(Active);
        var current = _layout.Places.Single(p => p.Slot == slot);
        MergeTitle.Text = $"{slot + 1}번 칸 선택됨";
        MergeActions.Children.Clear();
        foreach (var adjacent in _layout.Neighbors(slot))
        {
            string label = adjacent.X < current.X ? "←   왼쪽" : adjacent.X > current.X ? "→   오른쪽" :
                           adjacent.Y < current.Y ? "↑   위쪽" : "↓   아래쪽";
            Add($"Merge{adjacent.Slot + 1}", $"{label} {adjacent.Slot + 1}번과 병합");
        }
        if (current.Merged) Add("Separate", fromPane ? "분리" : $"{slot + 1}번 칸 다시 나누기");
        if (!fromPane && _layout.Places.Count < _layout.Capacity)
            Add("SeparateAll", $"전체 분리  ·  {_layout.Capacity}칸");
        MergeHint.Text = current.Merged ? "분리하면 가려졌던 칸의 파일과 재생 위치가 돌아옵니다." :
            $"병합하면 {slot + 1}번 칸이 커지고 이웃 칸은 잠시 멈춥니다.";
        MergeMenu.PlacementTarget = fromPane ? Active : MergeButton;
        MergeMenu.Placement = fromPane ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Top;
        MergeMenu.VerticalOffset = fromPane ? 1 : -5;
        MergeMenu.IsOpen = true;

        void Add(string action, string caption)
        {
            MergeActions.Children.Add(new Button
            {
                Tag = action,
                Content = caption,
                ToolTip = caption,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 1, 0, 1),
                Background = (Brush)FindResource("Rail")
            });
        }
    }

    internal void Cycle(int step) => Activate(_panes[(_panes.IndexOf(Active) + step + _panes.Count) % _panes.Count]);

    internal void Activate(MediaPane pane)
    {
        if (_closed || !_panes.Contains(pane)) return;
        if (pane != Active && Window.GetWindow(this) is MainWindow window) window.HideMediaFeedback();
        Active = pane;
        foreach (var item in _panes) item.Highlight(item == pane);
    }

    internal void Sync(MediaPane source)
    {
        if (!Linked || _closed || !source.HasPhoto) return;
        foreach (var item in _panes)
            if (item != source && item.HasPhoto) item.Match(source.View);
    }

    internal void UpdateControls()
    {
        if (_closed) return;
        Brush Color(bool on) => (Brush)FindResource(on ? "Accent" : "Light");
        Two.Foreground = Color(_preset == 2);
        Three.Foreground = Color(_preset == 3);
        Four.Foreground = Color(_preset == 4);
        MergeButton.Foreground = Color(_panes.Count < _layout.Capacity);
        ArrangeButton.Foreground = Color(_alternate);
        Shuffle.Foreground = Color(RandomSlides);
        AllSlides.Content = Running ? "함께 중지" : "함께 시작";
        Interval.Text = $"{_seconds}초";
        if (_clock.Interval != TimeSpan.FromSeconds(_seconds)) _clock.Interval = TimeSpan.FromSeconds(_seconds);
        if (Running && !_clock.IsEnabled) _clock.Start();
        else if (!Running) _clock.Stop();
    }

    public async Task Command(string action)
    {
        if (_closed || _panes.Count == 0) return;
        switch (action)
        {
            case "Split2" or "Split3" or "Split4" when !Comparing: await ArrangePanes(action[^1] - '0'); break;
            case "Equal": RenderLayout(true); break;
            case "Arrangement" when !Comparing && _preset < 4: await ArrangePanes(_preset, !_alternate); break;
            case "MergeMenu" when !Comparing && _layout.Capacity > 2: ShowMergeMenu(); break;
            case "Merge1" or "Merge2" or "Merge3" or "Merge4" when !Comparing:
                if (_layout.Merge(_slots.IndexOf(Active), action[^1] - '1')) RenderLayout();
                break;
            case "Separate" when !Comparing:
                if (_layout.Separate(_slots.IndexOf(Active))) RenderLayout();
                break;
            case "SeparateAll" when !Comparing: _layout.SeparateAll(); RenderLayout(true); break;
            case "Link": Sync(Active); break;
            case "Slide" when !Comparing:
                bool start = !Running;
                _clock.Stop();
                await Task.WhenAll(_slots.ToArray().Select(p => p.Slideshow(start && _panes.Contains(p) && !p.Pinned)));
                if (start && !Running) Hint.Text = "고정을 풀고 파일이 두 개 이상인 폴더를 여세요.";
                break;
            case "Shuffle":
                RandomSlides = !RandomSlides;
                foreach (var pane in _slots) pane.ResetOrder();
                break;
            case "Shorter": _seconds = Math.Max(1, _seconds - 1); break;
            case "Longer": _seconds = Math.Min(120, _seconds + 1); break;
            case "Full" when Window.GetWindow(this) is MainWindow window: await window.Execute("Full"); break;
            default: await Active.Command(action); break;
        }
        UpdateControls();
    }

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Control { Tag: string command }) return;
        e.Handled = true;
        await Command(command);
    }
    private void DragItems(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private async void DropItems(object sender, DragEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } items) return;
            var hit = _panes.FirstOrDefault(p => new Rect(p.RenderSize).Contains(e.GetPosition(p))) ?? Active;
            Activate(hit);
            int first = _panes.IndexOf(hit);
            var ordered = items.All(Directory.Exists) ? FolderCatalog.Normalize(items) : items;
            await Task.WhenAll(ordered.Take(_panes.Count).Select((item, i) => _panes[(first + i) % _panes.Count].Open(item)));
        }
        catch (System.Runtime.InteropServices.COMException) { Hint.Text = "끌어온 파일을 읽을 수 없습니다."; }
    }

    public async ValueTask DisposeAsync()
    {
        _closed = true;
        _clock.Stop();
        MergeMenu.IsOpen = false;
        HideDivider();
        Footer.Hide();
        await Task.WhenAll(_slots.Select(p => p.DisposeAsync().AsTask()));
        _slots.Clear();
        _panes.Clear();
        Cells.Children.Clear();
    }
}
