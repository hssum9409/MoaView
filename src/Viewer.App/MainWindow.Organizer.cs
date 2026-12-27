using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    internal LibraryStore LibraryData { get; set; } = new(Path.Combine(ViewerSettings.DataPath, "library.sqlite"));
    private Dictionary<string, FileMark> _marks = new(StringComparer.OrdinalIgnoreCase);
    private FolderCatalog _unfiltered = FolderCatalog.Empty;
    private LibraryFilter? _filter;
    private int _minStars;
    private MediaKind _kind;
    private SavedList? _activeList;

    private void ShowOrganizer()
    {
        _marks = LibraryData.Marks(_unfiltered.Files);
        UpdateMark();
        HighlightFilter();
    }

    private void UpdateMark()
    {
        bool enabled = _path != null && _index >= 0;
        MarkedName.Text = enabled ? Path.GetFileName(_path) : "열린 파일이 없습니다.";
        Scores.IsEnabled = FavoriteButton.IsEnabled = HoldButton.IsEnabled = enabled;
        var value = enabled ? _marks.GetValueOrDefault(_path!) : default;
        for (int i = 1; i <= 5; i++)
            ((Button)Scores.Children[i]).Foreground = i <= value.Stars ? BrushOf("Accent") : BrushOf("Dim");
        Highlight(FavoriteButton, value.Favorite);
        Highlight(HoldButton, value.Hold);
        FilterResult.Text = _filter != null ? $"전체 {_unfiltered.Files.Length:N0}개 중 {_files.Length:N0}개 표시 중" : $"전체 {_files.Length:N0}개";
    }

    private void Highlight(Button button, bool active)
    {
        button.Foreground = BrushOf(active ? "Accent" : "Light");
        button.Background = BrushOf(active ? "Pinned" : "Line");
        System.Windows.Automation.AutomationProperties.SetItemStatus(button, active ? "선택됨" : "");
    }

    private void ResetFilterControls()
    {
        _minStars = 0;
        _kind = MediaKind.Unknown;
        FilterFavorite.IsChecked = FilterHold.IsChecked = false;
        FilterExtensions.Clear();
        HighlightFilter();
    }

    private void HighlightFilter()
    {
        for (int i = 0; i < KindChoices.Children.Count; i++) Highlight((Button)KindChoices.Children[i], i == (int)_kind);
        for (int i = 0; i < MinimumScores.Children.Count; i++) Highlight((Button)MinimumScores.Children[i], _minStars == i);
    }

    private async Task Organize(string command)
    {
        if (command.StartsWith("Kind") || command.StartsWith("Minimum"))
        {
            if (command.StartsWith("Kind"))
                _kind = command switch { "KindPicture" => MediaKind.Picture, "KindVideo" => MediaKind.Video, _ => MediaKind.Unknown };
            else _minStars = Math.Clamp(command[^1] - '0', 0, 5);
            HighlightFilter();
            return;
        }
        FolderCatalog? filtered = null;
        if (command is "ClearFilter" or "ApplyFilter")
        {
            if (command == "ClearFilter") ResetFilterControls();
            var requested = new LibraryFilter(_kind, _minStars, FilterFavorite.IsChecked == true, FilterHold.IsChecked == true, FilterExtensions.Text);
            if (requested.UsesMarks || OrganizePanel.Visibility == Visibility.Visible)
                _marks = LibraryData.Marks(_unfiltered.Files);
            if (requested.Active) filtered = requested.Apply(_unfiltered, _marks);
            if (filtered?.Files.Length == 0)
            { FilterResult.Text = "일치하는 파일이 없어 기존 목록을 유지합니다."; return; }
            _filter = requested.Active ? requested : null;
            SetSlideshow(false);
        }
        else
        {
            if (_path == null || _index < 0) { Notify("먼저 파일을 열어 주세요."); return; }
            if (IsWebPhoto(_path)) { Notify("웹 사진은 사본으로 저장한 뒤 표시를 남길 수 있습니다."); return; }
            bool refilter = _filter?.UsesMarks == true;
            if (refilter && !OrganizePanel.IsVisible) _marks = LibraryData.Marks(_unfiltered.Files);
            var next = LibraryData.ChangeMark(_path, previous => command switch
            {
                "Favorite" => previous with { Favorite = !previous.Favorite },
                "Hold" => previous with { Hold = !previous.Hold },
                _ => previous with { Stars = Math.Clamp(command[^1] - '0', 0, 5) }
            });
            if (next == default) _marks.Remove(_path); else _marks[_path] = next;
            UpdateMark();
            Notify(command switch
            {
                "Favorite" => next.Favorite ? "즐겨찾기에 추가했습니다." : "즐겨찾기에서 뺐습니다.",
                "Hold" => next.Hold ? "보류로 표시했습니다." : "보류를 해제했습니다.",
                _ => next.Stars == 0 ? "별점을 지웠습니다." : $"별점  {new string('★', next.Stars)}"
            });
            if (!refilter) return;
        }
        int prior = _index;
        SetFiles(_unfiltered, _path, filtered);
        if (_index < 0 && _files.Length > 0) await GoTo(Math.Clamp(prior, 0, _files.Length - 1));
    }

    private SavedList Snapshot(string name, string[] roots)
    {
        int i = Array.FindIndex(_unfiltered.Files, p => string.Equals(p, _path, StringComparison.OrdinalIgnoreCase));
        int section = _unfiltered.SectionAt(i);
        int offset = section < 0 ? 0 : i - _unfiltered.Sections[section].Start;
        var playback = Workspace is SplitView { Comparing: false, First: { } first } &&
            first.Current == _path && first.Video.Session != null ? first.Video : _videoPlayer;
        long position = HasPlayback && (!playback.HasEnded || playback.DisplayedFrame != null) ? playback.DisplayTime : 0;
        return new(name, roots, _recursive, _settings.Sort, _stamp, offset, position);
    }

    private void SaveCheckpoint()
    {
        if (_activeList == null || _path == null || _index < 0 || _stamp.Path != _path) return;
        try
        {
            var updated = Snapshot(_activeList.Name, _activeList.Roots);
            if (updated == _activeList) return;
            LibraryData.UpdatePosition(_activeList, updated);
            _activeList = updated;
        }
        catch (InvalidDataException ex) { if (!_closing) Notify(ex.Message); }
    }

    private void RefreshLists(string? name = null)
    {
        SaveCheckpoint();
        string? chosen = name ?? _activeList?.Name ?? (SavedLists.SelectedItem as SavedList)?.Name;
        var lists = LibraryData.Lists();
        SavedLists.ItemsSource = lists;
        SavedLists.SelectedItem = lists.FirstOrDefault(item => item.Name == chosen) ?? lists.FirstOrDefault();
        ListNotice.Text = lists.Count == 0 ? "저장한 목록이 없습니다." :
            _activeList == null ? "" : $"현재 ‘{_activeList.Name}’ 이어보기 중";
        UpdateListDetails();
    }

    private void ListSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateListDetails();
    private void UpdateListDetails()
    {
        if (SavedLists.SelectedItem is not SavedList list)
        {
            ListDetails.Text = "";
            MissingPanel.Visibility = Visibility.Collapsed;
            return;
        }
        string position = list.Position > 0 ? "  ·  " + TimeLabel(list.Position) : "";
        ListDetails.Text = $"폴더 {list.Roots.Length}개{(list.Recursive ? " · 하위 포함" : "")}\n{Path.GetFileName(list.Last.Path)}{position}";
        string[] missing = list.Roots.Where(p => MediaLibrary.LocalPath(p) == null || !Directory.Exists(p)).ToArray();
        MissingRoots.ItemsSource = missing;
        MissingRoots.SelectedIndex = missing.Length > 0 ? 0 : -1;
        MissingPanel.Visibility = ShowIf(missing.Length > 0);
    }

    private async Task CollectionCommand(string action)
    {
        var selected = SavedLists.SelectedItem as SavedList;
        if (action is "SaveList" or "UpdateList")
        {
            if (_webAlbums.Any(album => _roots.Contains(album.Folder, StringComparer.OrdinalIgnoreCase)))
            { ListNotice.Text = "임시 웹 사진을 사본으로 저장한 뒤 해당 폴더를 등록하세요."; return; }
            if (_roots.Length == 0 || _path == null || _stamp.Path != _path || _index < 0)
            { ListNotice.Text = "먼저 저장할 폴더를 열어 주세요."; return; }
            string name = action == "UpdateList" ? selected?.Name ?? "" : ListName.Text.Trim();
            if (name.Length == 0) { ListNotice.Text = "목록 이름을 입력하거나 목록을 선택하세요."; return; }
            if (action == "SaveList" && LibraryData.Lists().Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            { ListNotice.Text = "같은 이름이 있습니다. 바꾸려면 해당 목록을 선택하고 ‘목록 갱신’을 누르세요."; return; }
            SaveCheckpoint();
            var snapshot = Snapshot(name, _roots);
            LibraryData.SaveList(snapshot);
            _activeList = snapshot;
            ListName.Clear();
            RefreshLists(name);
            ListNotice.Text = $"‘{name}’ 목록을 저장했습니다.";
            return;
        }
        if (selected == null) { ListNotice.Text = "저장한 목록을 선택해 주세요."; return; }
        if (action == "ForgetList")
        {
            LibraryData.RemoveList(selected.Name);
            if (_activeList?.Name == selected.Name) _activeList = null;
            RefreshLists();
            ListNotice.Text = "저장 기록을 지웠습니다.";
            return;
        }
        if (action == "RelinkList" && MissingRoots.SelectedItem is string original)
        {
            var dialog = new OpenFolderDialog { Title = $"‘{FolderName(original)}’ 폴더 위치 다시 지정" };
            if (dialog.ShowDialog(this) == true) Relink(selected, original, dialog.FolderName);
            return;
        }
        if (action is "ResumeList" or "RestartList") await OpenSavedList(selected, action == "ResumeList");
    }

    internal void Relink(SavedList selected, string original, string replacement)
    {
        if (MediaLibrary.LocalPath(replacement) is not { } path || !Directory.Exists(path)) return;
        int index = Array.FindIndex(selected.Roots, root => string.Equals(root, original, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || selected.Roots.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        if (_activeList?.Name == selected.Name) _activeList = null;
        LibraryData.SaveList(selected.Relink(index, path));
        RefreshLists(selected.Name);
        ListNotice.Text = "폴더 위치를 바꿨습니다. 이어보기로 열어 주세요.";
    }

    private async Task OpenSavedList(SavedList selected, bool resume)
    {
        SaveCheckpoint();
        if (_activeList?.Name == selected.Name) selected = _activeList;
        var roots = selected.Roots.Where(p => Path.IsPathFullyQualified(p) && MediaLibrary.LocalPath(p) != null && Directory.Exists(p)).ToArray();
        if (roots.Length == 0) { ListNotice.Text = "저장한 폴더를 찾을 수 없습니다. 위치를 다시 지정하세요."; return; }
        bool audio = MediaLibrary.Classify(selected.Last.Path) == MediaKind.Audio;
        var catalog = await ScanAsync(roots, selected.Recursive, audio, selected.Sort);
        if (catalog == null) return;
        if (catalog.Files.Length == 0) { ListNotice.Text = "열 수 있는 파일이 없습니다."; return; }
        int target = resume ? selected.Locate(catalog) : 0;
        string next = catalog.Files[target];
        SetSlideshow(false);
        ChangeRoots(roots, selected.Recursive, audio);
        _settings.Sort = selected.Sort;
        UpdateSortButtons();
        QueueSave();
        _activeList = selected;
        SetFiles(catalog, next);
        Observe();
        await SelectFile(next, target, resume ? selected : null);
        if (_activeList != selected) return;
        bool changed = next != selected.Last.Path || _stamp != selected.Last;
        ListNotice.Text = roots.Length != selected.Roots.Length ? $"누락된 폴더 {selected.Roots.Length - roots.Length}개를 건너뛰었습니다." :
            resume && changed ? "원래 파일이 바뀌었거나 없어 사용 가능한 항목을 처음부터 엽니다." : $"‘{selected.Name}’ 열림";
    }

    private sealed record BookmarkRow(VideoBookmark Item, string Label);
    private void UpdateRangeButton()
    {
        RangeButton.Content = _loopA == null ? "A–B 시작점 지정" :
            _loopB == null ? $"A {TimeLabel(_loopA.Value)}   ·   끝점 지정" :
            $"{TimeLabel(_loopA.Value)} – {TimeLabel(_loopB.Value)}   ·   해제";
    }

    private void ShowBookmarks(string? selected = null)
    {
        BookmarkFile.Text = HasPlayback ? Path.GetFileName(_path) : "동영상이나 음악을 열어 주세요.";
        BookmarkNotice.Text = "";
        UpdateRangeButton();
        RangeButton.IsEnabled = HasPlayback;
        var list = _path == null || !HasPlayback ? [] : LibraryData.Bookmarks(_path);
        Bookmarks.ItemsSource = list.Select(b => new BookmarkRow(b, $"{TimeLabel(b.Start)}{(b.End.HasValue ? "–" + TimeLabel(b.End.Value) : "")}    {b.Name}")).ToArray();
        int index = list.FindIndex(b => b.Name == selected);
        Bookmarks.SelectedIndex = list.Count == 0 ? -1 : Math.Max(index, 0);
    }

    private async void BookmarkDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject item && ItemsControl.ContainerFromElement(Bookmarks, item) is ListBoxItem)
            await Execute("GoBookmark");
    }

    private async Task BookmarkCommand(string action)
    {
        if (!HasPlayback || _path == null || _videoPlayer.Session is not { } player) { BookmarkNotice.Text = "동영상이나 음악을 열어 주세요."; return; }
        if (action == "SaveBookmark")
        {
            long start = _loopA ?? _videoPlayer.DisplayTime;
            string name = BookmarkName.Text.Trim();
            if (name == "") name = $"시점 {TimeLabel(start)}";
            if (LibraryData.Bookmarks(_path).Any(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
            { BookmarkNotice.Text = "이미 사용한 이름입니다. 다른 이름을 입력하세요."; return; }
            LibraryData.SaveBookmark(new(name, _stamp, start, _loopB));
            BookmarkName.Clear();
            ShowBookmarks(name);
            BookmarkNotice.Text = "북마크를 저장했습니다.";
        }
        else if (Bookmarks.SelectedItem is BookmarkRow row)
        {
            var b = row.Item;
            if (action == "ForgetBookmark")
            {
                LibraryData.RemoveBookmark(_path, b.Name);
                ShowBookmarks();
                return;
            }
            if (b.File != _stamp || b.File != FileStamp.Inspect(_path))
            { BookmarkNotice.Text = "영상이 바뀌어 저장한 구간을 재생할 수 없습니다."; return; }
            if (_slides) SetSlideshow(false);
            if (b.End.HasValue) SetRepeat(false);
            _loopA = b.End.HasValue ? b.Start : null;
            _loopB = b.End;
            UpdateRangeButton();
            LoopButton.Content = b.End.HasValue ? "A ↔ B" : "A-B";
            if (_videoPlayer.HasEnded)
            {
                long request = _request;
                await _videoPlayer.StopAsync();
                if (_selection.IsCurrent(request)) await StartPlayback(_path, request, forcePlay: true, startAt: b.Start);
            }
            else { _videoPlayer.Seek(b.Start); _videoPlayer.Resume(); }
            BookmarkNotice.Text = b.End.HasValue ? "저장한 구간을 반복합니다." : "저장한 시점에서 재생합니다.";
        }
    }
}
