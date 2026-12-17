using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Viewer.App;

public partial class MainWindow
{
    private readonly DispatcherTimer _monitorTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly SemaphoreSlim _profileSlot = new(1, 1);
    private HwndSource? _source;
    private nint _monitor;
    private long _monitorVersion, _profileVersion;
    private bool _profileApplied, _profileError, _hdrFailed;
    private HdrSurface? _hdrSurface;
    internal bool HdrPresented => _hdrSurface != null;
    internal DesktopDisplay? CurrentDisplay { get; private set; }

    private void WatchDisplay()
    {
        _monitorTimer.Tick += ReadDisplay;
        LocationChanged += (_, _) => QueueDisplay(false);
        Activated += (_, _) => QueueDisplay(true);
        if (PresentationSource.FromVisual(this) is HwndSource source) Attach(source);
        else SourceInitialized += (_, _) => Attach((HwndSource)PresentationSource.FromVisual(this));

        void Attach(HwndSource window)
        {
            _source = window;
            window.AddHook(DisplayMessage);
            QueueDisplay(true);
        }
    }

    private void StopWatchingDisplay()
    {
        ++_monitorVersion;
        _monitorTimer.Stop();
        _source?.RemoveHook(DisplayMessage);
        _source = null;
        ClearOutput();
    }

    private nint DisplayMessage(nint window, int message, nint wparam, nint lparam, ref bool handled)
    {
        if (message == 0x0024 && !_full) DesktopDisplay.SetMaximizedBounds(window, lparam);
        if (message == 0x007e && Presenter != null)
            Dispatcher.BeginInvoke(() => ValidatePresentation(Displays()));
        // WM_DISPLAYCHANGE, WM_SETTINGCHANGE, WM_DPICHANGED.
        if (message is 0x007e or 0x001a or 0x02e0) QueueDisplay(true);
        return 0;
    }

    private void QueueDisplay(bool force)
    {
        if (_source == null || _closing) return;
        var handle = DesktopDisplay.Nearest(_source.Handle);
        if (!force && handle == _monitor) return;
        _monitor = handle;
        ++_monitorVersion;
        _monitorTimer.Stop();
        _monitorTimer.Start();
    }

    private async void ReadDisplay(object? sender, EventArgs e)
    {
        _monitorTimer.Stop();
        long version = _monitorVersion;
        var handle = _monitor;
        var display = await Task.Run(() => DesktopDisplay.Query(handle));
        if (!_closing && version == _monitorVersion && display != CurrentDisplay) ApplyDisplay(display);
    }

    internal void ApplyDisplay(DesktopDisplay? display)
    {
        CurrentDisplay = display;
        MonitorStatus.Text = display?.Label ?? "화면 정보 없음 · sRGB";
        ClearOutput();
        if (Workspace != null) return;
        if (_image != null)
        {
            SetPhotoSource(_image);
            UpdateViewport();
        }
        UpdateInfo();
    }

    private void ClearOutput()
    {
        ++_profileVersion;
        _profileApplied = _profileError = _hdrFailed = false;
        _hdrSurface?.Dispose();
        _hdrSurface = null;
    }

    private void SetPhotoSource(Shown photo)
    {
        _image = photo;
        _profileApplied = _profileError = _hdrFailed = false;
        long version = ++_profileVersion;
        Picture.Source = photo.Bitmap;
        if (CurrentDisplay is { NeedsProfile: true } screen && _settings.MonitorIcc)
            _ = ConvertDisplayProfile(photo, screen.Profile, version);
    }

    private async Task ConvertDisplayProfile(Shown photo, string profile, long version)
    {
        await _profileSlot.WaitAsync();
        try
        {
            if (version != _profileVersion) return;
            var mapped = await Task.Run(() => DesktopDisplay.ToProfile(photo.Bitmap, profile));
            if (_closing || version != _profileVersion || !ReferenceEquals(_image, photo)) return;
            _profileApplied = mapped != null;
            _profileError = mapped == null;
            if (mapped != null) Picture.Source = mapped;
            if (!photo.Info.Animated) UpdateInfo();
        }
        finally { _profileSlot.Release(); }
    }

    private string OutputDescription()
    {
        if (_hdrSurface != null) return "HDR · scRGB 16비트 부동소수점";
        string mode = _image?.Info.Hdr == true ? "HDR → SDR 톤 매핑" : "SDR";
        string profile = CurrentDisplay switch
        {
            { AdvancedEnabled: true } or { HdrActive: true } => "Windows 고급 색상",
            _ when _profileError => "프로필 오류 · sRGB",
            { } screen when _profileApplied => Path.GetFileName(screen.Profile),
            _ => "sRGB"
        };
        return mode + " · " + profile + (_hdrFailed ? " (HDR 출력 실패)" : "");
    }

    private void DrawHdr(Shown photo, Matrix transform)
    {
        if (!_settings.AutoHdr || _hdrFailed || CurrentDisplay?.HdrActive != true ||
            photo.ScRgb == null || _source == null || _closing)
        {
            _hdrSurface?.Dispose();
            _hdrSurface = null;
            return;
        }
        var dpi = VisualTreeHelper.GetDpi(Stage);
        var origin = Stage.TranslatePoint(new Point(), this);
        int left = (int)Math.Round(origin.X * dpi.DpiScaleX), top = (int)Math.Round(origin.Y * dpi.DpiScaleY);
        var area = new DesktopBounds(left, top, left + (int)Math.Round(Stage.ActualWidth * dpi.DpiScaleX),
            top + (int)Math.Round(Stage.ActualHeight * dpi.DpiScaleY));
        if (area.Width <= 0 || area.Height <= 0) return;
        int w = photo.Bitmap.PixelWidth, h = photo.Bitmap.PixelHeight;
        // Map source pixels through preview scaling, the common pan/zoom/rotation matrix and the actual window DPI.
        transform.ScalePrepend((double)photo.Info.Width / w, (double)photo.Info.Height / h);
        transform.Scale(dpi.DpiScaleX, dpi.DpiScaleY);
        try
        {
            _hdrSurface ??= new HdrSurface(_source.Handle);
            _hdrSurface.Draw(photo.ScRgb, w, h, area, transform, _view.Scale >= 4);
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException or
            DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or NotSupportedException or OutOfMemoryException)
        {
            _hdrSurface?.Dispose();
            _hdrSurface = null;
            _hdrFailed = true;
            UpdateInfo();
        }
    }
}
