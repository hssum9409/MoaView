using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Viewer.Core;

namespace Viewer.App;

internal partial class ExportView : UserControl, IWorkspace
{
    private readonly string[] _all, _selected;
    private bool _allPhotos, _ready, _closed;
    private string _parent = "";
    private CopyFormat _format;
    private CancellationTokenSource? _stop;
    private Task<CopyResult>? _pending;
    internal CopyPlan? Plan { get; private set; }
    internal CopyResult? Result { get; private set; }

    internal ExportView(string[] all, string[] selected)
    {
        _all = all;
        _selected = selected;
        _allPhotos = selected.Length == 0;
        InitializeComponent();
        NewFolder.Text = $"모아뷰 사본 {DateTime.Now:yyyyMMdd-HHmmss}";
        Selected.Content = $"선택 {_selected.Length:N0}장";
        Selected.IsEnabled = _selected.Length > 0;
        All.Content = $"목록 전체 {_all.Length:N0}장";
        _ready = true;
        Refresh();
    }

    private void Edited(object sender, TextChangedEventArgs e) => Refresh();
    internal void Destination(string parent) { _parent = parent; ParentPath.Text = parent; Refresh(); }
    private void Refresh()
    {
        if (!_ready || _closed || _pending != null) return;
        Brush Mark(bool on) => (Brush)FindResource(on ? "Accent" : "Light");
        All.Foreground = Mark(_allPhotos);
        Selected.Foreground = Mark(!_allPhotos);
        Jpeg.Foreground = Mark(_format == CopyFormat.Jpeg);
        Png.Foreground = Mark(_format == CopyFormat.Png);
        Original.Foreground = Mark(_format == CopyFormat.Original);
        ResizeOptions.Visibility = _format == CopyFormat.Original ? Visibility.Collapsed : Visibility.Visible;
        QualityBox.Visibility = _format == CopyFormat.Jpeg ? Visibility.Visible : Visibility.Collapsed;
        Policy.Text = _format == CopyFormat.Original
            ? "인코딩 없이 복사하므로 원본의 색상 프로필, 위치 정보, 애니메이션이 그대로 유지됩니다."
            : "화면 방향을 반영한 첫 프레임을 SDR로 저장합니다. EXIF·GPS·원본 ICC는 복사하지 않습니다. " +
                (_format == CopyFormat.Png ? "PNG는 투명도를 유지합니다." : "JPEG는 투명한 부분을 흰색으로 채웁니다.");
        ProgressBar.Visibility = Failures.Visibility = Visibility.Collapsed;
        Run.IsEnabled = false;
        Run.Content = "사본 만들기";
        Plan = null;
        Preview.ItemsSource = null;
        Summary.Text = "";
        try
        {
            if (!int.TryParse(Edge.Text, out int edge)) edge = -1;
            if (!int.TryParse(Quality.Text, out int quality)) quality = -1;
            Plan = CopyPlan.Create(_allPhotos ? _all : _selected, _format, _format == CopyFormat.Original ? 0 : edge,
                _format == CopyFormat.Jpeg ? quality : 92, NewFolder.Text.Trim(), Prefix.Text.Trim());
            Preview.ItemsSource = Plan.Items;
            int renamed = Plan.Items.Count(i => i.Renumbered);
            Summary.Text = $"{Plan.Items.Length:N0}장  ·  이름 중복 {renamed:N0}개 조정  ·  기존 파일 덮어쓰기 없음";
            if (_parent == "") { Status.Text = "사본을 담을 새 폴더의 상위 위치를 선택하세요."; return; }
            Status.Text = Plan.Destination(_parent);
            Run.IsEnabled = true;
        }
        catch (InvalidDataException ex) { Status.Text = ex.Message; }
    }

    private async void Action(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string command }) return;
        e.Handled = true;
        await Command(command);
    }
    public async Task Command(string action)
    {
        if (_closed) return;
        if (action == "Run")
        {
            if (_stop != null) _stop.Cancel();
            else if (Run.IsEnabled && Plan != null) await Export(Plan);
            return;
        }
        if (_pending != null) return;
        switch (action)
        {
            case "All": _allPhotos = true; break;
            case "Selected" when _selected.Length > 0: _allPhotos = false; break;
            case "Jpeg": _format = CopyFormat.Jpeg; break;
            case "Png": _format = CopyFormat.Png; break;
            case "Original": _format = CopyFormat.Original; break;
            case "Choose":
                var dialog = new OpenFolderDialog { Title = "새 폴더를 만들 위치 선택" };
                if (dialog.ShowDialog(Window.GetWindow(this)) == true) Destination(dialog.FolderName);
                return;
            default: return;
        }
        Refresh();
    }

    private async Task Export(CopyPlan plan)
    {
        using var stop = new CancellationTokenSource();
        _stop = stop;
        var token = stop.Token;
        Options.IsEnabled = false;
        ProgressBar.Maximum = plan.Items.Length;
        ProgressBar.Value = 0;
        ProgressBar.Visibility = Visibility.Visible;
        Failures.Visibility = Visibility.Collapsed;
        Status.Text = "사본 만드는 중…";
        Run.Content = "작업 중지";
        var progress = new Progress<int>(n =>
        {
            if (_stop != stop || _closed) return;
            ProgressBar.Value = n;
            Status.Text = $"처리 중  {n:N0} / {plan.Items.Length:N0}";
        });
        try
        {
            _pending = Task.Run(() => PhotoExporter.Run(plan, _parent, progress, token), token);
            Result = await _pending;
            if (_closed) return;
            var r = Result;
            Status.Text = $"{(r.Cancelled ? "중지" : "완료")}   ·   저장 {r.Saved:N0}장   ·   실패 {r.Failures.Count:N0}장\n{r.Target}";
            ProgressBar.Value = r.Saved + r.Failures.Count;
            Run.IsEnabled = false;
            if (r.Failures.Count > 0)
            {
                Failures.Visibility = Visibility.Visible;
                Failures.Text = string.Join(Environment.NewLine, r.Failures);
            }
        }
        catch (OperationCanceledException) { Status.Text = "작업을 취소했습니다."; }
        catch (Exception ex) { Status.Text = MainWindow.ErrorReason(ex); }
        finally
        {
            _stop = null;
            _pending = null;
            Run.Content = "사본 만들기";
            Options.IsEnabled = true;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _closed = true;
        _stop?.Cancel();
        if (_pending == null) return;
        try { await _pending; }
        catch (Exception) { /* Export owns the user-facing error and temp cleanup. */ }
    }
}
