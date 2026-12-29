using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private static readonly (string Name, string Caption, string Key)[] Actions =
    [
        ("Previous","이전 파일","Left"),("Next","다음 파일","Right"),("Play","재생 / 일시 정지","Space"),
        ("Actual","원본 크기","D1"),("Fit","화면 맞춤","D0"),("Width","너비 맞춤","W"),
        ("Rotate","시계 방향 회전","R"),("FlipX","좌우 반전","H"),("FlipY","상하 반전","V"),
        ("Thumbs","썸네일","T"),("Info","파일 정보","I"),("Mute","음소거","M"),
        ("Step","다음 프레임","OemPeriod"),("Slide","슬라이드쇼","F5"),("Full","전체 화면","F11"),
        ("Repeat","현재 파일 반복","L"),("StepBack","이전 프레임","OemComma"),
        ("Slower","느리게","OemOpenBrackets"),("Faster","빠르게","OemCloseBrackets"),
        ("RandomPhoto","무작위 사진","S"), ("Library","폴더 및 정렬","Ctrl+G"),
        ("PreviousFolder","이전 폴더","Ctrl+Left"), ("NextFolder","다음 폴더","Ctrl+Right"),
        ("Tools","도구","Ctrl+K"), ("Split2","2분할","Ctrl+D2"), ("Split3","3분할","Ctrl+D3"), ("Split4","4분할","Ctrl+D4"),
        ("Music","배경음악 목록","Ctrl+M"), ("PlayMusic","배경음악 재생 / 일시 정지","Ctrl+Shift+M"),
        ("Compare","사진 비교","Ctrl+B"), ("Organize","별점 및 필터","Ctrl+I"), ("Collections","저장한 목록","Ctrl+J"),
        ("Bookmarks","영상·음악 북마크","B"), ("Favorite","즐겨찾기","F"), ("Hold","보류","P"),
        .. Enumerable.Range(0, 6).Select(i => ("Stars" + i, i == 0 ? "별점 지우기" : $"별 {i}개", "Shift+D" + i))
    ];
    private static readonly Dictionary<string, string> FixedKeys = new()
    {
        ["Ctrl+O"] = "Open",
        ["Ctrl+Shift+O"] = "Folder",
        ["Ctrl+V"] = "Paste",
        ["Ctrl+C"] = "Copy",
        ["Ctrl+OemComma"] = "Settings",
        ["Home"] = "First",
        ["End"] = "Last",
        ["OemPlus"] = "Larger",
        ["Shift+OemPlus"] = "Larger",
        ["Add"] = "Larger",
        ["OemMinus"] = "Smaller",
        ["Subtract"] = "Smaller",
        ["Escape"] = "Escape",
        ["Shift+Left"] = "Back5",
        ["Shift+Right"] = "Forward5",
        ["PageUp"] = "PageBack",
        ["PageDown"] = "PageNext",
        ["F2"] = "Settings",
        ["F12"] = "Snapshot",
        ["Ctrl+L"] = "Subtitles"
    };
    private string? _binding;
    internal Func<ModifierKeys> ReadModifiers { get; set; } = static () => Keyboard.Modifiers;
    private readonly Dictionary<string, string> _shortcuts = new();

    private void LoadPreferences()
    {
        _syncPlayback = true;
        PinWindow.IsChecked = Topmost = _settings.AlwaysOnTop;
        UseCompact.IsChecked = _settings.CompactControls;
        AutoHideFull.IsChecked = _settings.AutoHideFullscreen;
        CheckBackground.IsChecked = _settings.Checker;
        ShowStrip.IsChecked = _settings.Thumbnails;
        DiskCache.IsChecked = _settings.DiskCache;
        WrapNavigation.IsChecked = _settings.LoopFolder;
        InvertWheel.IsChecked = _settings.WheelNavigates;
        AutoPlay.IsChecked = _settings.AutoPlay;
        RepeatVideos.IsChecked = _settings.RepeatVideos;
        RepeatGifs.IsChecked = _settings.RepeatGifs;
        StartWithSound.IsChecked = !_settings.StartMuted;
        UseGpu.IsChecked = _settings.Hardware;
        SlideSeconds.Text = _settings.Interval.ToString();
        ShufflePhotos.IsChecked = _settings.ShufflePhotos;
        ShuffleSlides.IsChecked = _settings.ShuffleSlides;
        PicturesOnly.IsChecked = _settings.PicturesOnly;
        WaitForVideoEnd.IsChecked = _settings.WaitForVideoEnd;
        WaitForVideoEnd.IsEnabled = !_settings.PicturesOnly;
        MonitorIcc.IsChecked = _settings.MonitorIcc;
        AutoHdr.IsChecked = _settings.AutoHdr;
        UpdateSortButtons();
        UpdateFolderRows();
        SetupComponents();
        SetupUpdates();
        BuildKeyRows();
        BuildMediaOptions();
        _syncPlayback = false;
    }

    private void ChangePreferences()
    {
        if (!_ready) return;
        _settings.AlwaysOnTop = Topmost = PinWindow.IsChecked == true;
        _settings.CompactControls = UseCompact.IsChecked == true;
        _settings.AutoHideFullscreen = AutoHideFull.IsChecked == true;
        UpdateChrome();
        _settings.Checker = CheckBackground.IsChecked == true;
        _settings.Thumbnails = ShowStrip.IsChecked == true;
        _settings.LoopFolder = WrapNavigation.IsChecked == true;
        _settings.WheelNavigates = InvertWheel.IsChecked == true;
        _settings.AutoPlay = AutoPlay.IsChecked == true;
        bool repeatVideo = RepeatVideos.IsChecked == true, repeatGif = RepeatGifs.IsChecked == true;
        if (_playbackKind == MediaKind.Video && repeatVideo != _settings.RepeatVideos) SetRepeat(repeatVideo);
        if (_image?.Info.AnimatedGif == true && repeatGif != _settings.RepeatGifs) SetRepeat(repeatGif);
        _settings.RepeatVideos = repeatVideo;
        _settings.RepeatGifs = repeatGif;
        if (_settings.StartMuted && StartWithSound.IsChecked == true && _settings.Volume == 0)
            _settings.Volume = ViewerSettings.DefaultVolume;
        _settings.StartMuted = StartWithSound.IsChecked != true;
        _settings.Hardware = UseGpu.IsChecked == true;
        _settings.DiskCache = DiskCache.IsChecked == true;
        Paper.Background = _settings.Checker ? BrushOf("Checker") : Brushes.Transparent;
        bool shuffle = ShuffleSlides.IsChecked == true, only = PicturesOnly.IsChecked == true;
        if (_settings.ShufflePhotos != (ShufflePhotos.IsChecked == true)) _photoOrder = null;
        if (_settings.ShuffleSlides != shuffle || _settings.PicturesOnly != only) _slideOrder = null;
        _settings.ShufflePhotos = ShufflePhotos.IsChecked == true;
        _settings.ShuffleSlides = shuffle;
        _settings.PicturesOnly = only;
        WaitForVideoEnd.IsEnabled = !only;
        bool waitForEnd = WaitForVideoEnd.IsChecked == true;
        if (waitForEnd != _settings.WaitForVideoEnd)
        {
            _settings.WaitForVideoEnd = waitForEnd;
            if (HasPlayback) ScheduleSlide();
        }
        if (_settings.AutoHdr != (AutoHdr.IsChecked == true) || _settings.MonitorIcc != (MonitorIcc.IsChecked == true))
        {
            _settings.AutoHdr = AutoHdr.IsChecked == true;
            _settings.MonitorIcc = MonitorIcc.IsChecked == true;
            ApplyDisplay(CurrentDisplay);
        }
        if (_slides && SlideCount < 2) SetSlideshow(false);
        UpdateNavigation();
        QueueSave();
    }

    private void QueueSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SavePreferences()
    {
        _saveTimer.Stop();
        if (!_settings.Save())
        {
            SettingsMessage.Text = "데이터 폴더에 쓰기 권한이 없어 이번 실행에만 설정을 적용합니다.";
            Notify("설정을 저장하지 못했습니다.");
        }
    }

    private void TogglePanel(string name)
    {
        CancelBinding();
        bool hide = name == "HidePanel" || (SidePanel.Visibility == Visibility.Visible && SidePanel.Tag as string == name);
        if (hide || name != "Library") ClearFolderOffer();
        SidePanel.Tag = hide ? null : name;
        SidePanel.Visibility = ShowIf(!hide);
        InfoPanel.Visibility = ShowIf(!hide && name == "Info");
        PrefsPanel.Visibility = ShowIf(!hide && name == "Settings");
        LibraryPanel.Visibility = ShowIf(!hide && name == "Library");
        ToolsPanel.Visibility = ShowIf(!hide && name == "Tools");
        OrganizePanel.Visibility = ShowIf(!hide && name == "Organize");
        CollectionsPanel.Visibility = ShowIf(!hide && name == "Collections");
        BookmarksPanel.Visibility = ShowIf(!hide && name == "Bookmarks");
        ToolsButton.Foreground = BrushOf(!hide && name is "Tools" or "Organize" or "Collections" or "Bookmarks" ? "Accent" : "Light");
        bool associations = !hide && name == "Associations";
        SidePanel.Width = associations ? 326 : 277;
        PanelScroll.Padding = associations ? new Thickness(18, 0, 18, 2) : new Thickness(20, 0, 18, 24);
        AssociationPanel.Visibility = AssociationActions.Visibility = AssociationBack.Visibility = ShowIf(associations);
        PanelTitle.Text = name switch { "Tools" => "도구", "Info" => "파일 정보", "Library" => "폴더 및 정렬", "Associations" => "파일 연결", _ => "설정" };
        InfoButton.Foreground = BrushOf(!hide && name == "Info" ? "Accent" : "Light");
        SettingsButton.Foreground = BrushOf(!hide && name is "Settings" or "Associations" ? "Accent" : "Light");
        LibraryButton.Foreground = BrushOf(!hide && name == "Library" ? "Accent" : "Light");
        PanelScroll.ScrollToTop();
        if (!hide && name == "Info") UpdateInfo();
        if (!hide && name == "Associations") ShowAssociations();
        if (!hide && name == "Collections") { PanelTitle.Text = "저장한 목록"; RefreshLists(); }
        if (!hide && name == "Organize") { PanelTitle.Text = "별점 및 필터"; ShowOrganizer(); }
        if (!hide && name == "Bookmarks") { PanelTitle.Text = "영상·음악 북마크"; ShowBookmarks(); }
    }

    private void UpdateInfo()
    {
        if (InfoPanel.Visibility != Visibility.Visible) return;
        InfoRows.Children.Clear();
        InfoName.Text = FileTitle.Text.Length == 0 ? "열린 파일이 없습니다." : FileTitle.Text;
        InfoPath.Text = _path == null ? "" : Path.GetDirectoryName(_path);
        GpsButton.Visibility = ShowIf(_image?.Info.Location != null);
        GpsButton.Content = "위치 정보 표시";
        void Row(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            InfoRows.Children.Add(new TextBlock { Text = label, Foreground = BrushOf("Dim"), FontSize = 12, Margin = new Thickness(0, 13, 0, 4) });
            InfoRows.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap });
        }
        if (_image is { } shown)
        {
            var i = shown.Info;
            Row("형식", $"{i.Format} · {i.Depth}비트");
            if (i.Raw != RawRendering.None)
                Row("RAW 표시", i.Raw switch
                {
                    RawRendering.Embedded => "카메라 내장 미리보기 · 확대하거나 1 키를 누르면 원본을 현상합니다.",
                    RawRendering.PreviewOnly => "내장 미리보기만 표시합니다. 이 파일의 원본 현상은 지원하지 않습니다.",
                    RawRendering.Developed when i.Format == "CAM" => "카메라에 저장된 압축 사진",
                    RawRendering.Developed when i.Format is "LRI" or "ARI" or "LFP" or "LFR" => "보정 전 센서 데이터를 근사 색상으로 표시합니다.",
                    RawRendering.Reduced => "1억 화소 초과 · 센서 원본을 가로와 세로 각각 절반 크기로 현상했습니다.",
                    _ => "센서 데이터 현상 · sRGB"
                });
            Row("크기", $"{i.Width:N0} × {i.Height:N0} px");
            Row("원본 색상", i.Color);
            Row("화면 출력", OutputDescription());
            Row("모니터", CurrentDisplay?.Label);
            if (i.Count > 1) Row(i.Animated ? "프레임" : "페이지", $"{i.Count:N0}");
            Row("카메라", i.Camera); Row("촬영일", i.Date); Row("상세 정보", i.Details);
        }
        else if (HasPlayback && _videoPlayer.Session is { } video)
        {
            Row("형식", _mediaFormat);
            Row("해상도", _resolution);
            Row("재생 시간", TimeLabel(video.Length));
            Row("재생 엔진", video.Native == null ? "Windows" : "LibVLC");
            if (!IsAudio && video.Native != null) Row("가속 설정", _videoPlayer.HardwareRequested ? "하드웨어 우선" : "소프트웨어");
            using var media = video.Native?.Media;
            if (media != null)
            {
                var codes = media.Tracks.Select(t => System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(t.Codec)).Trim('\0', ' '));
                Row("코덱", string.Join(" · ", codes));
            }
        }
        if (_stamp.Size > 0)
        {
            Row("파일 크기", _stamp.Size >= 1048576 ? $"{_stamp.Size / 1048576.0:N2} MiB" : $"{_stamp.Size / 1024.0:N1} KiB");
            Row("수정한 날짜", new DateTime(_stamp.WriteTime, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        }
    }

    private string KeyFor(string name, string fallback) =>
        _settings.Keys.TryGetValue(name, out var s) && !string.IsNullOrWhiteSpace(s) && s.Length < 40 ? s : fallback;
    private static string DisplayKey(string key) => key switch
    {
        "D0" => "0",
        "D1" => "1",
        "Ctrl+D2" => "Ctrl+2",
        "Ctrl+D3" => "Ctrl+3",
        "Ctrl+D4" => "Ctrl+4",
        "Ctrl+Left" => "Ctrl+←",
        "Ctrl+Right" => "Ctrl+→",
        _ when key.StartsWith("Shift+D") && key.Length == 8 => "Shift+" + key[^1],
        "Left" => "←",
        "Right" => "→",
        "OemPeriod" => ".",
        "OemComma" => ",",
        "OemOpenBrackets" => "[",
        "OemCloseBrackets" => "]",
        _ => key
    };

    private void BuildKeyRows()
    {
        _binding = null;
        _shortcuts.Clear();
        foreach (var entry in FixedKeys) _shortcuts.Add(entry.Key, entry.Value);
        foreach (var (name, _, key) in Actions)
            if (!_shortcuts.TryAdd(KeyFor(name, key), name))
            {
                _settings.Keys.Clear();
                BuildKeyRows();
                return;
            }
        KeyRows.Children.Clear();
        foreach (var (name, label, key) in Actions)
        {
            var text = DisplayKey(KeyFor(name, key));
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var button = new Button { Tag = "Bind:" + name, Content = text, ToolTip = label + " 단축키 변경", Background = BrushOf("Line"), Height = 29, MinWidth = 62 };
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            string caption = name switch
            {
                "Previous" or "Next" => label + " (사진)",
                "Play" => "재생 / 사진 슬라이드",
                _ => label
            };
            row.Children.Add(new TextBlock { Text = caption });
            KeyRows.Children.Add(row);
        }
        UpdateHints(Root);
    }

    private void UpdateHints(DependencyObject parent)
    {
        if (parent == KeyRows || parent is ItemsControl) return;
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is Button { Tag: string command } button)
            {
                var entry = Array.FindIndex(Actions, a => a.Name == command);
                if (entry < 0) continue;
                var (name, label, fallback) = Actions[entry];
                var key = KeyFor(name, fallback);
                button.ToolTip = (name, key) switch
                {
                    ("Previous", "Left") => "이전 파일 (Page Up · 사진은 ←)",
                    ("Next", "Right") => "다음 파일 (Page Down · 사진은 →)",
                    _ => $"{label} ({DisplayKey(key)})"
                };
            }
            else UpdateHints(child);
        }
    }

    private void BeginBinding(string name)
    {
        CancelBinding();
        _binding = name;
        var button = (Button)((DockPanel)KeyRows.Children[Array.FindIndex(Actions, a => a.Name == name)]).Children[0];
        button.Content = "키 입력…";
        button.Foreground = BrushOf("Accent");
        button.Focus();
    }
    private void CancelBinding()
    {
        if (_binding != null) BuildKeyRows();
    }

    internal async void OnKey(object sender, KeyEventArgs e)
    {
        var modifiers = ReadModifiers();
        if (_closing || (modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return;
        var k = e.Key;
        if (IsReading && modifiers == ModifierKeys.Control && k == Key.O)
        {
            e.Handled = true;
            await Execute("Open");
            return;
        }
        if (e.OriginalSource is TextBox && k != Key.F5)
        {
            if (Workspace != null) return;
            if (k is Key.Enter or Key.Escape)
            {
                if (e.OriginalSource == SlideSeconds) CommitInterval();
                ControllerFocus.Restore(this);
                e.Handled = true;
            }
            return;
        }
        if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.System or Key.ImeProcessed) return;
        if (Workspace is ArchiveBrowser browser &&
            (modifiers == ModifierKeys.Control && k == Key.F || modifiers == ModifierKeys.None && k == Key.Enter &&
                e.OriginalSource is not Button))
        {
            e.Handled = true;
            await browser.Command(k == Key.F ? "Search" : "OpenMember");
            return;
        }
        if (Workspace is ReadingView reader &&
            (modifiers == ModifierKeys.Control && k == Key.F || modifiers == ModifierKeys.None && k == Key.Back))
        {
            e.Handled = true;
            await reader.Command(k == Key.F ? "Search" : "Return");
            return;
        }
        if (Workspace is SplitView split && k == Key.Tab)
        {
            e.Handled = true;
            split.Cycle(modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            return;
        }
        // WPF also names PageUp/PageDown "Prior" and "Next". Persist one
        // spelling regardless of the alias returned by Enum.ToString().
        string name = k switch
        {
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.OemOpenBrackets => "OemOpenBrackets",
            Key.OemCloseBrackets => "OemCloseBrackets",
            _ => k.ToString()
        };
        var key = (modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") +
                (modifiers.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + name;
        if (_binding is { } bind)
        {
            e.Handled = true;
            if (k != Key.Escape && k != Key.Tab)
            {
                if (_shortcuts.TryGetValue(key, out var other) && other != bind)
                {
                    Notify("이미 지정된 단축키입니다.");
                    SettingsMessage.Text = "이미 지정된 단축키입니다. 다른 키를 선택해 주세요.";
                }
                else
                {
                    _settings.Keys[bind] = key;
                    SettingsMessage.Text = "";
                    QueueSave();
                }
            }
            CancelBinding();
            ControllerFocus.Restore(this);
            return;
        }
        if (e.OriginalSource is Slider && k is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown) return;
        if (e.OriginalSource is CheckBox && k == Key.Space) return;
        if (FolderList.IsKeyboardFocusWithin && k is Key.Up or Key.Down or Key.Home or Key.End or Key.PageDown or Key.PageUp) return;
        if (e.OriginalSource is ListBoxItem && k is Key.Up or Key.Down or Key.Home or Key.End) return;
        if (ResolveShortcut(key, e.IsRepeat) is not { } action)
        {
            if (Workspace is ReadingView { Continuous: true } pdf && modifiers == ModifierKeys.None && k is Key.Up or Key.Down)
            {
                if (k == Key.Up) pdf.PdfFlow.LineUp();
                else pdf.PdfFlow.LineDown();
                e.Handled = true;
            }
            return;
        }
        e.Handled = true;
        if (e.IsRepeat && !CanRepeat(action) &&
            !(Workspace is ReadingView { Continuous: true } && action is "PageBack" or "PageNext")) return;
        await Execute(action);
    }
}
