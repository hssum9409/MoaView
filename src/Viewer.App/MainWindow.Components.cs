using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private CancellationTokenSource? _componentDownload;
    private Task? _componentTask;
    private static string NoticeFile => Path.Combine(AppContext.BaseDirectory, "licenses", "COMPONENTS.txt");

    private async void SetupComponents()
    {
        VersionText.Text = "MoaView  ·  " + typeof(MainWindow).Assembly.GetName().Version?.ToString(3) +
            "  ·  x64\nLibRaw · LibVLCSharp · libheif\n" +
            (PlaybackComponents.PublicBuild ? "FFmpeg · 선택 설치 · LGPL 3" : "FFmpeg 8.1.4 · LGPL 2.1+");
        ComponentNotices.Visibility = ShowIf(File.Exists(NoticeFile));
        PlaybackOptions.Visibility = ShowIf(PlaybackComponents.PublicBuild);
        if (!PlaybackComponents.PublicBuild) return;
        // Resolve the installed state once for this process. An install does not
        // switch currently playing movies, music, or in-flight decoder requests.
        UseGpu.IsEnabled = ChangePlayback.IsEnabled = false;
        PlaybackStatus.Text = "미디어 구성 요소 확인 중…";
        bool windows = await Task.Run(() => PlaybackComponents.Windows);
        if (_closing) return;
        ChangePlayback.IsEnabled = _setupMedia == null && !_downloading && _prepared == null;
        UseGpu.IsEnabled = !windows;
        UseGpu.ToolTip = "확장 재생 엔진에서 적용됩니다. 기본 재생은 Windows가 가속을 관리합니다.";
        RefreshComponents();
        if (_setupMedia == null) return;
        _setupTimer.Tick += PollSetupMedia;
        _setupTimer.Start();
        PollSetupMedia(this, EventArgs.Empty);
    }

    // A photo can appear before the rest of the WPF controls are mounted.
    // Hold the progress mapping even if the worker exits during that preview.
    private SetupMedia? _setupMedia = SetupMedia.Observe();
    private readonly DispatcherTimer _setupTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(9) };

    private void PollSetupMedia(object? sender, EventArgs e)
    {
        if (_closing || _setupMedia == null) return;
        int percent = _setupMedia.Percent;
        if (percent is >= 0 and < 100)
        {
            ChangePlayback.Content = "설치 진행 중";
            PlaybackStatus.Text = $"백그라운드에서 미디어 확장을 설치하고 있습니다.  {percent}%";
            PlaybackProgress.Visibility = Visibility.Visible;
            PlaybackProgress.Value = percent;
            return;
        }
        StopSetupMediaObserver();
        PlaybackProgress.Visibility = Visibility.Collapsed;
        // Checking for updates may overlap this transfer. Installing an
        // update is mutually exclusive with it and cannot be in progress.
        ChangePlayback.IsEnabled = true;
        bool success = percent == 100 && PlaybackComponents.Enabled;
        SetupNoticeTitle.Text = success ? "미디어 확장 설치 완료" : "미디어 확장 설치 실패";
        SetupNoticeDetail.Text = success
            ? PlaybackComponents.Windows ? "모아뷰를 다시 열면 확장 기능을 사용할 수 있습니다." : "미디어 확장 기능을 사용할 수 있습니다."
            : "기존 재생 설정을 유지합니다. F2에서 다시 시도해 주세요.";
        RefreshComponents(SetupNoticeTitle.Text + "\n" + SetupNoticeDetail.Text);
        SetupNotice.Visibility = Visibility.Visible;
        if (HasPlayback) Notify(SetupNoticeTitle.Text);
        _noticeTimer.Tick += HideSetupNotice;
        Activated += StartNoticeTimer;
        if (IsActive) StartNoticeTimer(this, EventArgs.Empty);
    }

    private void StartNoticeTimer(object? sender, EventArgs e)
    {
        Activated -= StartNoticeTimer;
        _noticeTimer.Start();
    }

    private void DismissSetupNotice(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        HideSetupNotice(this, EventArgs.Empty);
    }

    private void HideSetupNotice(object? sender, EventArgs e)
    {
        Activated -= StartNoticeTimer;
        _noticeTimer.Stop();
        _noticeTimer.Tick -= HideSetupNotice;
        // A user can also close the startup preview before InitializeComponent.
        if (SetupNotice != null) SetupNotice.Visibility = Visibility.Collapsed;
    }

    private void StopSetupMediaObserver()
    {
        _setupTimer.Stop();
        _setupTimer.Tick -= PollSetupMedia;
        _setupMedia?.Dispose();
        _setupMedia = null;
        HideSetupNotice(this, EventArgs.Empty);
    }

    private void RefreshComponents(string? message = null)
    {
        bool installed = PlaybackComponents.Installed, enabled = PlaybackComponents.Enabled;
        ChangePlayback.Content = enabled ? "Windows 기본 재생으로 변경" :
            installed ? "확장 기능 사용" : "확장 기능 설치…";
        PlaybackStatus.Text = message ?? (enabled
            ? PlaybackComponents.Windows ? "구성 파일을 확인하지 못해 Windows 기본 재생을 사용합니다." :
                "확장 기능 사용 중 · LibVLC, FFmpeg\n외부 자막과 HEIC 확장 디코딩을 지원합니다."
            : installed ? "Windows 기본 재생 중입니다. 설치해 둔 확장 기능을 다시 사용할 수 있습니다." :
                "Windows 기본 재생 중입니다. 확장 기능을 설치하면 추가 영상 형식, 외부 자막, HEIC와 정밀 프레임 이동을 지원합니다.");
    }

    private async void ChangePlaybackClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_closing || _setupMedia != null || _downloading || _prepared != null) return;
        if (_componentDownload != null)
        {
            _componentDownload.Cancel();
            return;
        }
        if (!PlaybackComponents.Installed && MessageBox.Show(this,
            "영상·음악 재생과 외부 자막, HEIC 사진 및 프레임 이동에 필요한 라이브러리를 내려받습니다.\n\n" +
            "• VideoLAN LibVLC 3.0.24 — NuGet.org\n" +
            "• FFmpeg 8.1 공유 라이브러리 — GitHub의 FFmpeg-Builds (LGPL 3)\n\n" +
            "약 227 MB를 다운로드합니다. 공급자의 라이선스가 적용되며, 사진·영상은 전송하지 않습니다. " +
            "검증한 파일은 모아뷰 데이터 폴더에 저장됩니다. 설치 후 앱을 다시 열어 주세요.\n\n계속하시겠습니까?",
            "미디어 확장 기능 설치", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        if (_closing || _downloading || _prepared != null) return;
        _componentTask = ChangeComponentsAsync();
        await _componentTask;
    }

    private async Task ChangeComponentsAsync()
    {
        using var cancel = _componentDownload = new CancellationTokenSource();
        try
        {
            if (PlaybackComponents.Enabled)
            {
                PlaybackComponents.UseWindows();
                RefreshComponents("다음 실행부터 Windows 기본 재생을 사용합니다. 설치한 파일은 유지됩니다.");
                return;
            }
            ChangePlayback.Content = "취소";
            PlaybackStatus.Text = "미디어 구성 요소 확인 중…";
            PlaybackProgress.Value = 0;
            PlaybackProgress.Visibility = Visibility.Visible;
            var progress = new Progress<int>(value =>
            {
                if (_closing || _componentDownload != cancel) return;
                PlaybackProgress.Value = value;
                PlaybackStatus.Text = value < 99 ? $"확장 기능을 내려받는 중 · {value}%" : "설치 파일의 무결성 확인 중…";
            });
            await PlaybackComponents.InstallAsync(progress, cancel.Token);
            RefreshComponents("검증과 설치가 끝났습니다. 앱을 닫았다가 다시 열면 적용됩니다.");
        }
        catch (OperationCanceledException)
        {
            RefreshComponents(cancel.IsCancellationRequested ? "설치를 취소했습니다." : "다운로드 시간이 초과됐습니다. 다시 시도해 주세요.");
        }
        catch (InvalidDataException ex) { RefreshComponents(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or System.Security.Cryptography.CryptographicException)
        {
            RefreshComponents("설치하지 못했습니다. 인터넷 연결과 앱 폴더 쓰기 권한, 여유 공간을 확인해 주세요.");
        }
        finally
        {
            PlaybackProgress.Visibility = Visibility.Collapsed;
            _componentDownload = null;
        }
    }

    private void OpenNotices(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo(NoticeFile) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            Notify("앱의 licenses 폴더에서 COMPONENTS.txt를 열어 주세요.");
        }
    }
}
