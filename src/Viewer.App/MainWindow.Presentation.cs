using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private sealed record PresentationOrigin(DesktopDisplay Desk, DesktopDisplay Screen, DesktopBounds Bounds, WindowState State, bool Immersive);
    private PresentationOrigin? _origin;
    internal PresenterWindow? Presenter { get; private set; }
    internal Action<Window>? ConfigureAuxiliary { get; set; }
    private long _scheduledUntil;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out DesktopBounds bounds);

    private static DesktopDisplay[] Displays()
    {
        var all = new List<DesktopDisplay>();
        for (int i = 0; i < 32 && DesktopDisplay.Query(0, i) is { } screen; i++) all.Add(screen);
        return all.ToArray();
    }

    private static bool Place(Window window, DesktopBounds bounds)
    {
        var handle = new WindowInteropHelper(window).Handle;
        return SetWindowPos(handle, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x14);
    }

    private static DesktopBounds Centered(DesktopDisplay screen, int width, int height)
    {
        var area = screen.Work;
        width = Math.Min(area.Width, width);
        height = Math.Min(area.Height, height);
        int x = area.Left + (area.Width - width) / 2, y = area.Top + (area.Height - height) / 2;
        return new(x, y, x + width, y + height);
    }

    private void BeginPresentation()
    {
        if (_source == null || _index < 0 || _path == null) { Notify("먼저 사진이나 동영상이나 음악을 열어 주세요."); return; }
        var current = DesktopDisplay.Query(DesktopDisplay.Nearest(_source.Handle));
        var screen = Displays().FirstOrDefault(d => d.Device != current?.Device);
        if (current == null || screen == null)
        { Notify("확장 모드로 연결된 모니터가 두 대 이상 필요합니다."); return; }
        StopWeb();
        bool full = _full;
        if (full) SetFullscreen(false);
        var state = WindowState;
        WindowState = WindowState.Normal;
        if (!GetWindowRect(_source.Handle, out var original)) original = Centered(current, 1100, 710);
        _origin = new(current, screen, original, state, full);
        var desk = new PresenterWindow(this) { Owner = this, ShowActivated = ShowActivated };
        Presenter = desk;
        ConfigureAuxiliary?.Invoke(desk);
        desk.Status.Text = $"발표 화면   {screen.Device.Replace(@"\\.\DISPLAY", "")}   ·   {screen.Bounds.Width} × {screen.Bounds.Height}";
        Toast.Visibility = Visibility.Collapsed;
        _view.Fit(SizingMode.Fit);
        try
        {
            if (!Place(this, Centered(screen, 900, 630))) throw new InvalidOperationException();
            SetFullscreen(true);
            UpdateViewport();
            var bounds = Centered(current, 725 * current.Dpi / 96, 418 * current.Dpi / 96);
            desk.Left = bounds.Left * 96d / current.Dpi;
            desk.Top = bounds.Top * 96d / current.Dpi;
            desk.Show();
            Place(desk, bounds);
            if (ShowActivated) desk.Activate();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            EndPresentation();
            Notify("두 화면을 배치할 수 없습니다.");
        }
    }

    internal void UpdatePresentation()
    {
        if (Presenter is not { } desk || _closing) return;
        desk.NowName.Text = FileTitle.Text;
        desk.Current.Source = _image?.Bitmap;
        desk.NowVideo.Text = HasPlayback ? (IsAudio ? "♫  음악   " : "▶  동영상   ") + PositionText.Text : "";
        int next = ShuffleEnabled ? CurrentOrder(_slides).Peek(!_slides || _settings.LoopFolder) : OrderedTarget(1);
        desk.PreviewNext(next >= 0 && next < _files.Length ? _files[next] : null);
        desk.Position.Text = $"{Counter.Text}   ·   {(_slides ? "자동 넘김" : "수동 넘김")}{(ShuffleEnabled ? "   ·   무작위" : "")}";
        desk.Remaining.Text = _slideTimer.IsEnabled ? $"{Math.Max(0, _scheduledUntil - Environment.TickCount64) / 1000d:F1}초 남음" :
            _slides && HasPlayback && _settings.WaitForVideoEnd ? "재생이 끝나면 이동" : "";
        desk.Run.Content = _slides ? "슬라이드 중지" : "슬라이드 시작";
        desk.Seconds.Text = $"{_settings.Interval}초";
        desk.Play.IsEnabled = HasPlayback || _image?.Info.Animated == true;
        desk.Mute.IsEnabled = HasPlayback;
        desk.Mute.Content = HasPlayback && _isMuted ? "소리 켜기" : "음소거";
    }

    internal void ValidatePresentation(DesktopDisplay[] available)
    {
        if (_origin is not { } original || Presenter == null || _closing) return;
        if (available.All(d => d.Device != original.Screen.Device) || available.All(d => d.Device != original.Desk.Device))
        {
            EndPresentation(remaining: available.FirstOrDefault(d => d.Primary) ?? available.FirstOrDefault());
            Notify("화면 연결이 변경되어 발표를 종료했습니다.");
        }
    }

    internal void EndPresentation(PresenterWindow? closed = null, DesktopDisplay? remaining = null)
    {
        if (Presenter is not { } desk || _origin is not { } original) return;
        Presenter = null;
        _origin = null;
        if (desk != closed) desk.Close();
        if (_closing) return;
        if (_slides) SetSlideshow(false);
        if (remaining != null)
        {
            _videoPlayer.Session?.SetPause(true);
            if (_animationPlaying) PauseAnimation();
        }
        SetFullscreen(false);
        WindowState = WindowState.Normal;
        Place(this, remaining == null ? original.Bounds : Centered(remaining, original.Bounds.Width, original.Bounds.Height));
        WindowState = original.State;
        if (original.Immersive && remaining == null) SetFullscreen(true);
        UpdateChrome();
        UpdateViewport();
        QueueDisplay(true);
        if (ShowActivated) Activate();
    }
}
