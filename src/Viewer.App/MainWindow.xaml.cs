using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow : Window
{
    private readonly ViewerSettings _settings;
    private readonly Selection _selection = new();
    private readonly DecoderClient _reader, _background = new();
    private StartupPhoto? _first;
    private readonly DispatcherTimer _toastTimer = new(), _refreshTimer = new(), _saveTimer = new();
    private readonly DispatcherTimer _detailTimer = new(), _slideTimer = new();
    private readonly DispatcherTimer _openingTimer = new();
    private CancellationTokenSource _loading = new();
    private string? _path;
    private FileStamp _stamp;
    private long _request;
    private bool _ready, _closing, _closed, _full, _slides;
    private MediaKind _playbackKind;
    private bool HasPlayback => _playbackKind is MediaKind.Video or MediaKind.Audio;
    private bool IsAudio => _playbackKind == MediaKind.Audio;
    private WindowState _previousState;
    private WindowChrome? _chrome;
    private readonly VideoPlayback _videoPlayer;
    internal VideoPlayback Playback => _videoPlayer;
    private static Visibility ShowIf(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
    private Brush BrushOf(string resource) => (Brush)FindResource(resource);

    public MainWindow(string? initialFile = null) : this(initialFile, StartupPhoto.Begin(initialFile)) { }

    internal MainWindow(string? initialFile, StartupPhoto? first, string[]? initialItems = null)
    {
        _first = first;
        _reader = first?.Reader ?? new DecoderClient();
        _settings = ViewerSettings.Load(out var warning);
        _videoPlayer = new VideoPlayback(() => MovieArea);
        _videoPlayer.Failed += VideoFailed;
        _videoPlayer.Finished += VideoFinished;
        if (first != null && initialFile != null)
            ShowFirstPhoto(initialFile, first, warning);
        else
        {
            MountControls();
            Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.92);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.92);
            Loaded += async (_, _) => await OpenInitial(initialFile, warning, initialItems);
        }
    }

    private void MountControls()
    {
        InitializeComponent();
        _feedbackTimer.Tick += (_, _) => HideMediaFeedback();
        Deactivated += (_, _) => HideMediaFeedback();
        SizeChanged += (_, e) =>
        {
            BrandName.Visibility = ShowIf(e.NewSize.Width >= 716);
            OpenLabel.Visibility = ListLabel.Visibility = ShowIf(e.NewSize.Width >= 807);
        };
        FileHeader.SizeChanged += (_, e) => FolderTitle.MaxWidth = Math.Min(145, e.NewSize.Width * 0.30);
        _openingTimer.Interval = TimeSpan.FromMilliseconds(240);
        _openingTimer.Tick += (_, _) => { _openingTimer.Stop(); Opening.Visibility = Visibility.Visible; };
        _toastTimer.Interval = TimeSpan.FromSeconds(2);
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            Toast.Visibility = Visibility.Collapsed;
            if (HasPlayback && _resolution != null) ImageStats.Text = $"{_resolution}   ·   {_mediaFormat}";
        };
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(260);
        _refreshTimer.Tick += async (_, _) => { _refreshTimer.Stop(); await RefreshFolder(); };
        _detailTimer.Interval = TimeSpan.FromMilliseconds(130);
        _detailTimer.Tick += async (_, _) => { _detailTimer.Stop(); await LoadDetail(); };
        _slideTimer.Tick += async (_, _) => { _slideTimer.Stop(); await AdvanceSlide(); };
        _saveTimer.Interval = TimeSpan.FromMilliseconds(400);
        _saveTimer.Tick += (_, _) => SavePreferences();
        LoadPreferences();
        SetupPlayback();
        SetupOverlays();
        SetupWebStatus();
        Activated += (_, _) => { if (AssociationPanel.IsVisible) RefreshDefaults(); };
        PreviewDrop += DropMusic;
        _ready = true;
        WatchDisplay();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(UpdateViewport);
        StateChanged += (_, _) => UpdateChrome();
    }

    private async Task OpenInitial(string? initialFile, string? warning, string[]? items = null)
    {
        if (items != null) await OpenItemsAsync(items);
        else if (!string.IsNullOrEmpty(initialFile)) await OpenAsync(initialFile);
        if (_closing) return;
        if (warning != null) Notify(warning);
        await FollowNewVersion();
        if (_closing) return;
        if (IsActive) Keyboard.Focus(this);
        StartUpdateChecks();
    }

    private void Notify(string message)
    {
        if (Presenter != null) { Presenter.Status.Text = message; return; }
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
        if (_playbackKind == MediaKind.Video) ImageStats.Text = message;
    }

    private async void OnAction(object sender, RoutedEventArgs args)
    {
        if (!_ready || _closing) return;
        if (args.OriginalSource is CheckBox { Tag: "Extension" })
        {
            UpdateTypeCounts();
            return;
        }
        if (args.OriginalSource == IncludeChildren)
        {
            await Execute("IncludeChildren");
            return;
        }
        if (args.OriginalSource is CheckBox { Tag: "Preferences" } option)
        {
            ChangePreferences();
            if (option == PicturesOnly && _slides && _settings.PicturesOnly && HasPlayback)
                await AdvanceSlide();
            return;
        }
        if (args.OriginalSource is not Button button || button.Tag is not string command) return;
        args.Handled = true;
        await Execute(command);
    }

    internal async Task Execute(string command)
    {
        try
        {
            if (HandleMediaKey(command)) return;
            if (command is "Previous" or "Next" or "ExitWorkspace" or "Escape") HideMediaFeedback();
            if (command == "ExpandBar") { ExpandBar(); return; }
            if (command == "Music") { ShowMusic(!MusicPopup.IsOpen); return; }
            if (command == "PlayMusic") { await Music.Command("Play"); return; }
            if (command == "Escape" && MusicPopup.IsOpen) { ShowMusic(false); return; }
            if (command == "Escape" && _webStop != null) { StopWeb(); return; }
            if (Presenter != null)
            {
                if (command is "Escape" or "Full" or "Present") { EndPresentation(); return; }
                if (command is not ("Close" or "Previous" or "Next" or "Slide" or "Mute" or "Play" or "First" or "Last" or
                    "Back5" or "Forward5" or "Step" or "StepBack" or "Larger" or "Smaller" or "Repeat" or "Longer" or "Shorter" or "RandomPhoto" or "PreviousFolder" or "NextFolder")) return;
            }
            if (command == "Paste" && (Workspace is null or SplitView || IsReading)) { await PasteImage(); return; }
            if (Workspace != null && command is not ("Full" or "Minimize" or "Maximize" or "Close") &&
                !(IsReading && command is "Open" or "Folder" or "Archive"))
            {
                if (command == "Escape" && Workspace is ReadingView reading && reading.Dismiss()) return;
                if (command == "Escape" && _full) SetFullscreen(false);
                else if (command is "Escape" or "ExitWorkspace" && _readers.Count != 0) await ReaderBack();
                else if (command is "Escape" or "ExitWorkspace")
                {
                    var reader = Workspace as ReadingView;
                    string? picture = reader?.CurrentPicture;
                    await CloseWorkspace();
                    if (!_closing && picture != null) await GoTo(Array.IndexOf(_files, picture));
                    else if (!_closing && reader?.ImagePages == true) await SelectImagePage(reader.Index);
                }
                else await Workspace.Command(command);
                return;
            }
            switch (command)
            {
                case "Minimize": WindowState = WindowState.Minimized; break;
                case "Maximize": WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
                case "Close": Close(); break;
                case "Open":
                    var open = new OpenFileDialog
                    {
                        Filter = "사진, 동영상, 음악, 전자책 및 압축 파일|" + MediaLibrary.AllMedia +
                        ";" + MediaLibrary.Ebooks + ";*.zip;*.cbz|전자책 (EPUB, PDF)|" + MediaLibrary.Ebooks +
                        "|ZIP 및 CBZ|*.zip;*.cbz|" + MediaLibrary.Filter,
                        CheckFileExists = true,
                        Multiselect = false,
                        Title = "사진, 동영상, 음악, 전자책 또는 압축 파일 열기"
                    };
                    if (open.ShowDialog(this) == true) await OpenAsync(open.FileName);
                    break;
                case "Folder" or "AddFolder":
                    var folder = new OpenFolderDialog { Title = command == "Folder" ? "폴더 열기 · 여러 개 선택 가능" : "목록에 폴더 추가", Multiselect = true };
                    if (folder.ShowDialog(this) == true) await OpenItemsAsync(folder.FolderNames, command == "AddFolder");
                    break;
                case "IncludeChildren": await ChangeRecursion(); break;
                case "FolderUp" or "FolderDown" or "FolderRemove" or "FolderJump": await EditFolders(command); break;
                case "NextFolder": await GoToFolder(1); break;
                case "PreviousFolder": await GoToFolder(-1); break;
                case string sort when sort.StartsWith("Sort:", StringComparison.Ordinal):
                    if (Enum.TryParse<MediaSort>(sort[5..], out var value) && Enum.IsDefined(value)) await SetSort(value);
                    break;
                case "Reload": if (_path != null) { _cache.Clear(); await SelectFile(_path); } break;
                case "Previous": await Navigate(-1); break;
                case "Next": await Navigate(1); break;
                case "First": await GoTo(0); break;
                case "Last": await GoTo(_files.Length - 1); break;
                case "Larger": Zoom(1.25); break;
                case "Smaller": Zoom(0.8); break;
                case "Fit": _view.Fit(SizingMode.Fit); UpdateViewport(); break;
                case "Width": _view.Fit(SizingMode.Width); UpdateViewport(); break;
                case "Actual": _view.Fit(SizingMode.Actual); UpdateViewport(); break;
                case "Rotate": _view.Rotate(); UpdateViewport(); break;
                case "FlipX": case "FlipY": _view.Mirror(command == "FlipX"); UpdateViewport(); break;
                case "Full": SetFullscreen(!_full); break;
                case "Thumbs": ShowStrip.IsChecked = ShowStrip.IsChecked != true; ChangePreferences(); break;
                case "Info" or "Settings" or "Library" or "Tools" or "Associations" or "HidePanel": TogglePanel(command); break;
                case "Split2" or "Split3" or "Split4": await StartSplit(command[^1] - '0'); break;
                case "Compare": await CompareSelection(); break;
                case "Present": BeginPresentation(); break;
                case "Archive":
                    var archive = new OpenFileDialog { Filter = "ZIP 및 CBZ|*.zip;*.cbz", Title = "압축 파일 안에서 찾기" };
                    if (archive.ShowDialog(this) == true)
                    {
                        await CloseWorkspace();
                        if (!_closing) await OpenArchive(archive.FileName, true);
                    }
                    break;
                case "Ebook":
                    var books = new OpenFileDialog { Filter = "전자책 (EPUB, PDF)|" + MediaLibrary.Ebooks,
                        Title = "전자책 열기", Multiselect = true };
                    if (books.ShowDialog(this) == true) await OpenItemsAsync(books.FileNames);
                    break;
                case "ImagePages" when _image?.Info is { Count: > 1, Animated: false } image:
                    var pages = new ReadingView(_stamp, image.Count, _frameIndex);
                    PushReader(pages, Path.GetFileName(_stamp.Path));
                    await pages.Start();
                    break;
                case "Comics": await ReadVertically(true); break;
                case "Vertical": await ReadVertically(); break;
                case "Duplicates":
                    var photos = _files.Where(p => MediaLibrary.Classify(p) == MediaKind.Picture).ToArray();
                    if (photos.Length < 2) Notify("비교할 사진이 두 장 이상 필요합니다.");
                    else MountWorkspace(new DuplicateView(photos, _settings, _videoPlayer), "중복·유사 사진 찾기");
                    break;
                case "Export":
                    var all = _files.Where(p => MediaLibrary.Classify(p) == MediaKind.Picture).ToArray();
                    var picked = ThumbPanel.IsVisible ? SelectedPhotos() : [];
                    if (picked.Length == 0 && _path != null && all.Contains(_path, StringComparer.OrdinalIgnoreCase)) picked = [_path];
                    if (all.Length == 0) Notify("변환할 사진이 없습니다.");
                    else MountWorkspace(new ExportView(all, picked), "사본 일괄 변환");
                    break;
                case "Organize" or "Collections" or "Bookmarks": TogglePanel(command); break;
                case "Favorite" or "Hold" or "ApplyFilter" or "ClearFilter" or "KindAll" or "KindPicture" or "KindVideo":
                case string rating when rating.StartsWith("Stars") || rating.StartsWith("Minimum"):
                    await Organize(command); break;
                case "SaveList" or "UpdateList" or "ResumeList" or "RestartList" or "ForgetList" or "RelinkList":
                    await CollectionCommand(command); break;
                case "SaveBookmark" or "GoBookmark" or "ForgetBookmark": await BookmarkCommand(command); break;
                case "SelectAllTypes" or "ClearTypes" or "MovieTypes" or "AudioTypes" or "PictureTypes" or "RawTypes" or "EbookTypes" or "RegisterTypes" or "DefaultApps" or "RefreshTypes":
                    AssociationCommand(command);
                    break;
                case "CopyPath": if (_path != null) { Clipboard.SetText(_path); Notify("경로를 복사했습니다."); } break;
                case "ShowGps": if (_image?.Info.Location is { } location) GpsButton.Content = location; break;
                case "Copy": CopyImage(); break;
                case "ClearCache": await ClearCache(); break;
                case "Shorter": ChangeInterval(_settings.Interval - 1); break;
                case "Longer": ChangeInterval(_settings.Interval + 1); break;
                case "RandomPhoto": await ShowRandomPhoto(); break;
                case "Slide":
                    CommitInterval();
                    SetSlideshow(!_slides);
                    if (_slides && HasPlayback && (_settings.PicturesOnly || _videoPlayer.HasEnded)) await AdvanceSlide();
                    break;
                case "ResetKeys":
                    _settings.Keys.Clear();
                    _settings.MediaArrows = MediaArrowMode.Auto;
                    _settings.SeekSeconds = 10;
                    _settings.FineSeekSeconds = _settings.VolumeStep = 5;
                    BuildKeyRows();
                    BuildMediaOptions();
                    ChangePreferences();
                    break;
                case "Escape":
                    if (SidePanel.IsVisible) TogglePanel("HidePanel");
                    else if (_slides) SetSlideshow(false);
                    else if (_full) SetFullscreen(false);
                    else if (_settings.Thumbnails && _files.Length > 0) await Execute("Thumbs");
                    break;
                default:
                    if (command.StartsWith("Bind:")) BeginBinding(command[5..]);
                    else await PlaybackCommand(command);
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or TimeoutException) { Notify(ex.Message); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or NotSupportedException or FormatException)
        {
            Notify("요청한 작업을 완료하지 못했습니다.");
        }
    }

    private void SetFullscreen(bool on)
    {
        if (on == _full) return;
        _full = on;
        if (on)
        {
            _previousState = WindowState;
            _chrome = WindowChrome.GetWindowChrome(this);
            WindowState = WindowState.Normal;
            WindowChrome.SetWindowChrome(this, null);
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            TogglePanel("HidePanel");
        }
        else
        {
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.CanResize;
            WindowChrome.SetWindowChrome(this, _chrome);
            WindowState = _previousState;
        }
        UpdateChrome();
        UpdateStrip();
    }

    private void UpdateChrome()
    {
        bool max = WindowState == WindowState.Maximized;
        TitleBar.Visibility = ShowIf(!_full);
        Toolbar.Visibility = ShowIf(Presenter == null && Workspace == null);
        MediaTools.Visibility = ShowIf(Welcome.Visibility != Visibility.Visible);
        UpdateOverlays();
        MaxGlyph.Data = Geometry.Parse(max ? "M1 4H9V12H1Z M4 4V1H12V9H9" : "M1 1H11V11H1Z");
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private async void OnDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } items)
                await OpenItemsAsync(items, (e.KeyStates & DragDropKeyStates.ControlKey) != 0);
        }
        catch (System.Runtime.InteropServices.COMException) { Notify("끌어온 파일을 읽을 수 없습니다."); }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_closed) { base.OnClosing(e); return; }
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        StopSetupMediaObserver();
        _componentDownload?.Cancel();
        StopUpdates();
        StopWeb();
        HideMediaFeedback();
        StopOverlays();
        if (MusicPopup != null) MusicPopup.IsOpen = false;
        _archiveLoad?.Cancel();
        SaveCheckpoint();
        EndPresentation();
        if (Workspace != null) await CloseWorkspace();
        StopWatchingDisplay();
        _selection.Next();
        _loading.Cancel();
        _folderCts.Cancel();
        _scan?.Cancel();
        StopObserving();
        _openingTimer.Stop();
        _refreshTimer.Stop();
        _toastTimer.Stop();
        _slideTimer.Stop();
        _detailTimer.Stop();
        _playTimer.Stop();
        _animateTimer.Stop();
        if (_saveTimer.IsEnabled) SavePreferences();
        _first?.Dispose();
        _reader.Dispose();
        _background.Dispose();
        _thumbReader.Dispose();
        // Leave the first Closing callback before calling Close again.
        // A continuous stream of render work can starve a background continuation.
        await Dispatcher.Yield(DispatcherPriority.Normal);
        await _videoPlayer.DisposeAsync();
        if (_music != null) await _music.DisposeAsync();
        await CloseWebAsync();
        if (_componentTask != null) await _componentTask;
        if (_updateTask != null) await _updateTask;
        _closed = true;
        Close();
    }
}
