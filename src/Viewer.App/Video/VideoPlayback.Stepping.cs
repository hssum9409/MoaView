using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using Viewer.Core;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Viewer.App;

internal sealed partial class VideoPlayback
{
    private string? _videoPath;
    private long? _frameUs, _seekHint;
    private Image? _frameImage;
    private CancellationTokenSource? _steps;
    private Task _stepping = Task.CompletedTask;
    private int _pending;
    internal TimeSpan FrameTimeout { get; set; } = TimeSpan.FromSeconds(12);
    internal bool IsStepping => _steps != null;
    internal BitmapSource? DisplayedFrame => _frameImage?.Source as BitmapSource;
    internal long DisplayTime => _frameUs / 1000 ?? Math.Max(0, Player?.Time ?? 0);

    public Task SaveFrameAsync(string path) => Player is { } player
        ? VideoSnapshot.SaveAsync(player, path, DisplayedFrame) : Task.CompletedTask;

    public void Seek(long milliseconds)
    {
        if (Player is not { } player) return;
        ClearFrame();
        var target = Math.Clamp(milliseconds, 0, Math.Max(0, player.Length - 1));
        _seekHint = player.IsPlaying ? null : target;
        player.Time = target;
    }

    public void Resume()
    {
        if (Player is not { } player) return;
        if (_frameUs.HasValue) Seek(DisplayTime);
        else ClearFrame();
        _seekHint = null;
        player.SetPause(false);
    }

    public Task StepAsync(int delta)
    {
        if (_videoPath == null || Player is not { } player || _view == null) return Task.CompletedTask;
        _pending = Math.Clamp(_pending + delta, -4096, 4096);
        if (_steps != null) return _stepping;
        if (player.IsPlaying) _seekHint = null;
        if (!HasEnded) player.SetPause(true);
        _steps = new CancellationTokenSource();
        return _stepping = AdvanceAsync(player, _videoPath, _steps);
    }

    // At most one reader per pane. Key repeat accumulates distance even if a
    // long group of pictures is being decoded. A seek or file switch cancels it.
    private async Task AdvanceAsync(MediaPlayer player, string path, CancellationTokenSource owner)
    {
        var token = owner.Token;
        try
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < 60 && !HasEnded && (player.State != VLCState.Paused || player.VoutCount == 0); i++)
                await Task.Delay(20, token);
            if (!HasEnded && (player.State != VLCState.Paused || player.VoutCount == 0))
                throw new InvalidDataException("동영상이 준비되면 다시 시도해 주세요.");
            var orientation = VideoSnapshot.Orientation(player);
            while (_pending != 0)
            {
                var sample = _frameUs == null && !HasEnded ? await VideoSnapshot.SampleAsync(player, token) : null;
                token.ThrowIfCancellationRequested();
                var anchor = _frameUs ?? (HasEnded ? Math.Max(0, player.Length - 1) : _seekHint ?? DisplayTime) * 1000;
                int delta = _pending;
                _pending = 0;
                if (delta == 0) break;
                var result = await VideoFrameReader.ReadAsync(path, anchor, delta, sample, FrameTimeout, token);
                token.ThrowIfCancellationRequested();
                var frame = await Task.Run(() =>
                {
                    var bitmap = BitmapSource.Create(result.Width, result.Height, 96 / result.Aspect, 96,
                        PixelFormats.Bgra32, null, result.Pixels, result.Width * 4);
                    return VideoSnapshot.Orient(bitmap, orientation);
                }, token);
                token.ThrowIfCancellationRequested();
                if (_frameImage == null)
                {
                    _frameImage = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
                    RenderOptions.SetBitmapScalingMode(_frameImage, BitmapScalingMode.HighQuality);
                    getSurface().Children.Add(_frameImage);
                    _view!.Visibility = Visibility.Hidden; // VideoView owns a child HWND above WPF content.
                }
                _frameImage.Source = frame;
                _frameUs = result.TimeUs;
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        finally
        {
            if (_steps == owner) { _steps = null; _pending = 0; }
            owner.Dispose();
        }
    }

    private void ClearFrame()
    {
        _steps?.Cancel();
        _steps = null;
        _pending = 0;
        _frameUs = _seekHint = null;
        if (_frameImage == null) return;
        getSurface().Children.Remove(_frameImage);
        _frameImage.Source = null;
        _frameImage = null;
        if (_view != null) _view.Visibility = Visibility.Visible;
    }
}
