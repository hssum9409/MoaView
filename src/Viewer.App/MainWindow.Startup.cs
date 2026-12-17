using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private void ShowFirstPhoto(string path, StartupPhoto startup, string? warning)
    {
        Title = Path.GetFileName(path) + "  ·  모아뷰";
        Width = Math.Min(1120, SystemParameters.WorkArea.Width * 0.92);
        Height = Math.Min(740, SystemParameters.WorkArea.Height * 0.92);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        Background = BrushOf("Base");
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 47, GlassFrameThickness = new Thickness(0), ResizeBorderThickness = new Thickness(6), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        var picture = new Image { Stretch = Stretch.Uniform, UseLayoutRounding = true };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        Content = picture;
        Loaded += LoadShell;
        async void LoadShell(object sender, RoutedEventArgs args)
        {
            Loaded -= LoadShell;
            var preview = await startup.Preview();
            if (_closing) return;
            if (preview != null)
            {
                int footerHeight = _settings.CompactControls ? 0 : 59 + (preview.Info.Animated ? 50 : 0);
                picture.Margin = new Thickness(0, 51, 0, footerHeight + (_settings.Thumbnails ? 101 : 0));
                picture.Source = preview.Bitmap;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            if (_closing) return;
            var width = Width;
            var height = Height;
            Content = null;
            MountControls();
            Width = width;
            Height = height;
            if (preview != null) Welcome.Visibility = WelcomeKeys.Visibility = Visibility.Collapsed;
            UpdateLayout();
            await OpenInitial(path, warning);
        }
    }

    // The first path is available before WPF parses the resource dictionaries.
    // Decode concurrently, then require the same file stamp and request before
    // publishing the result through the normal navigation path.
    internal sealed class StartupPhoto : IDisposable
    {
        private const int Edge = 1536;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task<(FileStamp Stamp, Shown? Photo)> _pending;
        internal DecoderClient Reader { get; } = new();

        internal static StartupPhoto? Begin(string? input) =>
            input != null && MediaLibrary.Classify(input) == MediaKind.Picture &&
            MediaLibrary.LocalPath(input) is { } path && File.Exists(path) ? new StartupPhoto(path) : null;

        private StartupPhoto(string path)
        {
            var token = _stop.Token;
            _pending = Task.Run(async () =>
            {
                var stamp = FileStamp.Inspect(path);
                if ((await MediaProbe.ReadAsync(stamp, token)).Kind != MediaKind.Picture) return default;
                var photo = await ReadFrame(Reader, stamp, 0, Edge, token);
                return (stamp, (Shown?)photo);
            }, token);
        }

        internal async Task<Shown?> Take(FileStamp current, CancellationToken token)
        {
            using var registration = token.Register(_stop.Cancel);
            var (stamp, photo) = await _pending;
            token.ThrowIfCancellationRequested();
            if (photo == null || stamp != current) return null;
            // The normal viewport requests more detail when the displayed size exceeds the preview.
            return photo;
        }

        internal async Task<Shown?> Preview()
        {
            try
            {
                if (!_pending.IsCompleted && await Task.WhenAny(_pending, Task.Delay(350)) != _pending) return null;
                var (stamp, photo) = await _pending;
                return photo != null && FileStamp.Inspect(stamp.Path) == stamp ? photo : null;
            }
            catch (Exception) { return null; } // The normal selection path reports errors.
        }

        public void Dispose()
        {
            _stop.Cancel();
            _stop.Dispose();
        }
    }
}
