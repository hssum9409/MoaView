using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

internal partial class ArchiveBrowser : UserControl, IWorkspace
{
    internal sealed record Entry(FileStamp File, ArchiveMember Member)
    {
        public string Name => Member.Name;
        public string Date => Member.Modified.ToString("yyyy-MM-dd  HH:mm");
        public string Extension => Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
        public string Size => Member.Length >= 1048576 ? $"{Member.Length / 1048576d:N1} MiB" :
            Member.Length >= 1024 ? $"{Member.Length / 1024d:N0} KiB" : $"{Member.Length:N0} B";
        public string Tint => Member.Kind switch
        {
            ArchiveKind.Ebook => "#3C2F28", ArchiveKind.Picture => "#1E3D36",
            ArchiveKind.Video or ArchiveKind.Audio => "#283753", _ => "#32343A"
        };
        public string Ink => Member.Kind switch
        {
            ArchiveKind.Ebook => "#FFC992", ArchiveKind.Picture => "#92E8C0",
            ArchiveKind.Video or ArchiveKind.Audio => "#AACBFF", _ => "#BCC1CF"
        };
    }

    private readonly CancellationTokenSource _lifetime = new();
    private readonly Entry[] _all;
    private Entry[] _filtered = [];
    private bool _tiles, _reverse, _disposed;
    private string _order = "Name";
    private int _page, _capacity = 1;
    private Task? _saving;
    private ListBox Active => _tiles ? Tiles : Rows;
    internal ArchiveContents? Contents { get; }
    internal int MatchCount => _filtered.Length;

    internal ArchiveBrowser(FileStamp file, ArchiveContents contents)
    {
        InitializeComponent();
        Contents = contents;
        Heading.Text = Path.GetFileName(file.Path);
        _all = contents.Items.Select(member => new Entry(file, member)).ToArray();
        RefreshList();
    }

    internal ArchiveBrowser(List<FileStamp> books)
    {
        InitializeComponent();
        Heading.Text = "전자책";
        _all = books.OrderBy(book => Path.GetFileName(book.Path), StringComparer.CurrentCultureIgnoreCase)
            .Select(book => new Entry(book, new ArchiveMember(Path.GetFileName(book.Path), -1, book.Size,
            new DateTime(book.WriteTime, DateTimeKind.Utc).ToLocalTime(), ArchiveKind.Ebook))).ToArray();
        Save.Visibility = Visibility.Collapsed;
        RefreshList();
    }

    private void RefreshList()
    {
        if (_all == null || _disposed) return;
        string query = Search.Text.Trim();
        var entries = _all.Where(e => e.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
        // The catalog already has natural, folder-by-folder order.
        if (_order == "Size") entries = entries.OrderBy(e => e.Member.Length);
        if (_order == "Date") entries = entries.OrderBy(e => e.Member.Modified);
        _filtered = (_reverse ? entries.Reverse() : entries).ToArray();
        _page = 0;
        string arrow = _reverse ? "  ↓" : "  ↑";
        ByName.Content = "이름" + (_order == "Name" ? arrow : "");
        ByDate.Content = "수정한 날짜" + (_order == "Date" ? arrow : "");
        BySize.Content = "크기" + (_order == "Size" ? arrow : "");
        Description.Text = $"{_filtered.Length:N0}개 항목  ·  {_filtered.Sum(i => i.Member.Length) / 1048576d:N1} MiB";
        Empty.Visibility = _filtered.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Present();
    }

    private void Present(Entry? keep = null)
    {
        var selection = keep ?? Active.SelectedItem as Entry;
        Rows.Visibility = _tiles ? Visibility.Collapsed : Visibility.Visible;
        Tiles.Visibility = _tiles ? Visibility.Visible : Visibility.Collapsed;
        TileMode.Background = (System.Windows.Media.Brush)FindResource(_tiles ? "Pinned" : "Base");
        ListMode.Background = (System.Windows.Media.Brush)FindResource(_tiles ? "Base" : "Pinned");
        int columns = Math.Clamp((int)ActualWidth / 208, 2, 7);
        Tiles.Tag = columns;
        _capacity = columns * Math.Clamp((int)(ActualHeight - 175) / 102, 1, 9);
        if (keep != null) _page = Math.Max(0, Array.IndexOf(_filtered, keep)) / _capacity;
        int pages = Math.Max(1, (_filtered.Length + _capacity - 1) / _capacity);
        _page = Math.Clamp(_page, 0, pages - 1);
        Range.Text = $"{_page + 1} / {pages}";
        Pager.Visibility = _tiles && pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        Active.ItemsSource = _tiles ? _filtered.Skip(_page * _capacity).Take(_capacity).ToArray() : _filtered;
        Active.SelectedItem = selection != null && Active.Items.Contains(selection) ? selection :
            Active.Items.OfType<Entry>().FirstOrDefault(e => e.Member.Kind != ArchiveKind.Subtitle) ?? Active.Items.OfType<Entry>().FirstOrDefault();
        if (Active.SelectedItem != null) Active.ScrollIntoView(Active.SelectedItem);
        UpdateAction();
    }

    private ArchiveMember? Playable(ArchiveMember item) => item.Kind != ArchiveKind.Subtitle ? item :
        Contents?.Tracks.FirstOrDefault(t => t.Kind == ArchiveKind.Video && string.Equals(
            Path.ChangeExtension(t.Name, null), Path.ChangeExtension(item.Name, null), StringComparison.OrdinalIgnoreCase));

    private void UpdateAction()
    {
        var selected = Active.SelectedItem as Entry;
        var item = selected == null ? null : Playable(selected.Member);
        Save.IsEnabled = selected != null && _saving is not { IsCompleted: false };
        Open.IsEnabled = item != null;
        Open.Content = item?.Kind switch
        {
            ArchiveKind.Video or ArchiveKind.Audio => "▷  바로 재생",
            ArchiveKind.Ebook => "책 읽기",
            ArchiveKind.Picture => "사진첩 열기",
            _ => "열기"
        };
        var subtitle = selected?.Member.Kind == ArchiveKind.Subtitle ? selected.Member :
            item?.Kind == ArchiveKind.Video ? Contents?.SubtitleFor(item) : null;
        Note.Text = item == null && selected != null ? "같은 이름의 영상이 없습니다." :
            subtitle != null ? "자막  ·  " + Path.GetFileName(subtitle.Name) : "두 번 클릭하거나 Enter를 눌러 여세요.";
        Note.ToolTip = Note.Text;
    }

    private void OnSize(object sender, SizeChangedEventArgs e)
    {
        Search.Width = ActualWidth < 760 ? 169 : 216;
        Placeholder.Width = Search.Width;
        Placeholder.Margin = new Thickness(-Search.Width - 1, 0, 0, 0);
        if (_tiles) Present(Active.SelectedItem as Entry);
    }

    private void Selection(object sender, SelectionChangedEventArgs e) => UpdateAction();
    private void Filter(object sender, TextChangedEventArgs e)
    {
        if (Placeholder == null) return;
        Placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshList();
    }

    private async void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await Command("OpenMember"); }
        if (e.Key == Key.Escape) { e.Handled = true; Search.Clear(); Active.Focus(); }
    }

    private async void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin && ItemsControl.ContainerFromElement(Active, origin) is ListBoxItem)
        {
            e.Handled = true;
            await Command("OpenMember");
        }
    }

    private async void Clicked(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string action }) return;
        e.Handled = true;
        await Command(action);
    }

    public async Task Command(string action)
    {
        if (_disposed) return;
        switch (action)
        {
            case "Search": Search.Focus(); Search.SelectAll(); break;
            case "List" or "Tiles":
                var selected = Active.SelectedItem as Entry;
                _tiles = action == "Tiles"; Present(selected); break;
            case "Name" or "Date" or "Size":
                _reverse = _order == action && !_reverse;
                _order = action;
                RefreshList();
                break;
            case "PageNext" or "PageBack" when _tiles:
                _page += action == "PageNext" ? 1 : -1;
                Present();
                break;
            case "Previous" or "Next" or "First" or "Last" or "PageNext" or "PageBack" when Active.Items.Count > 0:
                int index = action switch
                {
                    "First" => 0, "Last" => Active.Items.Count - 1,
                    _ => Active.SelectedIndex + (action is "Previous" or "PageBack" ? -1 : 1) * (action is "PageNext" or "PageBack" ? 8 : 1)
                };
                Active.SelectedIndex = Math.Clamp(index, 0, Active.Items.Count - 1);
                Active.ScrollIntoView(Active.SelectedItem);
                break;
            case "OpenMember" or "Play" when Active.SelectedItem is Entry entry && Playable(entry.Member) is { } member:
                if (Window.GetWindow(this) is MainWindow window)
                    await window.OpenMember(this, entry.File, member, entry.Member.Kind == ArchiveKind.Subtitle ? entry.Member : null);
                break;
            case "SaveCopy" when Contents != null && Active.SelectedItem is Entry item && _saving is not { IsCompleted: false }:
                var save = new SaveFileDialog { FileName = Path.GetFileName(item.Name), Title = "선택한 파일 풀기",
                    DefaultExt = Path.GetExtension(item.Name), OverwritePrompt = false };
                if (save.ShowDialog(Window.GetWindow(this)) != true || _disposed) break;
                Save.IsEnabled = false;
                Note.Text = "파일을 저장하는 중…";
                try
                {
                    await (_saving = PhotoArchive.SaveCopyAsync(item.File, item.Member, save.FileName, _lifetime.Token));
                    Note.Text = "선택한 파일을 저장했습니다.";
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { Note.Text = File.Exists(save.FileName) ? "같은 이름의 파일이 있습니다. 다른 이름을 지정해 주세요." : "파일을 저장할 수 없습니다."; }
                finally { Save.IsEnabled = true; }
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _lifetime.Cancel();
        if (_saving is { IsCompleted: false })
        {
            try { await _saving; } catch (Exception e) when (e is not OutOfMemoryException) { }
        }
        _lifetime.Dispose();
    }
}
