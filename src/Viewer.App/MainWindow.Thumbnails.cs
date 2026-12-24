using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.Core;
using Image = System.Windows.Controls.Image;

namespace Viewer.App;

public partial class MainWindow
{
    private readonly DecoderClient _thumbReader = new();
    private readonly ImageCache<FileStamp, BitmapSource> _small = new(32L * 1024 * 1024);
    private readonly ThumbnailStore _disk = new();
    private bool _syncThumb;

    private void UpdateStrip()
    {
        bool show = _settings.Thumbnails && _files.Length > 0 && !_full && Workspace == null;
        ThumbButton.Foreground = BrushOf(show ? "Accent" : "Light");
        ThumbPanel.Visibility = ShowIf(show);
        if (!show) return;
        _syncThumb = true;
        ThumbList.SelectedIndex = _index;
        if (_index >= 0) ThumbList.ScrollIntoView(_files[_index]);
        _syncThumb = false;
    }

    private async void OnThumbSelection(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncThumb || _closing) return;
        if (ThumbList.SelectedItems.Count == 1 && !ReadModifiers().HasFlag(ModifierKeys.Control))
            await GoTo(ThumbList.SelectedIndex);
    }

    private void OnThumbWheel(object sender, MouseWheelEventArgs e)
    {
        if (VisualTreeHelper.GetChildrenCount(ThumbList) == 0) return;
        if (FindScroll(ThumbList) is { } scroll)
        {
            if (e.Delta > 0) scroll.LineLeft(); else scroll.LineRight();
            e.Handled = true;
        }
        static ScrollViewer? FindScroll(DependencyObject o)
        {
            if (o is ScrollViewer scroll) return scroll;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                if (FindScroll(VisualTreeHelper.GetChild(o, i)) is { } s) return s;
            return null;
        }
    }

    private void OnThumbReady(object sender, RoutedEventArgs e) => LoadThumb((Image)sender);
    private void OnThumbChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Image { IsLoaded: true } image) LoadThumb(image);
    }
    private void OnThumbGone(object sender, RoutedEventArgs e) => CancelThumb((Image)sender);
    private static void CancelThumb(Image image)
    {
        if (image.Tag is CancellationTokenSource cts) { cts.Cancel(); cts.Dispose(); }
        image.Tag = null;
        image.Source = null;
    }

    private async void LoadThumb(Image image)
    {
        CancelThumb(image);
        if (_closing || image.DataContext is not string path) return;
        var caption = (TextBlock)((Grid)image.Parent).Children[0];
        caption.Visibility = Visibility.Visible;
        var kind = MediaLibrary.Classify(path);
        caption.Text = kind switch
        {
            MediaKind.Video => "▶  " + Path.GetExtension(path).Trim('.').ToUpperInvariant(),
            MediaKind.Audio => "♫  " + Path.GetFileNameWithoutExtension(path),
            _ => Path.GetFileName(path)
        };
        if (kind is MediaKind.Video or MediaKind.Audio) return;
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(_folderCts.Token);
        var token = cancel.Token;
        image.Tag = cancel;
        try
        {
            var key = FileStamp.Inspect(path);
            var bitmap = _small.Get(key);
            if (bitmap == null)
            {
                var version = _disk.Generation;
                bool disk = _settings.DiskCache && !IsWebPhoto(path);
                var frame = disk ? await Task.Run(() => _disk.Load(key, version), token) : null;
                if (frame == null)
                {
                    frame = await _thumbReader.ReadAsync(key, 0, 192, token);
                    if (disk && _settings.DiskCache)
                        await Task.Run(() => _disk.Save(key, frame, version), token);
                }
                token.ThrowIfCancellationRequested();
                bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Pixels, 4 * frame.Width);
                bitmap.Freeze();
                _small.Put(key, bitmap, frame.Pixels.Length);
            }
            if (image.Tag == cancel && !token.IsCancellationRequested)
            {
                caption.Visibility = Visibility.Hidden;
                image.Source = bitmap;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (image.Tag == cancel) caption.Text = "미리보기 없음"; }
    }

    private async Task ClearCache()
    {
        _small.Clear();
        _cache.Clear();
        await Task.Run(_disk.Clear);
        Notify("썸네일 캐시를 비웠습니다.");
    }
}
