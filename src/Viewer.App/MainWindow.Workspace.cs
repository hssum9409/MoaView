using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

internal interface IWorkspace : IAsyncDisposable
{
    Task Command(string action);
}

public partial class MainWindow
{
    // A command-line photo can be closed while only the lightweight preview exists.
    internal IWorkspace? Workspace => WorkspaceHost?.Content as IWorkspace;
    private bool _resumeMovie, _resumeAnimation;
    private Task? _endingWorkspace;
    private string? _singleTitle;
    private CancellationTokenSource? _archiveLoad;

    private async Task OpenArchive(string input, bool browse = false)
    {
        if (MediaLibrary.LocalPath(input) is not { } path) { Notify("로컬 ZIP·CBZ 파일을 선택해 주세요."); return; }
        _archiveLoad?.Cancel();
        using var cancel = new CancellationTokenSource();
        _archiveLoad = cancel;
        try
        {
            var stamp = FileStamp.Inspect(path);
            var entries = await Task.Run(() => PhotoArchive.Inspect(stamp, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested || _closing || Workspace != null) return;
            if (!browse && entries.Books.Length == 0 && entries.Pictures.Length > 0)
            {
                var reader = new BookView(entries.Pictures, stamp, _settings.RepeatGifs);
                MountWorkspace(reader, Path.GetFileName(path));
                await reader.Show(0, false);
            }
            else if (!browse && entries.Books.Length == 1 && entries.Tracks.Length == 0 && entries.Pictures.Length == 0)
            {
                var book = entries.Books[0];
                await OpenBook(new BookSource(stamp, book.Ordinal), book.Name);
            }
            else MountWorkspace(new ArchiveBrowser(stamp, entries), Path.GetFileName(path));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { if (!cancel.IsCancellationRequested) Notify(ErrorReason(ex)); }
        finally { if (_archiveLoad == cancel) _archiveLoad = null; }
    }

    private async Task ReadVertically(bool comic = false)
    {
        var photos = _files.Where(p => MediaLibrary.Classify(p) == MediaKind.Picture).Select(p => new ArchivePicture(p, -1)).ToArray();
        if (photos.Length == 0) { Notify("먼저 사진이 있는 폴더를 열어 주세요."); return; }
        int initial = Array.FindIndex(photos, p => p.Name == _path);
        if (comic) { await OpenComic(photos, null, Math.Max(0, initial)); return; }
        var reader = new BookView(photos, null, _settings.RepeatGifs);
        MountWorkspace(reader, "세로 이어보기");
        await reader.Show(Math.Max(0, initial), true);
    }

    private void MountWorkspace(IWorkspace view, string heading)
    {
        StopWeb();
        TogglePanel("HidePanel");
        if (_slides) SetSlideshow(false);
        _resumeMovie = _videoPlayer.Session?.WantsPlayback == true;
        _resumeAnimation = _animationPlaying;
        _videoPlayer.Arrows.Interrupt();
        if (_resumeMovie) _videoPlayer.Session!.SetPause(true);
        if (_resumeAnimation) PauseAnimation();
        ClearOutput();
        ContentGrid.Visibility = MainActions.Visibility = ThumbPanel.Visibility = Toolbar.Visibility =
            FileHeader.Visibility = Counter.Visibility = Visibility.Collapsed;
        _singleTitle = Title;
        AttachWorkspace(view, heading);
    }

    private void AttachWorkspace(IWorkspace view, string heading)
    {
        HideMediaFeedback();
        WorkspaceHost.Content = view;
        ExitWorkspace.Content = _readers.TryPeek(out var parent) ?
            parent.View is ArchiveBrowser ? "목록으로" : "사진첩으로" :
            view switch { ReadingView => "읽기 종료", ArchiveBrowser => "목록 닫기", BookView => "사진첩 닫기", _ => "한 화면으로" };
        Title = heading + "  ·  모아뷰";
        WorkspaceHeading.Text = heading;
        WorkspaceHeading.ToolTip = heading;
        WorkspaceHost.Visibility = ExitWorkspace.Visibility = WorkspaceHeading.Visibility = Visibility.Visible;
        UpdateOverlays();
        if (IsActive) Keyboard.Focus(this);
        UpdateLayout();
    }

    private Task CloseWorkspace()
    {
        if (_endingWorkspace is { IsCompleted: false }) return _endingWorkspace;
        return _endingWorkspace = CloseAll();
    }

    private async Task CloseAll()
    {
        if (_returning is { IsCompleted: false }) await _returning;
        if (Workspace is { } workspace) await LeaveWorkspace(workspace);
    }

    private async Task LeaveWorkspace(IWorkspace workspace)
    {
        StopWeb();
        StopOverlays();
        long resumeAt = -1;
        if (workspace is SplitView { Comparing: false, First: { } first } && first.Current == _path &&
            first.Video.Session != null)
        {
            _videoPlayer.Arrows.CopyFrom(first.Video.Arrows);
            resumeAt = first.Video.DisplayTime;
            _resumeMovie = first.WantsPlayback;
            SetMuted(first.Muted);
        }
        _floating?.Float(false);
        _floating = null;
        await workspace.DisposeAsync();
        while (_readers.TryPop(out var previous)) await previous.View.DisposeAsync();
        WorkspaceHost.Content = null;
        if (_closing) return;
        ReleaseWebPhotos();
        Title = _singleTitle ?? "모아뷰";
        _singleTitle = null;
        WorkspaceHost.Visibility = ExitWorkspace.Visibility = WorkspaceHeading.Visibility = Visibility.Collapsed;
        ContentGrid.Visibility = MainActions.Visibility = Counter.Visibility = Visibility.Visible;
        FileHeader.Visibility = ShowIf(_path != null || _image != null);
        UpdateChrome();
        UpdateStrip();
        UpdateLayout();
        ApplyDisplay(CurrentDisplay);
        if (_videoPlayer.Session is { } original)
        {
            _videoPlayer.SetSound(_isMuted, PlaybackVolume);
            if (resumeAt >= 0 && resumeAt < original.Length) _videoPlayer.Seek(resumeAt);
            if (_resumeMovie) _videoPlayer.Resume();
        }
        if (_resumeAnimation && _image?.Info.Animated == true) { _animationPlaying = true; StartAnimationClock(); }
        if (_changedPaths.Count > 0) _refreshTimer.Start();
        if (IsActive) Keyboard.Focus(this);
    }

    private async Task StartSplit(int count)
    {
        var deck = new SplitView(_settings, _videoPlayer, false);
        MountWorkspace(deck, "분할 보기");
        await deck.ArrangePanes(count);
        var starts = new List<string>();
        if (_path != null) starts.Add(_path);
        foreach (var section in _catalog.Sections)
        {
            if (starts.Count == count) break;
            if (!starts.Any(s => string.Equals(Path.GetDirectoryName(s), section.Directory, StringComparison.OrdinalIgnoreCase)))
                starts.Add(_files[section.Start]);
        }
        await Task.WhenAll(starts.Select((path, i) => deck.Panes[i].Open(path, i == 0 && HasPlayback
            ? new PlaybackPosition(_videoPlayer.DisplayTime, _resumeMovie, _isMuted) : null)));
        if (deck.First is { } first && first.Current == _path) first.Video.Arrows.CopyFrom(_videoPlayer.Arrows);
    }

    private async Task CompareSelection()
    {
        string[] photos = SelectedPhotos();
        if (photos.Length < 2)
        {
            var dialog = new OpenFileDialog { Multiselect = true, Title = "비교할 사진 2~4장 선택", Filter = "사진|" + MediaLibrary.AllPictures };
            if (_path != null) dialog.InitialDirectory = Path.GetDirectoryName(_path);
            if (dialog.ShowDialog(this) != true) return;
            photos = dialog.FileNames;
        }
        await ShowComparison(photos);
    }

    private string[] SelectedPhotos() => ThumbList.SelectedItems.OfType<string>()
        .Where(p => MediaLibrary.Classify(p) == MediaKind.Picture).ToArray();

    internal async Task ShowComparison(string[] paths)
    {
        if (paths.Length is < 2 or > 4 || paths.Any(p => MediaLibrary.Classify(p) != MediaKind.Picture || MediaLibrary.LocalPath(p) == null))
        {
            Notify("비교할 사진을 2장부터 4장까지 골라 주세요.");
            return;
        }
        var deck = new SplitView(_settings, _videoPlayer, true);
        MountWorkspace(deck, "사진 비교");
        await deck.ArrangePanes(paths.Length);
        await Task.WhenAll(paths.Select((path, i) => deck.Panes[i].Open(path)));
    }
}

internal readonly record struct PlaybackPosition(long Time, bool Playing, bool Muted);
