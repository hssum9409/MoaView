using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Viewer.Core;

namespace Viewer.App;

internal partial class ReadingView
{
    private sealed record Choice(string Label, ReadingPoint At, string Page);
    private string _tab = "Contents";
    private Point? _pressed;
    private Vector _pan;
    private bool _scrubbing;
    private readonly PdfPageWheel _pageWheel = new();
    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private void Active(Button button, bool active) => button.Background = active ? _colors.Hover : Brushes.Transparent;

    private void UpdateControls()
    {
        PageLabel.Content = _spread.HasSecond ? $"{_spread.First + 1}–{_spread.Last + 1} / {Count}" : $"{Index + 1} / {Count}";
        bool reverse = OptionsNow.Reverse;
        bool back = _spread.Previous != _spread.First, forward = _spread.Next != _spread.First;
        Prev.IsEnabled = Left.IsEnabled = reverse ? forward : back;
        Next.IsEnabled = Right.IsEnabled = reverse ? back : forward;
        Prev.ToolTip = reverse ? "다음 쪽 (←)" : "이전 쪽 (←)";
        Next.ToolTip = reverse ? "이전 쪽 (→)" : "다음 쪽 (→)";
        ProgressDirection.ScaleX = reverse ? -1 : 1;
        Pair.ToolTip = _two ? "한 쪽 보기" : "두 쪽 보기";
        ReturnPanel.Visibility = Visible(_return != null && !Aside.IsVisible && !Preferences.IsVisible);
        if (_return is { } prior) ReturnButton.Content = $"↶  {PageOf(prior) + 1}쪽으로 돌아가기";
        ScrollMode.Visibility = Visible(IsPdf);
        ScrollMode.ToolTip = Continuous ? "페이지 보기로 돌아가기" : "연속 스크롤로 읽기";
        ScrollMode.Foreground = Continuous ? _colors.Accent : _colors.Ink;
        if (IsPdf) StyleButton.ToolTip = Continuous ? "PDF 보기와 배경 설정 (F2)" : "PDF 보기 · 휠 감도와 쪽 설정 (F2)";
        Active(ScrollMode, Continuous);
        double zoom = Continuous ? PdfFlow.Zoom : _zoom;
        // Leave both scrollbar tracks accessible under the floating controls.
        Chrome.Margin = Continuous ? new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth,
            zoom > 1 ? SystemParameters.HorizontalScrollBarHeight : 0) : default;
        Scale.Content = $"{Math.Round(zoom * 100)}%";
        Scale.ToolTip = Continuous ? "너비 맞춤 (0 / W)" : "화면 맞춤 (0)";
        Active(Pair, _two);
        Active(Film, _thumbnails);
        Active(StyleButton, Preferences.IsVisible);
        Active(TocButton, Aside.IsVisible && _tab != "Search");
        Active(FindButton, Aside.IsVisible && _tab == "Search");
        bool marked = _state.Marks.Any(OnSpread);
        Ribbon.Fill = marked ? _colors.Accent : Brushes.Transparent;
        Active(MarkButton, marked);
        Minus.IsEnabled = _text ? OptionsNow.FontSize > 12 : zoom > 0.5;
        Plus.IsEnabled = _text ? OptionsNow.FontSize < 36 : zoom < 4;
        Strip.Visibility = Visible(_thumbnails);
        PositionBar();
    }

    private bool OnSpread(ReadingPoint point) => PageOf(point) >= _spread.First && PageOf(point) <= _spread.Last;
    private void PositionBar()
    {
        if (Count < 1) return;
        double left = Progress.ActualWidth * (_spread.Last + 1) / Count;
        Fill.Width = left;
        Dot.Margin = new Thickness(Math.Max(0, left - 4), 0, 0, 0);
    }

    private void Flash(string message)
    {
        HintText.Text = message;
        Hint.Visibility = Visibility.Visible;
        _hint.Stop();
        _hint.Start();
    }

    internal void ShowTools()
    {
        if (!_started || Count == 0 || _closed) return;
        if (Chrome.Visibility != Visibility.Visible)
        {
            Chrome.Visibility = Visibility.Visible;
            Hint.Visibility = Visibility.Collapsed;
            UpdateControls();
            if (_thumbnails) _ = DrawStrip(_load.Token);
        }
        _hide.Stop();
        _hide.Start();
    }

    internal void HideTools(bool force = false)
    {
        if (!force && (Aside.IsVisible || Preferences.IsVisible || Jump.IsVisible || Bar.IsMouseOver || Strip.IsMouseOver ||
            Progress.IsMouseOver || _scrubbing || ReturnPanel.IsMouseOver)) return;
        _hide.Stop();
        Chrome.Visibility = Left.Visibility = Right.Visibility = Visibility.Collapsed;
    }

    internal bool Dismiss()
    {
        if (!Aside.IsVisible && !Preferences.IsVisible && !Jump.IsVisible) return false;
        CloseTools();
        return true;
    }

    private void CloseTools()
    {
        Aside.Visibility = Preferences.Visibility = Jump.Visibility = Visibility.Collapsed;
        PageLabel.Visibility = Visibility.Visible;
        Keyboard.Focus(this);
        UpdateControls();
        ShowTools();
    }

    private void OpenAside(string tab)
    {
        bool close = Aside.IsVisible && _tab == tab;
        CloseTools();
        if (close) return;
        _tab = tab;
        Aside.Visibility = Visibility.Visible;
        SearchBox.Visibility = Visible(tab == "Search");
        Active(SearchTab, tab == "Search");
        Active(ContentsTab, tab == "Contents");
        Active(MarksTab, tab == "Marks");
        if (tab == "Search") { SearchBox.Focus(); SearchBox.SelectAll(); }
        else if (_query != null) { _query = null; _ = Go(Index, anchor: _state.Position); }
        FillAside();
        UpdateControls();
    }

    private void FillAside()
    {
        if (!_started || Count < 1) return;
        var list = new List<Choice>();
        void Add(string label, ReadingPoint at) => list.Add(new(label, at, $"{PageOf(at) + 1}쪽"));
        if (_tab == "Marks")
        {
            foreach (var mark in _state.Marks)
            {
                var block = _epub != null && (uint)mark.Block < _epub.Blocks.Count ? _epub.Blocks[mark.Block] : null;
                string label = block?.Text ?? (_pictures == null ? "" : Path.GetFileName(_pictures[PageOf(mark)].Name));
                if (mark.Offset > 0 && mark.Offset < label.Length) label = label[mark.Offset..];
                Add(string.IsNullOrWhiteSpace(label) ? $"책갈피 {list.Count + 1}" : label[..Math.Min(label.Length, 100)], mark);
            }
            AsideInfo.Text = list.Count == 0 ? "B를 눌러 지금 읽는 쪽에 책갈피를 남기세요." : $"책갈피 {list.Count}개  ·  Delete로 삭제";
        }
        else if (_tab == "Search" && _epub != null)
        {
            string term = SearchBox.Text.Trim();
            for (int i = 0; term.Length > 0 && i < _epub.Blocks.Count && list.Count < 300; i++)
            {
                string text = _epub.Blocks[i].Text;
                for (int from = 0; from < text.Length && list.Count < 300;)
                {
                    int hit = text.IndexOf(term, from, StringComparison.OrdinalIgnoreCase);
                    if (hit == -1) break;
                    int begin = Math.Max(0, hit - 8);
                    Add((begin > 0 ? "…" : "") + text[begin..Math.Min(text.Length, hit + term.Length + 35)].Replace('\n', ' '), new(i, hit));
                    from = hit + term.Length;
                }
            }
            AsideInfo.Text = term == "" ? "찾을 단어나 문장을 입력하세요." :
                list.Count == 0 ? "일치하는 내용이 없습니다." : list.Count == 300 ? "앞의 300개 결과" : $"검색 결과 {list.Count}개";
        }
        else if (_epub != null)
        {
            if (_epub.Blocks[0].Kind == "cover") Add("표지", new(0));
            foreach (var section in _epub.Contents) Add(section.Label, new(section.Block));
            AsideInfo.Text = $"{Count}쪽";
        }
        else
        {
            for (int i = 0; i < Count; i++) Add(_pictures != null ? _pictures[i].Name : $"페이지 {i + 1}", new(i));
            AsideInfo.Text = _pictures != null || ImagePages ? $"{Count}장" : $"PDF  ·  {Count}쪽";
        }
        Items.ItemsSource = list;
        int current = _tab == "Search" ? (list.Count > 0 ? 0 : -1) :
            list.FindLastIndex(c => PageOf(c.At) <= _spread.Last);
        Items.SelectedIndex = current;
        if (current >= 0) Items.ScrollIntoView(list[current]);
    }

    private async Task JumpTo(Choice choice)
    {
        if (_tab == "Search") _query = SearchBox.Text.Trim();
        CloseTools();
        await Go(PageOf(choice.At), remember: true, anchor: choice.At);
    }

    private async void ItemUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin &&
            ItemsControl.ContainerFromElement(Items, origin) is ListBoxItem { Content: Choice choice })
        {
            e.Handled = true;
            await JumpTo(choice);
        }
    }

    private async void ItemKey(object sender, KeyEventArgs e)
    {
        if (Items.SelectedItem is not Choice choice) return;
        if (e.Key == Key.Enter) { e.Handled = true; await JumpTo(choice); }
        if (e.Key == Key.Delete && _tab == "Marks")
        {
            e.Handled = true;
            _state.Marks.Remove(choice.At);
            SaveMark();
        }
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_started && _tab == "Search") FillAside();
    }

    private void SaveMark()
    {
        if (!_state.Save()) Flash("읽기 정보를 저장할 수 없습니다.");
        if (Aside.IsVisible) FillAside();
        UpdateControls();
    }

    private async void TextKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        if (e.Key == Key.Enter && sender == SearchBox && Items.SelectedItem is Choice hit) await JumpTo(hit);
        else if (e.Key == Key.Enter && sender == Jump && int.TryParse(Jump.Text, out var number) && number > 0 && number <= Count)
        {
            CloseTools();
            await Go(number - 1, remember: true);
        }
        else if (e.Key == Key.Escape) CloseTools();
        else if (sender == Jump) { Jump.SelectAll(); Flash($"1~{Count}쪽 사이를 입력하세요."); }
    }

    private void BuildOptions()
    {
        Options.Children.Clear();
        void Row(string title, params (string Text, string Tag, bool Selected)[] options)
        {
            var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            line.Children.Add(new TextBlock { Text = title, Width = 80, Margin = new Thickness(5, 0, 0, 0),
                Foreground = _colors.Muted, FontSize = 12 });
            var cells = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            foreach (var (text, tag, selected) in options)
            {
                var b = new Button { Content = text, Tag = tag, ToolTip = title + " · " + text,
                    IsHitTestVisible = tag != "", Focusable = tag != "", FontSize = 12.5, Height = 29,
                    Padding = new Thickness(2, 0, 2, 0), Foreground = selected ? _colors.Accent : _colors.Ink,
                    FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal };
                Active(b, selected);
                cells.Children.Add(b);
            }
            line.Children.Add(cells);
            Options.Children.Add(line);
        }
        var s = OptionsNow;
        if (_text)
        {
            Row("글꼴", ("고딕", "Sans", s.Font == ReadingFont.Sans), ("명조", "Serif", s.Font == ReadingFont.Serif),
                ("책 글꼴", "Publisher", s.Font == ReadingFont.Publisher));
            Row("글자 크기", ("−", "Smaller", false), ($"{s.FontSize}", "", true), ("+", "Larger", false));
            Row("줄 간격", ("−", "Tighter", false), ($"{s.Spacing}%", "", true), ("+", "Looser", false));
            Row("여백", ("좁게", "Margin0", s.Margin == 0), ("보통", "Margin1", s.Margin == 1), ("넓게", "Margin2", s.Margin == 2));
            Row("문단 정렬", ("양쪽", "Justify", s.Justify), ("왼쪽", "AlignLeft", !s.Justify));
        }
        Row(_text ? "종이" : "배경", ("기본", "AutoPaper", s.Paper == Paper.Auto), ("흰색", "White", s.Paper == Paper.White),
            ("미색", "Ivory", s.Paper == Paper.Ivory), ("검정", "Black", s.Paper == Paper.Black));
        if (IsPdf)
        {
            Row("PDF 보기", ("페이지", "Paged", !Continuous), ("연속 스크롤", "Continuous", Continuous));
            if (Continuous) return;
            Row("휠로 넘김", ("1칸", "Wheel1", s.PdfWheelNotches == 1), ("2칸", "Wheel2", s.PdfWheelNotches == 2),
                ("3칸", "Wheel3", s.PdfWheelNotches == 3), ("끔", "Wheel0", s.PdfWheelNotches == 0));
        }
        Row("쪽 보기", ("자동", "AutoPages", s.Mode == PageMode.Auto), ("한 쪽", "Single", s.Mode == PageMode.Single),
            ("두 쪽", "Double", s.Mode == PageMode.Double));
        Row("두 쪽 묶기", ("1 / 2–3 / 4–5", "CoverAlone", !s.PairFromFirst), ("1–2 / 3–4 / 5–6", "PairFirst", s.PairFromFirst));
        if (!_text) Row("가로 쪽", ("함께 펼치기", "KeepPairs", !s.SeparateWide), ("한 장 크게", "SeparateWide", s.SeparateWide));
        Row("읽는 방향", ("왼쪽 → 오른쪽", "Forward", !s.Reverse), ("오른쪽 → 왼쪽", "Reverse", s.Reverse));
        Row("넘김 효과", ("종이", "Animate", s.Animate), ("없음", "Instant", !s.Animate));
    }

    private async Task Change(ReadingStyle style)
    {
        var previous = OptionsNow;
        if (_pressed != null)
        {
            _pressed = null;
            Stage.ReleaseMouseCapture();
        }
        _state.Style = style.Checked();
        if (OptionsNow.Paper != previous.Paper) ApplyInk();
        if (Preferences.IsVisible) BuildOptions();
        await Reflow();
    }

    private async void Clicked(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button button) return;
        e.Handled = true;
        if (button.Tag is int page) await Go(page, remember: true);
        else if (button.Tag is string action) await Command(action);
    }

    public async Task Command(string action)
    {
        if (_closed || !_started || !CanTurn) return;
        _pageWheel.Reset();
        var s = OptionsNow;
        switch (action)
        {
            case "TurnLeft" or "Previous": await Turn(s.Reverse ? 1 : -1); break;
            case "TurnRight" or "Next": await Turn(s.Reverse ? -1 : 1); break;
            case "PageBack" when Continuous: PdfFlow.PageUp(); break;
            case "PageNext" or "Play" when Continuous: PdfFlow.PageDown(); break;
            case "PreviousPage" or "PageBack": await Turn(-1); break;
            case "NextPage" or "PageNext" or "Play": await Turn(1); break;
            case var _ when Count == 0: return;
            case "First" or "Last":
                await Go(action == "First" ? 0 : Count - 1, remember: true,
                    anchor: Continuous && action == "Last" ? PdfScrollSurface.EndOf(Count - 1) : null);
                break;
            case "Return" when _return is { } point:
                _return = null; await Go(PageOf(point), anchor: point); break;
            case "Bookmark" or "Bookmarks":
                int found = _state.Marks.FindIndex(OnSpread);
                if (found >= 0)
                {
                    _state.Marks.RemoveAt(found);
                    Flash("책갈피를 지웠습니다.");
                }
                else if (_state.Marks.Count < 512)
                {
                    _state.Marks.Add(_state.Position);
                    _state.Marks.Sort();
                    Flash("책갈피를 남겼습니다.");
                }
                else { Flash("책갈피는 512개까지 저장할 수 있습니다."); return; }
                SaveMark();
                break;
            case "Thumbs" when _text:
            case "Contents": OpenAside("Contents"); break;
            case "Marks": OpenAside("Marks"); break;
            case "Search" when _text: OpenAside("Search"); break;
            case "Style" or "Settings":
                bool visible = Preferences.IsVisible;
                CloseTools();
                if (!visible) { BuildOptions(); Preferences.Visibility = Visibility.Visible; UpdateControls(); }
                break;
            case "Library" or "Jump":
                CloseTools();
                Jump.Text = (Index + 1).ToString();
                PageLabel.Visibility = Visibility.Collapsed;
                Jump.Visibility = Visibility.Visible;
                Jump.Focus();
                Jump.SelectAll();
                break;
            case "Film" or "Thumbs" when !_text:
                _thumbnails = !_thumbnails;
                UpdateControls();
                if (_thumbnails) await DrawStrip(_load.Token);
                break;
            case "Full" when Window.GetWindow(this) is MainWindow w: await w.Execute("Full"); break;
            case "Wheel0" or "Wheel1" or "Wheel2" or "Wheel3" when IsPdf:
                _state.Style = s with { PdfWheelNotches = action[^1] - '0' };
                if (Preferences.IsVisible) BuildOptions();
                break;
            case "Larger" or "Smaller" or "Fit" or "Width" or "Actual" when !_text:
                if (Continuous)
                {
                    ScrollZoom(action switch { "Larger" => PdfFlow.Zoom * 1.2, "Smaller" => PdfFlow.Zoom / 1.2, _ => 1 });
                    break;
                }
                _zoom = action switch { "Larger" => Math.Min(4, _zoom * 1.2), "Smaller" => Math.Max(.5, _zoom / 1.2),
                    "Width" => Math.Clamp(ActualWidth / Math.Max(1, Surface.LayoutWidth) * _zoom, .5, 4), _ => 1 };
                _edge = Edge();
                await Go(Index, preservePan: true);
                break;
            default:
                var style = action switch
                {
                    "ToggleScroll" when IsPdf => s with { PdfScroll = !s.PdfScroll },
                    "Paged" or "Continuous" when IsPdf => s with { PdfScroll = action == "Continuous" },
                    "Pair" or "Comics" => s with { PdfScroll = false, Mode = _two ? PageMode.Single : PageMode.Double },
                    "CoverAlone" or "PairFirst" => s with { PdfScroll = false, Mode = PageMode.Double, PairFromFirst = action == "PairFirst" },
                    "SeparateWide" or "KeepPairs" => s with { SeparateWide = action == "SeparateWide" },
                    "AutoPages" => s with { PdfScroll = false, Mode = PageMode.Auto },
                    "Single" => s with { PdfScroll = false, Mode = PageMode.Single },
                    "Double" => s with { PdfScroll = false, Mode = PageMode.Double },
                    "Smaller" or "Larger" => s with { FontSize = s.FontSize + (action == "Larger" ? 1 : -1) },
                    "Sans" or "Serif" or "Publisher" => s with { Font = Enum.Parse<ReadingFont>(action) },
                    "Justify" or "AlignLeft" => s with { Justify = action == "Justify" },
                    "Tighter" or "Looser" => s with { Spacing = s.Spacing + (action == "Looser" ? 10 : -10) },
                    "Margin0" or "Margin1" or "Margin2" => s with { Margin = action[^1] - '0' },
                    "White" or "Ivory" or "Black" => s with { Paper = Enum.Parse<Paper>(action) },
                    "AutoPaper" => s with { Paper = Paper.Auto },
                    "Forward" or "Reverse" => s with { Reverse = action == "Reverse" },
                    "Animate" or "Instant" => s with { Animate = action == "Animate" },
                    _ => s
                };
                if (style != s) await Change(style);
                if (action == "Publisher") Flash(_epub?.PreferredFont ?? "지정된 책 글꼴이 없어 고딕으로 표시합니다.");
                break;
        }
    }

    private bool CanTurn => Count > 0 || _preview != null;

    private Task Turn(int delta)
    {
        if (_preview is { } preview) return TurnPreview(preview, delta);
        int next = delta > 0 ? _spread.Next : _spread.Previous;
        if (next != _spread.First) return Go(next, delta);
        Flash(delta > 0 ? "마지막 쪽입니다." : "첫 쪽입니다.");
        return Task.CompletedTask;
    }

    private FrameworkElement Stage => Continuous ? PdfFlow : Surface;

    private void Motion(object sender, MouseEventArgs e)
    {
        if (_closed || Count < 1) return;
        var p = e.GetPosition(Stage);
        if (_scrubbing) { Scrub(e.GetPosition(Progress).X); return; }
        if (Continuous)
        {
            if (_pressed is { } origin && e.LeftButton == MouseButtonState.Pressed)
            {
                var offset = _pan - (p - origin);
                PdfFlow.ScrollTo(offset.X, offset.Y);
            }
            else ShowTools();
            return;
        }
        if (_pressed is { } start && Surface.Pannable && e.LeftButton == MouseButtonState.Pressed)
        {
            Surface.Pan(_pan + (p - start));
            return;
        }
        ShowTools();
        Left.Visibility = Visible(p.X < 70);
        Right.Visibility = Visible(p.X > ActualWidth - 70);
        Surface.Cursor = Surface.Pannable || Surface.Links.Any(l => l.Bounds.Contains(p)) ||
            p.X < ActualWidth * .28 || p.X > ActualWidth * .72 ? Cursors.Hand : Cursors.Arrow;
    }

    private int Scrub(double x)
    {
        int page = (int)Math.Round(Math.Clamp(x / Math.Max(1, Progress.ActualWidth), 0, 1) * (Count - 1));
        Flash($"{page + 1} / {Count}");
        return page;
    }

    private void Press(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || !CanTurn || _closed) return;
        _pageWheel.Reset();
        if (Progress.IsMouseOver)
        {
            _scrubbing = Progress.CaptureMouse();
            Scrub(e.GetPosition(Progress).X);
            e.Handled = true;
            return;
        }
        if (!Stage.IsMouseOver) return;
        if (Dismiss()) { e.Handled = true; return; }
        _pressed = e.GetPosition(Stage);
        _pan = Continuous ? new Vector(PdfFlow.HorizontalOffset, PdfFlow.VerticalOffset) : Surface.Offset;
        Stage.CaptureMouse();
        e.Handled = true;
        Focus();
    }

    private async void Release(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (_scrubbing)
        {
            _scrubbing = false;
            Progress.ReleaseMouseCapture();
            e.Handled = true;
            await Go(Scrub(e.GetPosition(Progress).X), remember: true);
            return;
        }
        if (_pressed is not { } start) return;
        _pressed = null;
        Stage.ReleaseMouseCapture();
        e.Handled = true;
        var p = e.GetPosition(Stage);
        var delta = p - start;
        if (Continuous)
        {
            if (delta.Length < 7)
            {
                if (Chrome.IsVisible) HideTools(true);
                else ShowTools();
            }
            return;
        }
        if (Math.Abs(delta.X) > 50 && Math.Abs(delta.X) > Math.Abs(delta.Y) && !Surface.Pannable)
            await Command(delta.X < 0 ? "Next" : "Previous");
        else if (delta.Length < 7)
        {
            if (Surface.Links.FirstOrDefault(link => link.Bounds.Contains(p)) is { } link)
            {
                var at = new ReadingPoint(link.Block);
                await Go(PageOf(at), remember: true, anchor: at);
            }
            else if (p.X < ActualWidth * .28) await Command("Previous");
            else if (p.X > ActualWidth * .72) await Command("Next");
            else if (Chrome.IsVisible) HideTools(true);
            else ShowTools();
        }
    }

    private async void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (_closed || !CanTurn || Preferences.IsMouseOver || Aside.IsMouseOver)
        {
            _pageWheel.Reset();
            return;
        }
        e.Handled = true;
        if (e.Delta == 0) return;
        var modifiers = (Window.GetWindow(this) as MainWindow)?.ReadModifiers() ?? Keyboard.Modifiers;
        if (Continuous)
        {
            double steps = e.Delta / 120d;
            if (modifiers.HasFlag(ModifierKeys.Control))
                ScrollZoom(PdfFlow.Zoom * Math.Pow(1.2, Math.Clamp(steps, -1, 1)), e.GetPosition(PdfFlow));
            else PdfFlow.Wheel(steps, modifiers.HasFlag(ModifierKeys.Shift));
        }
        else if (modifiers.HasFlag(ModifierKeys.Control)) await Command(e.Delta > 0 ? "Larger" : "Smaller");
        else if (!IsPdf || _pageWheel.Accept(e.Delta, e.Timestamp, OptionsNow.PdfWheelNotches))
            await Turn(e.Delta > 0 ? -1 : 1);
    }
}
