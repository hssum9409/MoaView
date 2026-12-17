using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Viewer.Core;

namespace Viewer.App;

internal partial class DuplicateView : UserControl, IWorkspace
{
    private readonly CancellationTokenSource _stop = new();
    private readonly ObservableCollection<PhotoMatch> _pairs = [];
    private readonly string[] _paths;
    private bool? _filter;
    private int _exact;
    private bool _closed;
    private Task? _search;
    internal SplitView Comparison { get; }
    internal bool Completed { get; private set; }
    internal IReadOnlyList<PhotoMatch> Matches => _pairs;

    internal DuplicateView(string[] paths, ViewerSettings settings, VideoPlayback original)
    {
        InitializeComponent();
        _paths = paths;
        Comparison = new SplitView(settings, original, true);
        Preview.Content = Comparison;
        ProgressBar.Maximum = paths.Length;
        Results.ItemsSource = _pairs;
        Loaded += (_, _) => _search ??= Search();
    }

    private async Task Search()
    {
        if (Completed || _closed) return;
        await Comparison.ArrangePanes(2);
        var token = _stop.Token;
        int errors = 0;
        var progress = new Progress<PhotoSearchProgress>(p =>
        {
            if (_closed || token.IsCancellationRequested) return;
            if (p.Pair != null)
            {
                _pairs.Add(p.Pair);
                if (p.Pair.Exact) _exact++;
                if (Results.SelectedIndex < 0 && Results.Items.Count > 0) Results.SelectedIndex = 0;
            }
            errors = p.Skipped;
            ProgressBar.Value = p.Finished;
            Summary.Text = $"사진 {p.Finished:N0} / {_paths.Length:N0}  ·  건너뜀 {errors:N0}";
            Exact.Content = $"내용 일치  {_exact:N0}";
            Similar.Content = $"유사 후보  {_pairs.Count - _exact:N0}";
        });
        try
        {
            await Task.Run(() => PhotoSearch.Run(_paths, progress, token), token);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if (!_closed && !token.IsCancellationRequested) Summary.Text = $"검사 완료  {_paths.Length:N0}장  ·  건너뜀 {errors:N0}";
        }
        catch (OperationCanceledException) { Summary.Text = "검사를 중지했습니다."; }
        catch (Exception ex) { Summary.Text = MainWindow.ErrorReason(ex); }
        finally
        {
            Completed = true;
            Stop.Visibility = Visibility.Collapsed;
            if (Results.SelectedIndex < 0) Message.Text = "표시할 결과가 없습니다.";
        }
    }

    private async void ChoosePair(object sender, SelectionChangedEventArgs e)
    {
        if (_closed) return;
        if (Results.SelectedItem is not PhotoMatch item)
        {
            Preview.Visibility = Visibility.Collapsed;
            Message.Text = "표시할 결과가 없습니다.";
            return;
        }
        Preview.Visibility = Visibility.Visible;
        Preview.UpdateLayout();
        await Task.WhenAll(Comparison.Panes[0].Open(item.First), Comparison.Panes[1].Open(item.Second));
    }

    private void SelectExact(object sender, RoutedEventArgs e) => Filter(true);
    private void SelectSimilar(object sender, RoutedEventArgs e) => Filter(false);
    private void Filter(bool exact)
    {
        _filter = _filter == exact ? null : exact;
        Exact.Foreground = (Brush)FindResource(_filter == true ? "Accent" : "Light");
        Similar.Foreground = (Brush)FindResource(_filter == false ? "Accent" : "Light");
        Results.Items.Filter = o => !_filter.HasValue || ((PhotoMatch)o).Exact == _filter;
        if (Results.Items.Count > 0) Results.SelectedIndex = 0;
    }
    private void Cancel(object sender, RoutedEventArgs e) => _stop.Cancel();

    public Task Command(string action)
    {
        if (action is "Previous" or "Next")
        {
            if (Results.Items.Count > 0)
            {
                Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (action == "Next" ? 1 : -1), 0, Results.Items.Count - 1);
                Results.ScrollIntoView(Results.SelectedItem);
            }
            return Task.CompletedTask;
        }
        return Comparison.Command(action);
    }

    public async ValueTask DisposeAsync()
    {
        _closed = true;
        _stop.Cancel();
        await Comparison.DisposeAsync();
        if (_search != null) await _search;
        _stop.Dispose();
    }
}
