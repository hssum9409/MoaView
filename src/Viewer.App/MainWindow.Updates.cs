using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private static readonly Version CurrentVersion = typeof(MainWindow).Assembly.GetName().Version!;
    private ReleaseUpdates.Release? _available;
    private CancellationTokenSource? _updateOperation;
    private Task? _updateTask;

    private void SetupUpdates()
    {
        OpenData.ToolTip = ViewerSettings.DataPath;
        UpdateOptions.Visibility = ShowIf(PlaybackComponents.PublicBuild);
        AutoUpdateCheck.Visibility = ShowIf(AppStorage.Installed);
        AutoUpdateCheck.IsChecked = ReleaseUpdates.AutomaticCheck;
        string edition = AppStorage.Installed ? "설치판" : "포터블";
        UpdateStatus.Text = $"현재 {CurrentVersion.ToString(3)} · {edition}\nGitHub에서 정식 버전을 확인합니다.";
    }

    private void ToggleAutomaticUpdates(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (!_ready || _closing || !AppStorage.Installed) return;
        try { ReleaseUpdates.SetAutomaticCheck(AutoUpdateCheck.IsChecked == true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AutoUpdateCheck.IsChecked = ReleaseUpdates.AutomaticCheck;
            Notify("업데이트 확인 설정을 저장하지 못했습니다.");
        }
    }

    private void OpenDataClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try
        {
            AppStorage.RequireDirectory(ViewerSettings.DataPath);
            Process.Start(new ProcessStartInfo(ViewerSettings.DataPath) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            Notify("데이터 폴더를 열지 못했습니다.");
        }
    }

    private void ViewReleaseClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo(_available?.Page ?? ReleaseUpdates.Releases) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            Notify("릴리스 페이지를 열지 못했습니다.");
        }
    }

    private void CheckUpdateClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_closing || _updateOperation != null) return;
        _updateTask = CheckForUpdateAsync(automatic: false);
    }

    private async Task CheckForUpdateAsync(bool automatic)
    {
        using var cancel = _updateOperation = new CancellationTokenSource();
        CheckUpdate.IsEnabled = false;
        try
        {
            if (automatic && !ReleaseUpdates.DailyCheckDue()) return;
            _available = null;
            InstallUpdate.Visibility = Visibility.Collapsed;
            UpdateStatus.Text = "새 버전을 확인하는 중…";
            using var client = new ReleaseUpdates();
            _available = await client.CheckAsync(CurrentVersion, cancel.Token);
            if (_closing) return;
            if (_available == null)
            {
                UpdateStatus.Text = $"현재 {CurrentVersion.ToString(3)} · 최신 버전입니다.";
                return;
            }
            bool install = AppStorage.Installed && _available.CanInstall;
            UpdateStatus.Text = $"새 버전 {_available.Version} · 현재 {CurrentVersion.ToString(3)}\n" +
                (install ? "설정과 보관함은 유지됩니다." : "릴리스 페이지에서 파일을 선택하세요.");
            InstallUpdate.Content = $"업데이트 설치…  ·  {_available.Size / 1_000_000.0:0} MB";
            InstallUpdate.Visibility = ShowIf(install);
            if (automatic) Notify($"모아뷰 {_available.Version}이 나왔습니다. F2에서 확인하세요.");
        }
        catch (InvalidDataException ex) { UpdateStatus.Text = ex.Message; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            UpdateStatus.Text = "업데이트를 확인하지 못했습니다. 잠시 후 다시 시도하세요.";
        }
        finally
        {
            CheckUpdate.IsEnabled = true;
            _updateOperation = null;
        }
    }

    private void InstallUpdateClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_closing || !AppStorage.Installed || Application.Current is not Bootstrap app ||
            _available is not { CanInstall: true } release) return;
        if (_updateOperation != null) { _updateOperation.Cancel(); return; }
        if (_componentDownload != null || _setupMedia != null) { Notify("미디어 확장 설치가 끝난 뒤 다시 시도하세요."); return; }
        if (MessageBox.Show(this, $"GitHub에서 모아뷰 {release.Version} 설치 파일을 내려받을까요?\n\n" +
            "SHA-256을 확인한 뒤 이 창을 닫고 설치 마법사를 엽니다. 다른 모아뷰 창도 종료해 주세요.\n" +
            "코드 서명이 없어 Windows에서 게시자 확인 경고가 표시될 수 있습니다.",
            "모아뷰 업데이트", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _updateTask = InstallUpdateAsync(app, release);
    }

    private async Task InstallUpdateAsync(Bootstrap app, ReleaseUpdates.Release release)
    {
        using var cancel = _updateOperation = new CancellationTokenSource();
        CheckUpdate.IsEnabled = ChangePlayback.IsEnabled = false;
        object label = InstallUpdate.Content;
        InstallUpdate.Content = "다운로드 취소";
        UpdateStatus.Text = "체크섬을 확인하는 중…";
        bool ready = false;
        try
        {
            using var client = new ReleaseUpdates();
            var progress = new Progress<int>(value =>
            {
                if (_closing || _updateOperation != cancel) return;
                UpdateStatus.Text = value < 100 ? $"설치 파일을 내려받는 중 · {value}%" : "설치 파일 확인 중…";
            });
            string cache = Path.Combine(Path.GetTempPath(), "MoaView");
            string file = await client.DownloadAsync(release, cache, progress, cancel.Token);
            var guard = await Task.Run(() => release.OpenVerified(file), cancel.Token);
            if (_closing || cancel.IsCancellationRequested)
            {
                guard.Dispose();
                cancel.Token.ThrowIfCancellationRequested();
                return;
            }
            // Keep the verified file locked until the shell starts it on application exit.
            app.PendingSetup = guard;
            ready = true;
        }
        catch (InvalidDataException ex) { UpdateStatus.Text = ex.Message; }
        catch (OperationCanceledException)
        {
            UpdateStatus.Text = cancel.IsCancellationRequested ? "다운로드를 취소했습니다." : "다운로드 시간이 초과됐습니다.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or
            CryptographicException or Win32Exception or InvalidOperationException or NotSupportedException)
        {
            UpdateStatus.Text = "설치를 시작하지 못했습니다. 릴리스 페이지에서 직접 받을 수 있습니다.";
        }
        finally
        {
            InstallUpdate.Content = label;
            CheckUpdate.IsEnabled = ChangePlayback.IsEnabled = true;
            _updateOperation = null;
        }
        if (ready && !_closing) Close();
    }
}
