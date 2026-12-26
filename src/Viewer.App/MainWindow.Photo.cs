using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    internal sealed record Shown(PictureInfo Info, BitmapSource Bitmap, int Delay, byte[]? ScRgb = null)
    {
        public bool NeedsDetail(Viewport view) => !Info.Animated &&
            (Info.Raw == RawRendering.Embedded && view.Magnified ||
             Bitmap.PixelWidth < Info.Width && view.Scale * Info.Width > Bitmap.PixelWidth + 1);
        public string Statistics => $"{Info.Width} × {Info.Height}   ·   {Info.DisplayFormat}";
    }
    private readonly record struct PreviewKey(FileStamp Stamp, int Edge);
    private readonly ImageCache<PreviewKey, Shown> _cache = new(224L * 1024 * 1024);
    private Viewport _view = new();
    private Point? _drag;
    private Shown? _image;
    private bool _fullRequested;
    private int _frameIndex, _playedLoops;

    internal static Task<Shown> ReadFrame(DecoderClient client, FileStamp stamp, int index, int maxEdge, CancellationToken token,
        bool hdr = true, int archiveIndex = -1, bool pdf = false, int epubImage = -1) =>
        client.ReadMappedAsync(stamp, index, maxEdge, static (reply, view) =>
        {
            // WPF takes a synchronous copy from the mapped section. Avoid an
            // additional 183 MiB managed array for an 8000 × 6000 image.
            var address = view.SafeMemoryMappedViewHandle.DangerousGetHandle() + checked((int)view.PointerOffset);
            var bitmap = BitmapSource.Create(reply.Width, reply.Height, 96, 96, PixelFormats.Bgra32, null,
                address, PixelLimits.Length(reply.Width, reply.Height), reply.Width * 4);
            bitmap.Freeze();
            return new Shown(reply.Info!, bitmap, reply.Delay, reply.CopyScRgb(view));
        }, token, includeHdr: hdr, archiveIndex: archiveIndex, pdf: pdf, epubImage: epubImage);

    private int PreviewEdge()
    {
        var dpi = VisualTreeHelper.GetDpi(Stage).DpiScaleX;
        return Math.Clamp((int)Math.Ceiling(Math.Max(Stage.ActualWidth, Stage.ActualHeight) * dpi / 256) * 256, 768, 4096);
    }

    private void Remember(PreviewKey key, Shown image)
    {
        if (image.Info.Count == 1)
            _cache.Put(key, image, (long)image.Bitmap.PixelWidth * image.Bitmap.PixelHeight * 4 + (image.ScRgb?.Length ?? 0));
    }

    private async Task WarmNeighbours(long sequence, int edge, CancellationToken ct)
    {
        try
        {
            // Waiting for the key repeat to settle avoids speculative work on skipped items.
            await Task.Delay(110, ct);
            foreach (int i in new[] { _index + 1, _index - 1 })
            {
                if (!_selection.IsCurrent(sequence) || ct.IsCancellationRequested) return;
                if (i < 0 || i >= _files.Length || MediaLibrary.Classify(_files[i]) != MediaKind.Picture) continue;
                var stamp = FileStamp.Inspect(_files[i]);
                var key = new PreviewKey(stamp, edge);
                if (_cache.Get(key) != null) continue;
                var frame = await ReadFrame(_background, stamp, 0, edge, ct);
                if (_selection.IsCurrent(sequence)) Remember(key, frame);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException or ObjectDisposedException or ArgumentException)
        {
            // Speculative reads never replace the current file or its error state.
        }
    }

    private void Present(Shown image)
    {
        SetPhotoSource(image);
        Paper.Width = image.Info.Width;
        Paper.Height = image.Info.Height;
        Paper.Background = _settings.Checker ? BrushOf("Checker") : Brushes.Transparent;
        Paper.Visibility = Visibility.Visible;
        MovieArea.Visibility = ErrorView.Visibility = Visibility.Collapsed;
        bool pages = image.Info.Count > 1 && !image.Info.Animated;
        PhotoTools.Visibility = ShowIf(!pages);
        Pages.Visibility = ShowIf(pages);
        PageNumber.Text = $"{_frameIndex + 1} / {image.Info.Count}";
        Transport.Visibility = ShowIf(image.Info.Animated);
        AudioTools.Visibility = Visibility.Collapsed;
        ImageStats.Text = image.Statistics;
        UpdateChrome();
        UpdateViewport();
        UpdateInfo();
    }

    private void OnStageSize(object sender, SizeChangedEventArgs e)
    {
        if (!_ready) return;
        ImageStats.Visibility = ShowIf(ActualWidth > 830);
        UpdateViewport();
    }

    private void UpdateViewport()
    {
        if (Workspace != null || _image is not { } img || Stage.ActualWidth <= 0 || Stage.ActualHeight <= 0) return;
        int w = img.Info.Width, h = img.Info.Height;
        var dpi = VisualTreeHelper.GetDpi(Stage).DpiScaleX;
        _view.Resize(w, h, Stage.ActualWidth, Stage.ActualHeight, dpi);
        var transform = Matrix.Identity;
        transform.Translate(-w / 2.0, -h / 2.0);
        transform.Rotate(90 * _view.QuarterTurns);
        transform.Scale(_view.LogicalScale * _view.FlipX, _view.LogicalScale * _view.FlipY);
        transform.Translate(Stage.ActualWidth / 2 + _view.X, Stage.ActualHeight / 2 + _view.Y);
        if (Math.Abs(_view.Scale - 1) < 1e-6)
        {
            transform.OffsetX = Math.Round(transform.OffsetX * dpi) / dpi;
            transform.OffsetY = Math.Round(transform.OffsetY * dpi) / dpi;
        }
        Paper.RenderTransform = new MatrixTransform(transform);
        DrawHdr(img, transform);
        RenderOptions.SetBitmapScalingMode(Paper, _view.Scale >= 4 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        ZoomButton.Content = _view.Scale < 0.10 ? $"{_view.Scale * 100:0.0}%" : $"{_view.Scale * 100:0}%";
        Stage.Cursor = _view.CanPan ? Cursors.Hand : Cursors.Arrow;
        if (_path != null && !_fullRequested && img.NeedsDetail(_view))
        {
            _detailTimer.Stop();
            _detailTimer.Start();
        }
    }

    private async Task LoadDetail()
    {
        if (_image is not { } img || _path == null || _fullRequested || !img.NeedsDetail(_view)) return;
        long sequence = _request;
        _fullRequested = true;
        if (img.Info.Raw is RawRendering.Embedded or RawRendering.Developed or RawRendering.Reduced)
            ImageStats.Text = img.Info.Format + " · RAW 원본 현상 중…";
        try
        {
            var full = await ReadFrame(_reader, _stamp, _frameIndex, 0, _loading.Token);
            if (!ReferenceEquals(img, _image) || !_selection.IsCurrent(sequence) ||
                (img.Info.Count == 1 && full.Info.Raw == RawRendering.None && !_selection.Accepts(sequence, full.Bitmap.PixelWidth))) return;
            SetPhotoSource(full);
            Paper.Width = full.Info.Width;
            Paper.Height = full.Info.Height;
            ImageStats.Text = full.Statistics;
            UpdateViewport();
            UpdateInfo();
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (_selection.IsCurrent(sequence))
            {
                _fullRequested = false;
                ImageStats.Text = img.Statistics;
                Notify("원본을 불러오지 못해 미리보기를 유지합니다.");
            }
        }
    }

    private void Zoom(double factor, Point? cursor = null)
    {
        if (_image == null) return;
        _view.Zoom(factor, cursor?.X - Stage.ActualWidth / 2 ?? 0, cursor?.Y - Stage.ActualHeight / 2 ?? 0);
        UpdateViewport();
    }

    private async void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_settings.WheelNavigates ^ ReadModifiers().HasFlag(ModifierKeys.Control) || HasPlayback)
            await Navigate(e.Delta > 0 ? -1 : 1);
        else Zoom(Math.Pow(1.20, e.Delta / 120.0), e.GetPosition(Stage));
    }

    private void BeginPan(object sender, MouseButtonEventArgs e)
    {
        if (_image == null) return;
        if (e.ClickCount == 2)
        {
            _view.Fit(_view.Mode == SizingMode.Actual ? SizingMode.Fit : SizingMode.Actual);
            UpdateViewport();
        }
        else if (_view.CanPan)
        {
            _drag = e.GetPosition(Stage);
            Stage.CaptureMouse();
        }
    }
    private void ContinuePan(object sender, MouseEventArgs e)
    {
        if (_drag is not { } old || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(Stage);
        _view.Pan(pos.X - old.X, pos.Y - old.Y);
        _drag = pos;
        UpdateViewport();
    }
    private void EndPan(object sender, MouseButtonEventArgs e)
    {
        _drag = null;
        Stage.ReleaseMouseCapture();
    }

    private void CopyImage()
    {
        if (_image == null) return;
        BitmapSource pixels = _image.Bitmap;
        if (_view.QuarterTurns != 0) pixels = new TransformedBitmap(pixels, new RotateTransform(90 * _view.QuarterTurns));
        if (_view.FlipX != 1 || _view.FlipY != 1) pixels = new TransformedBitmap(pixels, new ScaleTransform(_view.FlipX, _view.FlipY));
        Clipboard.SetImage(pixels);
        Notify("화면에 표시된 이미지를 복사했습니다.");
    }
}
