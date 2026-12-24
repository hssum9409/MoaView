using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private sealed record RootRow(string Directory, string Label, int Count);
    private string[]? _pendingParents;

    private void ClearFolderOffer()
    {
        _pendingParents = null;
        ChildOffer.Visibility = Visibility.Collapsed;
    }

    private void OfferSubfolders(string[] roots)
    {
        if (SidePanel.Tag as string != "Library") TogglePanel("Library");
        _pendingParents = roots;
        string target = roots.Length == 1 ? $"‘{FolderName(roots[0])}’" : $"선택한 폴더 {roots.Length:N0}개";
        ChildOffer.Text = $"{target}에 바로 열 파일이 없습니다. 아래에서 하위 폴더를 포함해 보세요.";
        ChildOffer.Visibility = Visibility.Visible;
        ChildOffer.BringIntoView();
    }

    private void UpdateSortButtons()
    {
        foreach (Button button in SortChoices.Children)
        {
            bool active = (string)button.Tag == "Sort:" + _settings.Sort;
            button.Foreground = BrushOf(active ? "Accent" : "Light");
            button.BorderBrush = BrushOf(active ? "Accent" : "Line");
            AutomationProperties.SetItemStatus(button, active ? "선택됨" : "");
        }
    }

    private async Task SetSort(MediaSort order)
    {
        if (_settings.Sort == order) return;
        _settings.Sort = order;
        UpdateSortButtons();
        QueueSave();
        if (_scan == null) await RefreshFolder();
    }

    private Task ChangeRecursion()
    {
        bool enabled = IncludeChildren.IsChecked == true;
        if (enabled && _pendingParents is { } parents)
        {
            ClearFolderOffer();
            return OpenRootsAsync(parents, true, false);
        }
        if (_roots.Length == 0)
        {
            _recursive = enabled;
            return Task.CompletedTask;
        }
        return OpenRootsAsync(_roots, enabled, true);
    }

    private static string FolderName(string path) =>
        Path.GetFileName(path) is { Length: > 0 } name ? name : path;

    private void UpdateFolderRows()
    {
        string? selected = (FolderList.SelectedItem as RootRow)?.Directory;
        var counts = _catalog.Sections.GroupBy(s => s.Root, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Count), StringComparer.OrdinalIgnoreCase);
        var rows = _roots.Select((path, i) =>
            new RootRow(path, $"{i + 1}.  {FolderName(path)}", counts.GetValueOrDefault(path))).ToArray();
        FolderList.ItemsSource = rows;
        int hit = Array.FindIndex(rows, row => string.Equals(row.Directory, selected, StringComparison.OrdinalIgnoreCase));
        FolderList.SelectedIndex = rows.Length == 0 ? -1 : Math.Max(0, hit);
        if (FolderList.SelectedItem != null) FolderList.ScrollIntoView(FolderList.SelectedItem);
        FolderSummary.Text = rows.Length == 0 ? "탐색할 폴더" : $"폴더 순서  ·  {rows.Length:N0}개";
        FolderList.Visibility = FolderJump.Visibility = ShowIf(rows.Length > 0);
        FolderActions.Visibility = ShowIf(rows.Length > 1);
        FolderSteps.Visibility = ShowIf(_catalog.Sections.Length > 1 || (_roots.Length == 1 && !_recursive));
        UpdateFolderActions();
        UpdateFolderPosition();
    }

    private void UpdateFolderPosition()
    {
        int index = _catalog.SectionAt(_index);
        var section = index >= 0 ? _catalog.Sections[index] : null;
        bool show = section != null && (_roots.Length > 1 || _catalog.Sections.Length > 1);
        FolderTitle.Visibility = FolderPosition.Visibility = ShowIf(show);
        FolderTitle.Text = section == null ? "" : FolderName(section.Directory) + "  /";
        FolderTitle.ToolTip = section?.Directory;
        FolderPosition.Text = show ? $"{index + 1:N0} / {_catalog.Sections.Length:N0}   {FolderName(section!.Directory)}" : "";
        FolderPosition.ToolTip = section?.Directory;
        OrderHint.Text = ShuffleEnabled ? (_slides ? "슬라이드쇼에 무작위 순서를 사용 중입니다." : "사진 무작위 탐색이 켜져 있습니다. 순서대로 보려면 설정에서 꺼 주세요.") : "";
        OrderHint.Visibility = ShowIf(ShuffleEnabled);
    }

    private void FolderSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateFolderActions();

    private void UpdateFolderActions()
    {
        int index = FolderList.SelectedIndex;
        FolderUp.IsEnabled = index > 0;
        FolderDown.IsEnabled = index >= 0 && index + 1 < _roots.Length;
        FolderRemove.IsEnabled = index >= 0 && _roots.Length > 1;
        FolderJump.IsEnabled = FolderList.SelectedItem is RootRow { Count: > 0 };
    }

    private async void FolderDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(FolderList, source) is ListBoxItem)
            await Execute("FolderJump");
    }

    private async void FolderListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await Execute("FolderJump");
    }

    private async Task EditFolders(string command)
    {
        ClearFolderOffer();
        int index = FolderList.SelectedIndex;
        if (index < 0 || index >= _roots.Length) return;
        if (command == "FolderJump")
        {
            var section = _catalog.Sections.FirstOrDefault(s => s.Root == _roots[index]);
            if (section != null) await GoTo(section.Start);
            return;
        }
        var roots = _roots.ToList();
        if (command == "FolderRemove")
        {
            if (roots.Count <= 1) return;
            roots.RemoveAt(index);
        }
        else
        {
            int target = index + (command == "FolderUp" ? -1 : 1);
            if (target < 0 || target >= roots.Count) return;
            (roots[index], roots[target]) = (roots[target], roots[index]);
        }
        await OpenRootsAsync(roots.ToArray(), _recursive, true);
    }

    private async Task GoToFolder(int delta)
    {
        var sections = _catalog.Sections;
        if (_roots.Length == 1 && !_recursive)
        {
            var current = _roots[0];
            var sequence = _request;
            var token = _folderCts.Token;
            bool wrap = _settings.LoopFolder;
            try
            {
                bool audio = _audioCatalog;
                var sibling = await Task.Run(() => FolderCatalog.FindSibling(current, delta, wrap, token, audio), token);
                if (token.IsCancellationRequested || sequence != _request || _scan != null) return;
                if (sibling == null) Notify(delta > 0 ? "다음 폴더가 없습니다." : "이전 폴더가 없습니다.");
                else await OpenRootsAsync([sibling], false, false, audioOnly: audio);
            }
            catch (OperationCanceledException) { }
            return;
        }
        if (sections.Length < 2) return;
        int next = _catalog.SectionAt(_index) + delta;
        if (_settings.LoopFolder) next = (next + sections.Length) % sections.Length;
        if (next >= 0 && next < sections.Length) await GoTo(sections[next].Start);
    }
}
