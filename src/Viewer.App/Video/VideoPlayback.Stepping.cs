using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using Viewer.Core;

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
    internal long DisplayTime => _frameUs / 1000 ?? Math.Max(0, Session?.Time ?? 0);

    public async Task SaveFrameAsync(string path)
    {
        if (Session is not { } session || _videoPath == null) return;
        if (session.Native != null) { await VideoSnapshot.SaveAsync(session.Native, path, DisplayedFrame); return; }
        var frame = DisplayedFrame;
        if (frame == null)
        {
            var result = await VideoFrameReader.ReadAsync(_videoPath, DisplayTime * 1000, 0, null, FrameTimeout, CancellationToken.None);
            if (Session != session) return;
            frame = AsBitmap(result, VideoOrientation.TopLeft);
        }
        await VideoSnapshot.SaveAsync(null, path, frame);
    }

    private static BitmapSource AsBitmap(VideoFrame result, VideoOrientation orientation)
    {
        var bitmap = BitmapSource.Create(result.Width, result.Height, 96 / result.Aspect, 96,
            PixelFormats.Bgra32, null, result.Pixels, result.Width * 4);
        return VideoSnapshot.Orient(bitmap, orientation);
    }

    public void Seek(long milliseconds)
    {
        if (Session is not { } player) return;
        ClearFrame();
        var target = Math.Clamp(milliseconds, 0, Math.Max(0, player.Length - 1));
        _seekHint = player.IsPlaying ? null : target;
        player.Time = target;
    }

    public void Resume()
    {
        if (Session is not { } player) return;
        if (_frameUs.HasValue) Seek(DisplayTime);
        else ClearFrame();
        _seekHint = null;
        player.SetPause(false);
    }

    public Task StepAsync(int delta)
    {
        if (_videoPath == null || Session is not { } player) return Task.CompletedTask;
        _pending = Math.Clamp(_pending + delta, -4096, 4096);
        if (_steps != null) return _stepping;
        if (player.IsPlaying) _seekHint = null;
        if (!HasEnded) player.SetPause(true);
        _steps = new CancellationTokenSource();
        return _stepping = AdvanceAsync(player, _videoPath, _steps);
    }

    // At most one reader per pane. Key repeat accumulates distance even if a
    // long group of pictures is being decoded. A seek or file switch cancels it.
    private async Task AdvanceAsync(PlaybackSession player, string path, CancellationTokenSource owner)
    {
        var token = owner.Token;
        try
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < 60 && !HasEnded && (!player.Paused || player.VoutCount == 0); i++)
                await Task.Delay(20, token);
            if (!HasEnded && (!player.Paused || player.VoutCount == 0))
                throw new InvalidDataException("동영상이 준비되면 다시 시도해 주세요.");
            var orientation = player.Native == null ? VideoOrientation.TopLeft : VideoSnapshot.Orientation(player.Native);
            while (_pending != 0)
            {
                var sample = _frameUs == null && !HasEnded && player.Native != null
                    ? await VideoSnapshot.SampleAsync(player.Native, token) : null;
                token.ThrowIfCancellationRequested();
                var anchor = _frameUs ?? (HasEnded ? Math.Max(0, player.Length - 1) : _seekHint ?? DisplayTime) * 1000;
                int delta = _pending;
                _pending = 0;
                if (delta == 0) break;
                var result = await VideoFrameReader.ReadAsync(path, anchor, delta, sample, FrameTimeout, token);
                token.ThrowIfCancellationRequested();
                var frame = await Task.Run(() => AsBitmap(result, orientation), token);
                token.ThrowIfCancellationRequested();
                if (_frameImage == null)
                {
                    _frameImage = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
                    RenderOptions.SetBitmapScalingMode(_frameImage, BitmapScalingMode.HighQuality);
                    getSurface().Children.Add(_frameImage);
                    if (_view != null) _view.Visibility = Visibility.Hidden;
                    else player.ShowWindowsImage(false);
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
        else Session?.ShowWindowsImage(true);
    }
}
