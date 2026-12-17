using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Viewer.Core;
using Viewer.Web;

namespace Viewer.App;

public partial class MainWindow
{
    private readonly List<WebAlbum> _webAlbums = [];
    private WebAlbum? _savingWeb, _offeredWeb;
    private readonly HashSet<Task> _webJobs = [];
    private CancellationTokenSource? _webStop, _webFinish;
    private readonly DispatcherTimer _webTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    internal Func<IDataObject?> ReadPasteData { get; set; } = Clipboard.GetDataObject;
    // Suspended in the viewer. Only the isolated fixture harness supplies an
    // in-memory transport for testing the dormant importer.
    internal bool WebImportEnabled { get; init; }
    internal Func<WebPhotos>? CreateWebReader { get; set; }
    internal bool FetchingWeb => _webStop != null;

    private void SetupWebStatus()
    {
        _webTimer.Tick += (_, _) => { _webTimer.Stop(); WebPopup.IsOpen = false; };
        Deactivated += (_, _) => WebPopup.IsOpen = false;
        Activated += (_, _) => { if (FetchingWeb) ShowWebPopup(); };
        SizeChanged += (_, _) => { if (WebPopup.IsOpen) ShowWebPopup(); };
        LocationChanged += (_, _) => { if (WebPopup.IsOpen) ShowWebPopup(); };
    }

    private void ShowWebPopup()
    {
        if (_closing || !IsLoaded) return;
        WebPopup.PlacementTarget = Root;
        WebPopup.HorizontalOffset = Math.Floor((Root.ActualWidth - WebStatus.Width) / 2);
        WebPopup.VerticalOffset = _full ? 14 : 62;
        WebPopup.IsOpen = IsActive || PointerOverride != null;
    }

    private void WebMessage(string heading, string detail, WebAlbum? offer = null)
    {
        if (_closing) return;
        _webTimer.Stop();
        _offeredWeb = offer;
        WebKeep.Visibility = ShowIf(offer != null);
        WebHeading.Text = heading;
        WebDetail.Text = detail;
        WebStop.Content = "닫기";
        WebStop.ToolTip = "안내 닫기";
        WebFinish.Visibility = Visibility.Collapsed;
        ShowWebPopup();
        _webTimer.Start();
    }

    private void StopWebClick(object sender, RoutedEventArgs e) => StopWeb();
    private void FinishWebClick(object sender, RoutedEventArgs e) => _webFinish?.Cancel();

    private void StopWeb()
    {
        _webTimer.Stop();
        _webStop?.Cancel();
        _webStop = _webFinish = null;
        _offeredWeb = null;
        if (WebPopup != null) WebPopup.IsOpen = false;
    }

    private async Task PasteWeb(Uri link, MediaPane? target)
    {
        if (!WebImportEnabled || CreateWebReader == null) return;
        StopWeb();
        if (target == null) TogglePanel("HidePanel");
        var job = FetchPhotos(link, target);
        _webJobs.Add(job);
        try { await job; }
        finally { _webJobs.Remove(job); }
    }

    private async Task FetchPhotos(Uri link, MediaPane? target)
    {
        using var stop = new CancellationTokenSource();
        using var finish = new CancellationTokenSource();
        _webStop = stop;
        _webFinish = finish;
        WebHeading.Text = $"웹 사진  ·  {link.IdnHost}" + (target != null ? $"  ·  {target.Number.Content}번 칸" : "");
        WebDetail.Text = "공개 페이지와 이미지 서버에 연결하는 중…";
        WebFinish.Visibility = Visibility.Collapsed;
        WebKeep.Visibility = Visibility.Collapsed;
        WebStop.Content = "취소";
        WebStop.ToolTip = "가져오기 취소 (Esc)";
        ShowWebPopup();
        long selection = target?.Version ?? _request;
        bool sliding = target?.Sliding ?? _slides;
        if (sliding)
        {
            if (target == null) SetSlideshow(false);
            else await target.Slideshow(false);
        }
        bool Unchanged() => !_closing && (target == null ? Workspace == null && selection == _request :
            Workspace is SplitView deck && deck.Panes.Contains(target) && target.Version == selection);
        bool committed = false;
        var progress = new Progress<WebProgress>(p =>
        {
            if (_webStop != stop || _closing) return;
            WebDetail.Text = $"확인 {p.Scanned} / {p.Candidates}   ·   사진 {p.Loaded}장";
            WebFinish.Visibility = ShowIf(p.Loaded > 0);
        });
        WebAlbum? album = null;
        try
        {
            using var reader = CreateWebReader!();
            album = await Task.Run(() => reader.LoadAsync(link, progress, stop.Token, finish.Token), stop.Token);
            if (_webStop != stop || !Unchanged()) return;
            var files = album.Pictures;
            string folder = album.Folder;
            bool partial = album.Limited;
            var downloaded = album;
            _webAlbums.Add(album);
            album = null;
            committed = true;
            if (target != null) await target.OpenAlbum(files);
            else
            {
                ChangeRoots([folder], false);
                SetFiles(new FolderCatalog(files, [new(folder, folder, 0, files.Length)], []), files[0]);
                await SelectFile(files[0], 0);
            }
            if (stop.IsCancellationRequested) return;
            WebMessage(partial ? $"가져온 사진 {files.Length}장 먼저 보기" : $"웹 사진 {files.Length}장",
                "← → 로 이동 · 원본 보관은 Ctrl+Shift+S", downloaded);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_webStop == stop && Unchanged())
            {
                string detail = ex switch
                {
                    HttpRequestException { StatusCode: { } status } => $"서버가 요청을 처리하지 못했습니다. HTTP {(int)status}",
                    InvalidDataException or TimeoutException => ex.Message,
                    _ => "공개 페이지에 연결하지 못했습니다. 사진 주소 또는 네트워크 연결을 확인하세요."
                };
                WebMessage("웹 사진을 가져올 수 없습니다.", detail);
            }
        }
        finally
        {
            album?.Dispose();
            if (_webStop == stop)
            {
                _webStop = _webFinish = null;
                if (!_webTimer.IsEnabled) WebPopup.IsOpen = false;
            }
            if (!committed && sliding && Unchanged() && !FetchingWeb)
            {
                if (target != null) await target.Slideshow(true);
                else SetSlideshow(true);
            }
        }
    }

    private async void KeepWebClick(object sender, RoutedEventArgs e) => await SaveWebCopies(offer: _offeredWeb);

    internal async Task SaveWebCopies(string? parent = null, WebAlbum? offer = null)
    {
        if (_closing || _savingWeb != null || FetchingWeb) return;
        string? current = Workspace is SplitView split ? split.Active.Current : _path;
        var album = offer ?? _webAlbums.FirstOrDefault(a => string.Equals(Path.GetDirectoryName(current), a.Folder, StringComparison.OrdinalIgnoreCase));
        if (album == null || !_webAlbums.Contains(album))
        { WebMessage("웹 사진 보관", "링크를 붙여넣어 불러온 사진을 먼저 선택하세요."); return; }

        _savingWeb = album;
        StopWeb();
        try
        {
            if (parent == null)
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = $"웹 사진 {album.Count}장 · 새 폴더를 만들 위치" };
                if (dialog.ShowDialog(this) != true || _closing) return;
                parent = dialog.FolderName;
            }
            var plan = CopyPlan.Create(album.Pictures, CopyFormat.Original, 0, 100,
                $"웹 사진 {DateTime.Now:yyyyMMdd-HHmmss-fff}", "");
            var save = Task.Run(() => PhotoExporter.Run(plan, parent, new Progress<int>(), CancellationToken.None));
            _webJobs.Add(save);
            try
            {
                var result = await save;
                if (!FetchingWeb) WebMessage($"웹 사진 {result.Saved}장 보관 · 실패 {result.Failures.Count}장", result.Target);
            }
            finally { _webJobs.Remove(save); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        { if (!FetchingWeb) WebMessage("사진을 보관하지 못했습니다.", "저장 위치와 여유 공간을 확인하세요."); }
        finally
        {
            _savingWeb = null;
            ReleaseWebPhotos();
        }
    }

    private bool IsWebPhoto(string path) => _webAlbums.Any(a =>
        string.Equals(Path.GetDirectoryName(path), a.Folder, StringComparison.OrdinalIgnoreCase));

    internal void ReleaseWebPhotos()
    {
        if (_webAlbums.Count == 0) return;
        for (int i = _webAlbums.Count - 1; i >= 0; i--)
        {
            var album = _webAlbums[i];
            if (album == _savingWeb || _roots.Contains(album.Folder, StringComparer.OrdinalIgnoreCase) ||
                VisibleDeck?.UsesFolder(album.Folder) == true) continue;
            _webAlbums.RemoveAt(i);
            album.Dispose();
        }
    }

    private async Task CloseWebAsync()
    {
        if (_webJobs.Count != 0)
        {
            try { await Task.WhenAll(_webJobs.ToArray()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException) { }
        }
        foreach (var album in _webAlbums) album.Dispose();
        _webAlbums.Clear();
    }
}
