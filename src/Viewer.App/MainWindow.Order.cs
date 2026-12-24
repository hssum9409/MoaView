using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private int[] _pictures = [], _allMedia = [];
    private ShuffleOrder? _photoOrder, _slideOrder;
    private bool ShuffleEnabled => _slides ? _settings.ShuffleSlides : !_audioCatalog && _settings.ShufflePhotos;

    private void ResetOrder(string[] files)
    {
        _pictures = Enumerable.Range(0, files.Length)
            .Where(i => MediaLibrary.Classify(files[i]) == MediaKind.Picture).ToArray();
        _allMedia = [];
        _photoOrder = _slideOrder = null;
        if (_slides && SlideCount < 2) SetSlideshow(false);
    }

    private int SlideCount => _settings.PicturesOnly ? _pictures.Length : _files.Length;

    private ShuffleOrder CurrentOrder(bool slideshow)
    {
        ref var order = ref (slideshow ? ref _slideOrder : ref _photoOrder);
        if (order == null || order.Current != _index)
        {
            bool all = slideshow && !_settings.PicturesOnly;
            if (all && _allMedia.Length != _files.Length) _allMedia = Enumerable.Range(0, _files.Length).ToArray();
            order = new ShuffleOrder(all ? _allMedia : _pictures, _index);
        }
        return order;
    }

    private int OrderedTarget(int delta)
    {
        bool only = _slides && _settings.PicturesOnly;
        int count = only ? _pictures.Length : _files.Length;
        if (count == 0) return -1;
        int position = only ? Array.BinarySearch(_pictures, _index) : _index;
        if (only && position < 0) position = ~position - (delta > 0 ? 1 : 0);
        int at = position + delta;
        if (_settings.LoopFolder) at = (at % count + count) % count;
        if (at < 0 || at >= count) return -1;
        return only ? _pictures[at] : at;
    }

    private bool CanMove(int delta)
    {
        if (_index < 0) return false;
        if (!ShuffleEnabled)
        {
            int target = OrderedTarget(delta);
            return target >= 0 && target != _index;
        }
        var order = CurrentOrder(_slides);
        return delta < 0 ? order.CanGoBack : order.CanAdvance(!_slides || _settings.LoopFolder);
    }

    private int NextTarget(int delta)
    {
        if (!ShuffleEnabled) return OrderedTarget(delta);
        var order = CurrentOrder(_slides);
        int result = -1;
        for (int i = 0; i < Math.Abs(delta); i++)
        {
            int step = order.Move(delta, !_slides || _settings.LoopFolder);
            if (step < 0) break;
            result = step;
        }
        return result;
    }

    private async Task ShowRandomPhoto()
    {
        if (_slides) SetSlideshow(false);
        int target = CurrentOrder(false).Move(1, true);
        if (target < 0) { Notify("목록에 다른 사진이 없습니다."); return; }
        await GoTo(target);
    }

    private void OnIntervalEdited(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _closing) return;
        if (int.TryParse(SlideSeconds.Text, out int seconds) && seconds is >= 1 and <= 120)
            ChangeInterval(seconds, false);
    }

    private void OnIntervalLeave(object sender, KeyboardFocusChangedEventArgs e) => CommitInterval();

    private void CommitInterval()
    {
        if (int.TryParse(SlideSeconds.Text, out int value)) ChangeInterval(value);
        else SlideSeconds.Text = _settings.Interval.ToString();
    }

    private void ChangeInterval(int value, bool updateText = true)
    {
        int seconds = Math.Clamp(value, 1, 120);
        bool changed = seconds != _settings.Interval;
        _settings.Interval = seconds;
        if (updateText) SlideSeconds.Text = seconds.ToString();
        if (!changed) return;
        QueueSave();
        ScheduleSlide();
    }
}
