using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    internal Version CurrentVersion { get; init; } = typeof(MainWindow).Assembly.GetName().Version!;
    internal Func<ReleaseUpdates>? UpdateClient { get; init; } =
        PlaybackComponents.PublicBuild && Application.Current is Bootstrap ? static () => new() : null;
    internal (ReleaseUpdates.VerifiedSetup Setup, bool Restart)? PendingUpdate { get; private set; }

    private readonly DispatcherTimer _updateTimer = new(DispatcherPriority.Background);
    private ReleaseUpdates.Release? _available;
    private ReleaseUpdates.VerifiedSetup? _prepared;
    private CancellationTokenSource? _updateOperation;
    private Task? _updateTask;
    private Version? _dismissed;
    private bool _downloading, _automaticOperation, _restartAfterUpdate;

    private void SetupUpdates()
    {
        OpenData.ToolTip = ViewerSettings.DataPath;
        UpdateOptions.Visibility = ShowIf(PlaybackComponents.PublicBuild);
        if (!PlaybackComponents.PublicBuild) return;
        LoadUpdateChoices();
        if (Application.Current is Bootstrap)
            _ = Task.Run(() => ReleaseUpdates.CleanCompleted(ReleaseUpdates.Cache, CurrentVersion));
        string edition = AppStorage.Installed ? "설치판" : "포터블";
        UpdateStatus.Text = $"현재 {CurrentVersion.ToString(3)} · {edition}\nGitHub에서 정식 버전을 확인합니다.";
        _updateTimer.Tick += (_, _) => StartUpdateChecks();
    }

    private void LoadUpdateChoices()
    {
        AutoUpdateCheck.IsChecked = AutoInstallUpdate.IsEnabled = ReleaseUpdates.AutomaticCheck;
        AutoInstallUpdate.IsChecked = ReleaseUpdates.InstallOnExit;
    }

    private void StartUpdateChecks()
    {
        _updateTimer.Stop();
        if (_closing || UpdateClient == null || !ReleaseUpdates.AutomaticCheck || _prepared != null) return;
        _updateTimer.Interval = TimeSpan.FromHours(6);
        _updateTimer.Start();
        if (_updateOperation == null) _updateTask = CheckForUpdateAsync(automatic: true);
    }

    private void ToggleAutomaticUpdates(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (!_ready || _closing) return;
        try
        {
            if (sender == AutoUpdateCheck) ReleaseUpdates.SetAutomaticCheck(AutoUpdateCheck.IsChecked == true);
            else ReleaseUpdates.SetInstallOnExit(AutoInstallUpdate.IsChecked == true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Notify("업데이트 설정을 저장하지 못했습니다.");
        }
        LoadUpdateChoices();
        if (!ReleaseUpdates.InstallOnExit)
        {
            if (_automaticOperation && (_downloading || !ReleaseUpdates.AutomaticCheck)) _updateOperation?.Cancel();
            if (_prepared != null)
            {
                _prepared.Dispose();
                _prepared = null;
                ShowOffer("자동 설치 예약을 취소했습니다.");
                if (ReleaseUpdates.AutomaticCheck) _updateTimer.Start();
            }
        }
        if (!ReleaseUpdates.AutomaticCheck)
        {
            _updateTimer.Stop();
            UpdateBanner.Visibility = Visibility.Collapsed;
        }
        else if (sender == AutoUpdateCheck) StartUpdateChecks();
        else if (ReleaseUpdates.InstallOnExit && _updateOperation == null && _available is { CanInstall: true })
            _updateTask = DownloadUpdateAsync(automatic: true);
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
        if (_closing || UpdateClient == null || _updateOperation != null || _prepared != null) return;
        _updateTask = CheckForUpdateAsync(automatic: false);
    }

    private async Task CheckForUpdateAsync(bool automatic)
    {
        using var cancel = _updateOperation = new CancellationTokenSource();
        _automaticOperation = automatic;
        CheckUpdate.IsEnabled = false;
        bool download = false;
        try
        {
            if (!automatic) UpdateStatus.Text = "새 버전을 확인하는 중…";
            using var client = UpdateClient!();
            ReleaseUpdates.Release? release;
            if (automatic)
            {
                var result = await client.CheckIfDueAsync(CurrentVersion, cancel.Token);
                if (!result.Checked) return;
                release = result.Available;
            }
            else release = await client.CheckAsync(CurrentVersion, cancel.Token);
            if (_closing || cancel.IsCancellationRequested) return;
            _available = release;
            if (release == null)
            {
                UpdateBanner.Visibility = InstallUpdate.Visibility = Visibility.Collapsed;
                UpdateStatus.Text = $"현재 {CurrentVersion.ToString(3)} · 최신 버전입니다.";
                return;
            }
            if (!automatic) _dismissed = null;
            ShowOffer();
            download = release.CanInstall && ReleaseUpdates.InstallOnExit && _dismissed != release.Version;
        }
        catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or IOException or
            OperationCanceledException or UnauthorizedAccessException)
        {
            if (!cancel.IsCancellationRequested)
            {
                UpdateStatus.Text = ex is InvalidDataException ? ex.Message : "업데이트를 확인하지 못했습니다. 잠시 후 다시 시도하세요.";
                if (automatic) _updateTimer.Interval = TimeSpan.FromMinutes(15);
            }
        }
        finally
        {
            CheckUpdate.IsEnabled = true;
            _updateOperation = null;
        }
        if (download) await DownloadUpdateAsync(automatic: true);
    }

    private void ShowOffer(string? message = null)
    {
        if (_available is not { } release || _closing) return;
        bool ready = _prepared != null;
        UpdateHeading.Text = ready ? $"모아뷰 {release.Version} 업데이트 준비 완료" : $"모아뷰 {release.Version} 업데이트가 있습니다";
        UpdateDetail.Text = message ?? (ready ? "마지막 창을 닫을 때 설치합니다. 지금 다시 시작해도 됩니다." :
            release.CanInstall ? $"{release.Size / 1_000_000.0:0} MB  ·  설정과 보관함을 유지하고 다시 시작합니다." :
            "릴리스 페이지에서 제공되는 파일을 확인하세요.");
        UpdateStatus.Text = $"현재 {CurrentVersion.ToString(3)}  →  {release.Version}\n{UpdateDetail.Text}";
        UpdateAction.Content = InstallUpdate.Content = _downloading ? "다운로드 취소" : ready ? "지금 다시 시작" :
            release.CanInstall ? "지금 업데이트" : "릴리스 보기 ↗";
        UpdateLater.Content = _downloading || ready ? "숨기기" : "나중에";
        UpdateAction.ToolTip = InstallUpdate.ToolTip = !_downloading && release.CanInstall
            ? "파일 검증 후 모아뷰를 닫고 설치합니다. Windows 게시자 확인 창이 나타날 수 있습니다." : null;
        InstallUpdate.Visibility = ShowIf(release.CanInstall);
        CheckUpdate.IsEnabled = !ready && !_downloading;
        ChangePlayback.IsEnabled = _setupMedia == null && !ready && !_downloading;
        UpdateBanner.Visibility = ShowIf(_dismissed != release.Version);
    }

    private void DismissUpdate(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _dismissed = _available?.Version;
        UpdateBanner.Visibility = Visibility.Collapsed;
    }

    private void InstallUpdateClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_closing || UpdateClient == null || _available == null) return;
        if (_downloading) { _updateOperation?.Cancel(); return; }
        if (_updateOperation != null) return;
        if (!_available.CanInstall) { ViewReleaseClick(sender, e); return; }
        _dismissed = null;
        if (_prepared != null) RestartToUpdate();
        else _updateTask = DownloadUpdateAsync(automatic: false);
    }

    private async Task DownloadUpdateAsync(bool automatic)
    {
        if (_componentDownload != null || _setupMedia != null)
        {
            ShowOffer("미디어 확장 설치가 끝난 뒤 다시 시도하세요.");
            return;
        }
        using var cancel = _updateOperation = new CancellationTokenSource();
        _automaticOperation = automatic;
        _downloading = true;
        ShowOffer("설치 파일의 체크섬을 확인하는 중…");
        string? message = null;
        try
        {
            using var client = UpdateClient!();
            var progress = new Progress<int>(value =>
            {
                if (_closing || _updateOperation != cancel) return;
                UpdateDetail.Text = UpdateStatus.Text = value < 100 ? $"설치 파일을 내려받는 중 · {value}%" : "설치 파일을 검증하는 중…";
            });
            var setup = await client.PrepareAsync(_available!, ReleaseUpdates.Cache, progress, cancel.Token);
            if (_closing || cancel.IsCancellationRequested || automatic && !ReleaseUpdates.InstallOnExit)
            {
                setup.Dispose();
                message = "다운로드를 취소했습니다.";
            }
            else
            {
                _prepared = setup;
                _updateTimer.Stop();
            }
        }
        catch (InvalidDataException ex) { message = ex.Message; }
        catch (OperationCanceledException)
        {
            message = cancel.IsCancellationRequested ? "다운로드를 취소했습니다." : "다운로드 시간이 초과됐습니다.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or
            CryptographicException or Win32Exception or InvalidOperationException or NotSupportedException)
        {
            message = "업데이트 파일을 준비하지 못했습니다. 릴리스 페이지에서 직접 받을 수 있습니다.";
        }
        finally
        {
            _downloading = false;
            _updateOperation = null;
        }
        if (_closing) return;
        if (!automatic && _prepared != null) RestartToUpdate();
        else ShowOffer(message);
    }

    private void RestartToUpdate()
    {
        if (AnotherViewerOpen())
        {
            ShowOffer("다른 모아뷰 창을 닫은 뒤 다시 시작을 눌러 주세요.");
            return;
        }
        _restartAfterUpdate = true;
        Close();
    }

    private static bool AnotherViewerOpen()
    {
        // The installer also respects the installed viewer's mutex while
        // updating a portable copy, even if the two paths differ.
        Process[] viewers;
        try
        {
            if (!AppStorage.Installed && Mutex.TryOpenExisting(AppStorage.RunningMutex, out var installed))
            {
                installed.Dispose();
                return true;
            }
            viewers = Process.GetProcessesByName("MoaView");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or
            WaitHandleCannotBeOpenedException) { return true; }
        bool found = false;
        foreach (var other in viewers)
        {
            using (other)
            {
                if (found || other.Id == Environment.ProcessId) continue;
                try
                {
                    found = string.Equals(other.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        return found;
    }

    private void StopUpdates()
    {
        _updateTimer.Stop();
        _updateOperation?.Cancel();
        if (_prepared == null) return;
        if ((_restartAfterUpdate || ReleaseUpdates.InstallOnExit) && !AnotherViewerOpen())
            PendingUpdate = (_prepared, _restartAfterUpdate);
        else _prepared.Dispose();
        _prepared = null;
    }
}
