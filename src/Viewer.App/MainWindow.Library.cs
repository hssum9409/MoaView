using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private string[] _files = [], _roots = [];
    private FolderCatalog _catalog = FolderCatalog.Empty;
    private int _index = -1;
    private bool _recursive, _audioCatalog;
    private readonly HashSet<FileSystemWatcher> _watchers = [];
    private CancellationTokenSource _folderCts = new();
    private CancellationTokenSource? _scan;
    private string? _renamed;
    private readonly HashSet<string> _changedPaths = new(StringComparer.OrdinalIgnoreCase);
    private int _pendingSteps;

    internal Task OpenAsync(string input) => OpenItemsAsync([input]);
    private long _openTicket;

    internal async Task OpenItemsAsync(string[] inputs, bool append = false)
    {
        if (inputs.Length == 0 || _closing) return;
        if ((inputs.Length > 1 || append) && inputs.All(MusicQueue.Accepts))
        {
            ShowMusic(true);
            await Music.AddFiles(inputs);
            return;
        }
        StopWeb();
        long ticket = ++_openTicket;
        if (Presenter != null) EndPresentation();
        _archiveLoad?.Cancel();
        if (Workspace != null) await CloseWorkspace();
        if (_closing || ticket != _openTicket) return;
        if (inputs.Length == 1 && PhotoArchive.IsArchive(inputs[0]) && !Directory.Exists(inputs[0]))
        {
            await OpenArchive(inputs[0]);
            return;
        }
        if (inputs.Any(p => MediaLibrary.IsEbook(p) && !Directory.Exists(p)))
        {
            if (inputs.All(p => MediaLibrary.IsEbook(p) && !Directory.Exists(p)))
                await OpenBooks(inputs);
            else Notify("전자책은 사진이나 폴더와 따로 선택해 주세요.");
            return;
        }
        if (inputs.Length > 1 && inputs.Any(p => PhotoArchive.IsArchive(p) && !Directory.Exists(p)))
        {
            Notify("ZIP·CBZ 파일은 한 번에 하나씩 열어 주세요.");
            return;
        }
        ClearFolderOffer();
        var folders = new List<string>();
        string? selected = null;
        foreach (var input in inputs)
        {
            if (MediaLibrary.LocalPath(input) is not { } local)
            {
                Notify("이 PC에 저장된 파일이나 폴더를 선택해 주세요.");
                return;
            }
            if (Directory.Exists(local)) folders.Add(local);
            else if (Path.GetDirectoryName(local) is { } parent)
            {
                selected ??= local;
                folders.Add(parent);
            }
        }
        if (folders.Count == 0) { Notify("폴더를 열 수 없습니다."); return; }
        var roots = FolderCatalog.Normalize(folders);
        if (append)
            roots = _roots.Concat(roots).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        if (inputs.Length == 1 && !append && selected != null)
        {
            // Start decoding a file from Explorer immediately. Loading the
            // sibling index must not block the first image or cause a reopen.
            SetSlideshow(false);
            ChangeRoots(roots, false, MediaLibrary.Classify(selected) == MediaKind.Audio);
            SetFiles(FolderCatalog.Empty, null);
            var first = SelectFile(selected);
            var catalog = await ScanAsync(roots, false, _audioCatalog);
            if (catalog != null)
            {
                if (!catalog.Files.Contains(selected, StringComparer.OrdinalIgnoreCase))
                {
                    // An explicitly opened hidden or extensionless file is still viewable.
                    string[] paths = [selected, .. catalog.Files];
                    catalog = new(paths, [new(roots[0], roots[0], 0, paths.Length)], catalog.Unreadable);
                }
                SetFiles(catalog, selected);
                Observe();
                if (_pendingSteps != 0)
                {
                    int delta = _pendingSteps;
                    _pendingSteps = 0;
                    await Navigate(delta);
                }
            }
            await first;
            return;
        }
        await OpenRootsAsync(roots, _recursive, append, selected);
    }

    private async Task OpenRootsAsync(string[] roots, bool recursive, bool keepCurrent, string? selected = null, bool audioOnly = false)
    {
        if (keepCurrent) audioOnly = _audioCatalog;
        var catalog = await ScanAsync(roots, recursive, audioOnly);
        if (catalog == null) return;
        if (catalog.Files.Length == 0)
        {
            IncludeChildren.IsChecked = _recursive;
            if (!keepCurrent && catalog.CanSearchChildren)
            {
                OfferSubfolders(roots);
                return;
            }
            Notify(catalog.Unreadable.Length > 0 ? "폴더 목록을 읽을 수 없습니다." :
                audioOnly ? "열 수 있는 음악이 없습니다." : "열 수 있는 사진이나 동영상이 없습니다.");
            return;
        }
        // Commit only after the new selection yields media. Reordering, adding
        // or sorting folders never restarts a movie still in the collection.
        string? preferred = keepCurrent ? _path : selected;
        string next = preferred != null && catalog.Files.Contains(preferred, StringComparer.OrdinalIgnoreCase)
            ? preferred : catalog.Files[0];
        bool retain = keepCurrent && string.Equals(next, _path, StringComparison.OrdinalIgnoreCase);
        if (!keepCurrent) SetSlideshow(false);
        ChangeRoots(roots, recursive, audioOnly, retain);
        SetFiles(catalog, next);
        Observe();
        if (!retain) await SelectFile(next, _index);
        if (catalog == _catalog && catalog.Unreadable.Length > 0)
            Notify($"읽을 수 없는 폴더 {catalog.Unreadable.Length:N0}개를 건너뛰었습니다.");
    }

    private async Task<FolderCatalog?> ScanAsync(string[] roots, bool recursive, bool audioOnly, MediaSort? fixedOrder = null)
    {
        _scan?.Cancel();
        using var source = new CancellationTokenSource();
        _scan = source;
        var ct = source.Token;
        try
        {
            while (true)
            {
                var order = fixedOrder ?? _settings.Sort;
                var result = await Task.Run(() => FolderCatalog.Read(roots, recursive, order, ct, audioOnly), ct);
                if (ct.IsCancellationRequested) return null;
                if (fixedOrder != null || order == _settings.Sort) return result;
            }
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!ct.IsCancellationRequested) Notify("폴더 목록을 읽을 수 없습니다.");
            return null;
        }
        finally
        {
            if (_scan == source) _scan = null;
        }
    }

    private void ChangeRoots(string[] roots, bool recursive, bool audioOnly = false, bool retain = false)
    {
        if (!retain) _videoPlayer.Arrows.BeginFolder();
        SaveCheckpoint();
        _activeList = null;
        _filter = null;
        ResetFilterControls();
        ClearFolderOffer();
        _scan?.Cancel();
        _folderCts.Cancel();
        _folderCts.Dispose();
        _folderCts = new();
        StopObserving();
        _roots = roots;
        _audioCatalog = audioOnly;
        ReleaseWebPhotos();
        IncludeChildren.IsChecked = _recursive = recursive;
        _renamed = null;
        _changedPaths.Clear();
        _pendingSteps = 0;
        _refreshTimer.Stop();
    }

    private void SetFiles(FolderCatalog catalog, string? selected, FolderCatalog? filtered = null)
    {
        if (catalog != _unfiltered && (_filter?.UsesMarks == true || OrganizePanel.Visibility == Visibility.Visible))
        {
            try { _marks = LibraryData.Marks(catalog.Files); }
            catch (InvalidDataException ex) { Notify(ex.Message); }
        }
        _unfiltered = catalog;
        if (_filter != null)
        {
            filtered ??= _filter.Apply(catalog, _marks);
            if (filtered.Files.Length > 0) catalog = filtered;
            else
            {
                _filter = null;
                ResetFilterControls();
                Notify("일치하는 항목이 없어 모든 파일을 표시합니다.");
            }
        }
        string[] paths = catalog.Files;
        bool changed = !_files.SequenceEqual(paths, StringComparer.Ordinal);
        _catalog = catalog;
        _files = paths;
        _index = Array.FindIndex(paths, f => string.Equals(f, selected, StringComparison.OrdinalIgnoreCase));
        if (changed) ResetOrder(paths);
        _syncThumb = true;
        ThumbList.ItemsSource = paths;
        _syncThumb = false;
        UpdateFolderRows();
        UpdateNavigation();
    }

    private void UpdateNavigation()
    {
        Counter.Text = _index >= 0 ? (_filter == null ? "" : "필터   ") + $"{_index + 1:N0}  /  {_files.Length:N0}" : "";
        PreviousButton.IsEnabled = CanMove(-1);
        NextButton.IsEnabled = CanMove(1);
        RandomButton.IsEnabled = _pictures.Length > 1 || (_pictures.Length == 1 && _pictures[0] != _index);
        RandomButton.Foreground = BrushOf(!_slides && _settings.ShufflePhotos ? "Accent" : "Light");
        ThumbButton.IsEnabled = _files.Length > 0;
        UpdateFolderPosition();
        UpdateStrip();
        if (OrganizePanel.Visibility == Visibility.Visible) UpdateMark();
    }

    private void StopObserving()
    {
        foreach (var watcher in _watchers) watcher.Dispose();
        _watchers.Clear();
    }

    private void Observe()
    {
        foreach (string dir in _roots)
        {
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = _recursive,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite |
                        (_recursive ? NotifyFilters.DirectoryName : 0)
                };
                watcher.Changed += OnFolderChange;
                watcher.Created += OnFolderChange;
                watcher.Deleted += OnFolderChange;
                watcher.Renamed += OnFolderChange;
                watcher.Error += OnWatchError;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                watcher?.Dispose();
                Notify("일부 폴더의 변경 사항을 자동으로 확인할 수 없습니다.");
            }
        }
    }

    private void OnWatchError(object sender, ErrorEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (_closing || sender is not FileSystemWatcher watcher || !_watchers.Contains(watcher)) return;
        _refreshTimer.Stop();
        _refreshTimer.Start();
    });

    private void OnFolderChange(object sender, FileSystemEventArgs e)
    {
        if (sender is not FileSystemWatcher watcher) return;
        if (e is not RenamedEventArgs && !MediaLibrary.IsCandidate(e.FullPath, _audioCatalog) &&
            (!watcher.IncludeSubdirectories || e.ChangeType == WatcherChangeTypes.Changed)) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing || !_watchers.Contains(watcher)) return;
            _changedPaths.Add(e.FullPath);
            if (e is RenamedEventArgs r)
            {
                _changedPaths.Add(r.OldFullPath);
                if (string.Equals(r.OldFullPath, _renamed ?? _path, StringComparison.OrdinalIgnoreCase)) _renamed = r.FullPath;
            }
            _refreshTimer.Stop();
            _refreshTimer.Start();
        });
    }

    private async Task RefreshFolder()
    {
        if (_roots.Length == 0 || _path == null || _closing || Workspace != null) return;
        if (_scan != null) { _refreshTimer.Start(); return; }
        try
        {
            var catalog = await ScanAsync(_roots, _recursive, _audioCatalog);
            if (catalog == null || _path == null || Workspace != null) return;
            int oldIndex = _index;
            var path = _renamed ?? _path;
            _renamed = null;
            // Some sync tools and editors preserve both mtime and file size.
            // A real write notification still invalidates that preview.
            bool dirty = _changedPaths.Contains(path);
            _cache.RemoveWhere(k => _changedPaths.Contains(k.Stamp.Path));
            _small.RemoveWhere(k => _changedPaths.Contains(k.Path));
            _changedPaths.Clear();
            if (dirty && !HasPlayback && _settings.DiskCache && _stamp.Size > 0)
            {
                var stamp = _stamp;
                int version = _disk.Generation;
                _ = Task.Run(() => _disk.Forget(stamp, version));
            }
            SetFiles(catalog, path);
            var files = _files;
            if (_index < 0)
            {
                if (files.Length > 0) await SelectFile(files[Math.Clamp(oldIndex, 0, files.Length - 1)]);
                else { await StopCurrent(); ShowError("폴더에 열 수 있는 파일이 없습니다."); }
            }
            else if (FileStamp.Inspect(path) != _stamp) await SelectFile(path);
            else if (dirty && !HasPlayback)
            {
                if (_image?.Info.Count > 1) _reader.Reset();
                await SelectFile(path);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notify("폴더가 변경되었습니다."); }
    }

    private Task GoTo(int index) => index >= 0 && index < _files.Length && index != _index
        ? SelectFile(_files[index], index) : Task.CompletedTask;

    internal Task Navigate(int delta)
    {
        if (_files.Length == 0)
        {
            if (_roots.Length > 0) _pendingSteps += delta;
            return Task.CompletedTask;
        }
        return GoTo(NextTarget(delta));
    }

    private Task StopCurrent()
    {
        _request = _selection.Next();
        _loading.Cancel();
        _loading.Dispose();
        _loading = new();
        EndOpening();
        _animateTimer.Stop();
        _animationVersion++;
        _pendingFrame = null;
        _recentFrames.Clear();
        _detailTimer.Stop();
        _slideTimer.Stop();
        _playTimer.Stop();
        HideMediaFeedback();
        _toastTimer.Stop();
        _drag = null;
        Stage.ReleaseMouseCapture();
        Stage.Cursor = System.Windows.Input.Cursors.Arrow;
        _frameIndex = _playedLoops = 0;
        _view = new Viewport();
        ClearOutput();
        _image = null;
        _stamp = default;
        _playbackKind = MediaKind.Unknown;
        TrackHost.Content = null;
        _mediaFormat = null;
        _renamed = null;
        _fullRequested = false;
        _animationPlaying = false;
        Picture.Source = null;
        Paper.Visibility = MovieArea.Visibility = Transport.Visibility = ErrorView.Visibility = Visibility.Collapsed;
        Welcome.Visibility = WelcomeKeys.Visibility = Pages.Visibility = Toast.Visibility = Visibility.Collapsed;
        PhotoTools.Visibility = Visibility.Collapsed;
        ImageStats.Text = "";
        _loopA = _loopB = null;
        _subtitleUri = null;
        SetRepeat(false);
        LoopButton.Content = "A-B";
        _rate = 1;
        RateButton.Content = "1×";
        return _videoPlayer.StopAsync();
    }

    private void EndOpening()
    {
        _openingTimer.Stop();
        Opening.Visibility = Visibility.Collapsed;
    }

    private async Task SelectFile(string path, int? index = null, SavedList? resume = null)
    {
        var stop = StopCurrent();
        var sequence = _request;
        var token = _loading.Token;
        _path = path;
        _videoPlayer.SelectForArrows(path);
        if (BookmarksPanel.Visibility == Visibility.Visible) ShowBookmarks();
        _index = index ?? Array.FindIndex(_files, p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        Title = Path.GetFileName(path) + "  ·  모아뷰";
        FileTitle.Text = Path.GetFileName(path);
        FileHeader.Visibility = Visibility.Visible;
        UpdateNavigation();
        UpdateChrome();
        UpdateInfo();
        try
        {
            using var first = _first;
            _first = null;
            var stamp = FileStamp.Inspect(path);
            _stamp = stamp;
            var edge = PreviewEdge();
            var key = new PreviewKey(stamp, edge);
            var image = _cache.Get(key);
            if (first != null)
            {
                _openingTimer.Start();
                image = await first.Take(stamp, token);
                if (!_selection.IsCurrent(sequence)) return;
                if (image != null) Remember(key, image);
            }
            if (image == null)
            {
                _openingTimer.Start();
                var probe = await MediaProbe.ReadAsync(stamp, token);
                if (!_selection.IsCurrent(sequence)) return;
                if (probe.Kind == MediaKind.Unknown)
                    throw new InvalidDataException("지원하지 않는 형식이거나 파일이 손상되었습니다.");
                if (probe.Kind is MediaKind.Video or MediaKind.Audio)
                {
                    _playbackKind = probe.Kind;
                    _mediaFormat = probe.Format;
                    await stop;
                    if (!_selection.IsCurrent(sequence)) return;
                    EndOpening();
                    if (IsAudio)
                    {
                        if (MusicPopup.IsOpen) ShowMusic(false);
                        _music?.PauseForTrack();
                        TrackHost.Content = new TrackView(_reader, stamp, probe.Format, token);
                    }
                    await StartPlayback(path, sequence, startAt: resume?.ResumeAt(stamp) ?? 0);
                    if (_selection.IsCurrent(sequence) && BookmarksPanel.Visibility == Visibility.Visible) ShowBookmarks();
                    return;
                }
                image = await ReadFrame(_reader, stamp, 0, edge, token);
                if (!_selection.IsCurrent(sequence)) return;
                Remember(key, image);
            }
            if (!_selection.Accepts(sequence, image.Bitmap.PixelWidth)) return;
            EndOpening();
            Present(image);
            if (image.Info.Animated)
            {
                RememberFrame(0, image);
                _syncPlayback = true;
                ConfigureTransport(image.Info.Count);
                SetRepeat(image.Info.AnimatedGif && _settings.RepeatGifs);
                _syncPlayback = false;
                _animationPlaying = true;
                StartAnimationClock();
            }
            _ = WarmNeighbours(sequence, edge, token);
            ScheduleSlide();
            await stop;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (_selection.IsCurrent(sequence)) ShowError(ErrorReason(ex));
        }
    }

    internal static string ErrorReason(Exception ex) => ex switch
    {
        InvalidDataException or TimeoutException => ex.Message,
        FileNotFoundException or DirectoryNotFoundException => "파일이 이동되었거나 삭제되었습니다.",
        UnauthorizedAccessException => "파일을 읽을 권한이 없습니다.",
        IOException => "파일을 읽지 못했습니다. 다른 파일로 이동하거나 다시 시도해 주세요.",
        _ => "지원하지 않는 형식이거나 파일이 손상되었습니다."
    };

    private void ShowError(string message)
    {
        EndOpening();
        _playTimer.Stop();
        _animateTimer.Stop();
        _playbackKind = MediaKind.Unknown;
        TrackHost.Content = null;
        ClearOutput();
        _image = null;
        ImageStats.Text = "";
        _ = _videoPlayer.StopAsync();
        MovieArea.Visibility = Paper.Visibility = Transport.Visibility = Pages.Visibility = PhotoTools.Visibility = Visibility.Collapsed;
        ErrorView.Visibility = Visibility.Visible;
        ErrorText.Text = message;
        UpdateChrome();
        ScheduleSlide();
    }

    private async Task PasteImage()
    {
        var target = (Workspace as SplitView)?.Active;
        var data = ReadPasteData();
        if (data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            if (target == null || files.Any(f => MediaLibrary.IsEbook(f) || PhotoArchive.IsArchive(f)) ||
                files.Length > 1 && files.All(MusicQueue.Accepts)) await OpenItemsAsync(files);
            else await target.Open(files[0]);
            return;
        }
        if (data?.GetData(DataFormats.Bitmap) is not BitmapSource image)
        {
            string? input = data?.GetData(DataFormats.UnicodeText) as string ?? data?.GetData(DataFormats.Text) as string;
            if (WebImportEnabled && Viewer.Web.WebLink.TryParse(input, out var link)) await PasteWeb(link, target);
            else if (!WebImportEnabled && Uri.TryCreate(input, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
                WebMessage("웹페이지 가져오기 중지됨", "사진 자체나 컴퓨터에 저장한 파일을 복사해 붙여넣으세요.");
            else WebMessage("사진 붙여넣기", "사진이나 파일을 복사한 뒤 Ctrl+V를 누르세요.");
            return;
        }
        StopWeb();
        PixelLimits.Length(image.PixelWidth, image.PixelHeight);
        if (target != null) { await target.OpenClipboard(image); return; }
        if (Workspace != null) await CloseWorkspace();
        if (_closing) return;
        SetSlideshow(false);
        ChangeRoots([], false);
        SetFiles(FolderCatalog.Empty, null);
        var stop = StopCurrent();
        _path = null;
        FileTitle.Text = "클립보드 이미지";
        Title = FileTitle.Text + "  ·  모아뷰";
        FileHeader.Visibility = Visibility.Visible;
        Present(new(new PictureInfo("클립보드", image.PixelWidth, image.PixelHeight), image, 0));
        await stop;
    }
}
