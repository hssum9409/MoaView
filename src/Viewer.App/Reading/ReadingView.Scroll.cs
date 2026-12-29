using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Viewer.App;

internal partial class ReadingView
{
    internal bool Continuous => IsPdf && OptionsNow.PdfScroll;
    private bool _pdfActive;
    private Task? _pdfPaint;
    private CancellationToken _pdfPaintToken;

    private async Task DisplayScroll(ReadingPoint point, CancellationToken token)
    {
        if (!_pdfActive)
        {
            Surface.ClearPages();
            Surface.Visibility = Visibility.Collapsed;
            Left.Visibility = Right.Visibility = Visibility.Collapsed;
            PdfScroller.Visibility = Visibility.Visible;
            UpdateLayout();
        }
        _pdfActive = false;
        PdfFlow.Jump(point);
        _pdfActive = true;
        FollowScroll(PdfFlow.Position);
        await PaintScroll(token);
        if (!token.IsCancellationRequested && _thumbnails && Chrome.IsVisible) _ = DrawStrip(token);
    }

    private void FollowScroll(ReadingPoint point)
    {
        _state.Position = point;
        Index = point.Block;
        _spread = At(Index);
        UpdateControls();
    }

    private void PdfScrolled()
    {
        if (!_pdfActive || _closed || !Continuous) return;
        var point = PdfFlow.Position;
        if (point.Block == Index) _state.Position = point;
        else
        {
            FollowScroll(point);
            if (!Chrome.IsVisible) Flash(PageLabel.Content.ToString() ?? "");
            if (Aside.IsVisible && _tab == "Contents" && Items.Items.Count == Count)
            {
                Items.SelectedIndex = Index;
                Items.ScrollIntoView(Items.Items[Index]);
            }
            if (_thumbnails && Chrome.IsVisible) _ = DrawStrip(_load.Token);
        }
        if (PdfFlow.NextImage() != null) _ = PaintScroll(_load.Token);
    }

    // Each jump gets a new load token. Ordinary wheel input just moves the
    // viewport. A single producer re-evaluates the visible range after each
    // decode instead of queueing requests for every page passed on the way.
    private Task PaintScroll(CancellationToken token)
    {
        if (_pdfPaint is { IsCompleted: false } && token == _pdfPaintToken) return _pdfPaint;
        _pdfPaintToken = token;
        return _pdfPaint = PaintScrollCore(token);
    }

    private async Task PaintScrollCore(CancellationToken token)
    {
        await Dispatcher.Yield(DispatcherPriority.Loaded);
        try
        {
            while (_pdfActive && !token.IsCancellationRequested && PdfFlow.NextImage() is { } request)
            {
                var (page, edge) = request;
                ImageSource art;
                try { art = await ImageAt(page, edge, token); }
                catch (Exception ex) when (Unreadable(ex))
                {
                    art = MissingPage(page).Art;
                    edge = int.MaxValue;
                }
                token.ThrowIfCancellationRequested();
                PdfFlow.SetImage(page, edge, art);
                if (PdfFlow.HasImage(Index))
                {
                    Rendered = true;
                    Status.Visibility = Visibility.Collapsed;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested) Failure(ex);
        }
    }

    private void ScrollZoom(double scale, Point? at = null)
    {
        PdfFlow.ZoomAt(scale, at);
        UpdateControls();
    }
}
