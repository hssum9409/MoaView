using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Viewer.Core;

namespace Viewer.App;

internal partial class PresenterWindow : Window
{
    private readonly MainWindow _owner;
    private readonly DecoderClient _reader = new();
    private CancellationTokenSource _preview = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private string? _path;
    private bool _first = true;

    internal PresenterWindow(MainWindow owner)
    {
        _owner = owner;
        InitializeComponent();
        ControllerFocus.Attach(this, this);
        _clock.Tick += (_, _) => owner.UpdatePresentation();
        Loaded += (_, _) => { owner.UpdatePresentation(); _clock.Start(); };
        Closed += (_, _) =>
        {
            _clock.Stop();
            _preview.Cancel();
            _preview.Dispose();
            _reader.Dispose();
            owner.EndPresentation(this);
        };
    }

    internal async void PreviewNext(string? path)
    {
        if (!_first && path == _path) return;
        _first = false;
        _path = path;
        _preview.Cancel();
        _preview.Dispose();
        _preview = new();
        var token = _preview.Token;
        Upcoming.Source = null;
        NextName.Text = Path.GetFileName(path) ?? "목록 끝";
        NextVideo.Text = "";
        if (path == null) return;
        if (MediaLibrary.Classify(path) == MediaKind.Audio) { NextVideo.Text = "♫  음악"; return; }
        if (MediaLibrary.Classify(path) == MediaKind.Video) { NextVideo.Text = "▶  동영상"; return; }
        try
        {
            var frame = await MainWindow.ReadFrame(_reader, FileStamp.Inspect(path), 0, 640, token, false);
            if (!token.IsCancellationRequested) Upcoming.Source = frame.Bitmap;
        }
        catch (Exception) { if (!token.IsCancellationRequested) NextVideo.Text = "미리보기 없음"; }
    }

    private async void OnClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string command }) return;
        e.Handled = true;
        await _owner.Execute(command);
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        string? action = e.Key switch
        {
            Key.Left => "Previous",
            Key.Right => "Next",
            Key.Space => "Play",
            Key.OemComma => "StepBack",
            Key.OemPeriod => "Step",
            Key.L => "Repeat",
            Key.M => "Mute",
            Key.Escape or Key.F11 => "Escape",
            Key.F5 => "Slide",
            _ => null
        };
        if (action == null) return;
        e.Handled = true;
        if (!e.IsRepeat || action is "Previous" or "Next" or "Step" or "StepBack") await _owner.Execute(action);
    }
}
