using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Viewer.App;
using Viewer.TestData;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static void ReaderWheel(ReadingView reader, int delta, int timestamp)
    {
        var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, timestamp, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        reader.RaiseEvent(e);
        if (!e.Handled) throw new InvalidOperationException("Reader did not handle wheel input");
    }

    private static async Task VerifyPdfScrolling(MainWindow w)
    {
        string folder = Path.Combine(Reports, "PDF 읽기 " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "연속 보기.pdf");
        string large = Path.Combine(folder, "긴 문서.pdf");
        string single = Path.Combine(folder, "한 쪽.pdf");
        w.Width = 960;
        w.Height = 690;
        File.WriteAllBytes(path, BookSamples.Pdf());
        try
        {
            await w.OpenAsync(path);
            var reader = (ReadingView)w.Workspace!;
            Check(reader.Rendered && reader.Count == 6 && reader.Index == 0 && !reader.Surface.Paired,
                "New PDF opens in single-page mode");
            ReaderWheel(reader, -1, 1000);
            Check(reader.Index == 0, $"A tiny wheel event must keep page one (actual page {reader.Index + 1})");
            ReaderWheel(reader, -120, 1700);
            ReaderWheel(reader, -119, 1750);
            Check(reader.Index == 0, "One notch plus a fractional notch stays on page one");
            ReaderWheel(reader, -1, 1790);
            ReaderWheel(reader, -960, 1800);
            ReaderWheel(reader, -240, 2100);
            Check(reader.Index == 1, "Two notches turn once and ignore the rest of the burst");
            ReaderWheel(reader, -240, 2170);
            Check(reader.Index == 2, "An intentional second turn works after the guard interval");
            ReaderWheel(reader, 120, 2200);
            ReaderWheel(reader, 120, 2890);
            ReaderWheel(reader, -120, 2950);
            Check(reader.Index == 2, "An idle gap and a change of direction discard residual input");
            ReaderWheel(reader, 240, 3010);
            Check(reader.Index == 1, "The opposite direction takes effect without waiting");
            await reader.Command("Wheel0");
            ReaderWheel(reader, -720, 4100);
            Check(reader.Index == 1, "PDF wheel turns can be disabled");
            await reader.Command("Wheel1");
            ReaderWheel(reader, 120, 4160);
            Check(reader.Index == 0, "One-notch option applies immediately");
            await reader.Command("Double");
            await reader.Command("Wheel3");
            ReaderWheel(reader, -240, int.MaxValue - 20);
            Check(reader.Index == 0, "Three-notch option also applies to paired PDF pages");
            ReaderWheel(reader, -120, int.MinValue + 20);
            ReaderWheel(reader, -360, int.MinValue + 40);
            Check(reader.Index == 1 && reader.Spread.Last == 2, "Wheel time wrap and burst protection keep one spread");
            await reader.Command("NextPage");
            Check(reader.Index == 3, "Keyboard navigation bypasses the wheel guard");
            await reader.Command("Single");
            await reader.Command("First");
            await reader.Command("Wheel2");
            reader.ShowTools();
            Button? Option(string action) => reader.Options.Children.OfType<Panel>()
                .SelectMany(row => row.Children.OfType<Panel>()).SelectMany(cells => cells.Children.OfType<Button>())
                .SingleOrDefault(button => button.Tag is string tag && tag == action);
            static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));
            Press(w, Key.F2);
            Check(reader.ScrollMode.IsVisible && reader.Preferences.IsVisible && Option("Wheel2") != null &&
                Option("Continuous") != null, "PDF controls expose both modes and wheel sensitivity");
            await Capture(w, "pdf-scroll/01-options");
            var flow = reader.PdfFlow;
            Click(Option("Wheel3")!);
            Click(Option("Continuous")!);
            await Until(() => reader.Continuous && flow.HasImage(0) && flow.NextImage() == null, "Load continuous mode from F2");
            Check(Option("Wheel2") == null && Option("Paged") != null, "Continuous mode hides page-turn controls");
            Press(w, Key.F2);
            Check(reader.Continuous && flow.IsVisible && !reader.Surface.IsVisible && flow.ViewportWidth > 300 &&
                reader.PdfScroller.ScrollableHeight > 0 && flow.HasImage(0) && flow.HasImage(1),
                $"Continuous viewer mounts the first two pages (viewport {flow.ViewportWidth} x {flow.ViewportHeight})");
            ReaderWheel(reader, -1, 5000);
            Check(reader.Index == 0 && Math.Abs(flow.VerticalOffset - .8) < .01, "Smooth high-precision wheel scrolling");
            ReaderWheel(reader, -120, 5010);
            ReaderWheel(reader, -120, 5020);
            Check(Math.Abs(flow.VerticalOffset - 192.8) < .01, "Scroll mode has no paged wheel guard");
            Press(w, Key.Down);
            Check(Math.Abs(flow.VerticalOffset - 232.8) < .01, "Down arrow scrolls by a line");
            Press(w, Key.Up);
            Press(w, Key.PageDown);
            Check(Math.Abs(flow.VerticalOffset - 192.8 - .9 * flow.ViewportHeight) < .1, "Page Down keeps reading overlap");
            Press(w, Key.PageUp);
            Check(Math.Abs(flow.VerticalOffset - 192.8) < .1, "Page Up returns to the same line");
            reader.PdfScroller.ScrollToVerticalOffset(flow.BoundsOf(0).Bottom + flow.VerticalOffset - flow.ViewportHeight * .38);
            await Until(() => flow.LastVisible == 1 && flow.HasImage(1), "Native scrollbar reaches the page break");
            Check(flow.BoundsOf(1).Top - flow.BoundsOf(0).Bottom is > 11.9 and < 12.1, "No overlap between consecutive pages");
            reader.ShowTools();
            await Capture(w, "pdf-scroll/02-continuous");
            ReaderWheel(reader, -120, 5100);
            Check(reader.Index == 1 && reader.PageLabel.Content.ToString() == "2 / 6", "Page indicator follows the reading position");
            await reader.Command("Bookmark");
            var mark = reader.CursorPoint;
            double at = flow.VerticalOffset, markedTop = flow.BoundsOf(mark.Block).Top;
            await reader.Command("Last");
            Check(reader.Index == 5 && flow.HasImage(5) && flow.BoundsOf(5).Width > flow.BoundsOf(5).Height &&
                Math.Abs(flow.VerticalOffset + flow.ViewportHeight - flow.ExtentHeight) < .1,
                "End reaches the bottom even when the final page is landscape");
            await reader.Command("Return");
            Check(reader.CursorPoint == mark && Math.Abs(flow.VerticalOffset - at) < .1, "Return restores the exact position");
            await reader.Command("First");
            Check(reader.Index == 0 && flow.VerticalOffset == 0, "Home reaches the very top");
            await reader.Command("Next");
            Check(reader.Index == 1 && Math.Abs(flow.BoundsOf(1).Top - 12) < .1, "Next jumps to the start of the next page");
            Point pivot = new(280, 220);
            var before = flow.BoundsOf(1);
            flow.ZoomAt(1.5, pivot);
            var after = flow.BoundsOf(1);
            Check(Math.Abs((pivot.X - before.X) / before.Width - (pivot.X - after.X) / after.Width) < .0001 &&
                Math.Abs((pivot.Y - before.Y) / before.Height - (pivot.Y - after.Y) / after.Height) < .0001,
                "Zoom retains the exact document point under the pointer");
            await reader.Command("Fit");
            var modifiers = w.ReadModifiers;
            try
            {
                w.ReadModifiers = static () => ModifierKeys.Control;
                ReaderWheel(reader, 120, 6000);
                Check(Math.Abs(flow.Zoom - 1.2) < .001 && flow.ExtentWidth > flow.ViewportWidth,
                    "Ctrl+wheel zooms and exposes horizontal scrolling");
                w.ReadModifiers = static () => ModifierKeys.Shift;
                flow.SetHorizontalOffset(0);
                ReaderWheel(reader, -120, 6010);
                Check(flow.HorizontalOffset > 0, "Shift+wheel pans a zoomed page");
            }
            finally { w.ReadModifiers = modifiers; }
            await reader.Command("Fit");
            Check(flow.Zoom == 1 && flow.HorizontalOffset == 0, "Fit returns to viewport width");
            await reader.Go(2);
            flow.ScrollBy(0, 217);
            var saved = reader.CursorPoint;
            Check(saved.Block == 2 && saved.Offset > 0, "Save a position inside a page");
            await w.Execute("ExitWorkspace");
            await w.OpenAsync(path);
            reader = (ReadingView)w.Workspace!;
            flow = reader.PdfFlow;
            Check(reader.Rendered && reader.Continuous && reader.CursorPoint == saved && reader.BookmarkCount == 1 &&
                Math.Abs(flow.BoundsOf(2).Top + 205) < 1, "Reopen restores the scroll view, reading position and bookmark");
            await reader.Command("Marks");
            reader.Items.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), Environment.TickCount, Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Until(() => reader.CursorPoint == mark && !reader.Aside.IsVisible, "Enter opens the saved bookmark");
            // A page above the bookmark may still have an estimated height.
            // The content must not move while the absolute scroll offset settles.
            Check(Math.Abs(flow.BoundsOf(mark.Block).Top - markedTop) < .1, "Bookmark opens at the same visible line");
            await Until(() => flow.HasImage(mark.Block) && flow.NextImage() == null, "Render the bookmark and its neighbors");
            Check(Math.Abs(flow.BoundsOf(mark.Block).Top - markedTop) < .1 && Math.Abs(flow.VerticalOffset - at) < .1,
                "Bookmark and scrollbar settle at the original position");
            await reader.Command("Return");
            w.Width = 640;
            w.Height = 446;
            await Until(() => flow.ViewportWidth < 680 && flow.HasImage(2), "Resize the scroll viewer");
            reader.ShowTools();
            await Until(() => reader.Strip.Children.Count == reader.Count &&
                reader.Strip.Children.Cast<Button>().All(b => b.Content is Image { Source: not null }),
                "Finish the six previews after switching back from a bookmark and resizing");
            await Capture(w, "pdf-scroll/03-compact");
            Check(reader.CursorPoint == saved && reader.Bar.ActualWidth <= reader.ActualWidth,
                $"Narrow layout keeps position and controls (bar {reader.Bar.ActualWidth}, reader {reader.ActualWidth})");
            Click(reader.ScrollMode);
            await Until(() => !reader.Continuous && reader.Surface.IsVisible && reader.Surface.FirstRect.Width > 0, "Toolbar switches to pages");
            Check(!reader.Continuous && reader.Surface.IsVisible && !reader.Surface.Paired && reader.Index == 2 &&
                flow.MountedCount == 0, "Switch back to the same single page and release scroll images");
            ReaderWheel(reader, -240, 7000);
            Check(reader.Index == 2, "The document keeps the three-notch option after reopening");
            await reader.Command("Double");
            await reader.Command("ToggleScroll");
            await reader.Command("ToggleScroll");
            Check(reader.Surface.Paired && reader.Spread.First == 1 && reader.Index == 2,
                "Two-page settings survive switching to scroll and back");
            await reader.Command("Style");
            await Capture(w, "pdf-scroll/04-compact-options");
            var sensitivity = Option("Wheel3")!;
            double optionBottom = sensitivity.TranslatePoint(new Point(0, sensitivity.ActualHeight), reader.Preferences).Y;
            Check(optionBottom > 0 && optionBottom < reader.Preferences.ActualHeight, "Sensitivity is visible even at minimum window size");
            await w.Execute("ExitWorkspace");

            w.Width = 960;
            w.Height = 690;
            File.WriteAllBytes(large, BookSamples.Pdf(1000, landscapePage: 509));
            await w.OpenAsync(large);
            reader = (ReadingView)w.Workspace!;
            Check(!reader.Continuous && reader.Index == 0 && reader.Count == 1000, "A different PDF keeps page defaults");
            await reader.Command("Continuous");
            flow = reader.PdfFlow;
            var jumps = new[] { 450, 880, 77, 6, 999, 510 }.Select(i => reader.Go(i)).ToArray();
            await Task.WhenAll(jumps);
            Check(reader.Index == 510 && flow.HasImage(510) && flow.MountedCount <= 4, "Rapid jumps discard stale loads");
            Check(flow.BoundsOf(509).Width > flow.BoundsOf(509).Height && Math.Abs(flow.BoundsOf(510).Top - 12) < 1,
                "Measuring a previously unseen landscape page above the target does not shift the viewport");
            for (int i = 0; i < 150; i++) flow.SetVerticalOffset(i * flow.ExtentHeight / 150);
            flow.SetVerticalOffset(flow.ExtentHeight);
            await Until(() => flow.HasImage(999) && flow.NextImage() == null, "Finish last viewport", 15000);
            Check(reader.Index == 999 && flow.MountedCount <= 4 && Math.Abs(flow.BoundsOf(999).Bottom - flow.ViewportHeight + 12) < .1,
                "Thousand-page PDF renders only visible pages and their neighbors at the bottom");
            await reader.Command("First");
            Check(reader.Index == 0 && flow.HasImage(0) && !flow.HasImage(999), "Jump back after fast scrolling");
            await w.Execute("ExitWorkspace");

            w.Width = 640;
            w.Height = 935;
            File.WriteAllBytes(single, BookSamples.Pdf(1));
            await w.OpenAsync(single);
            reader = (ReadingView)w.Workspace!;
            await reader.Command("Continuous");
            flow = reader.PdfFlow;
            ReaderWheel(reader, -120, 8000);
            Check(flow.HasImage(0) && flow.VerticalOffset == 0 && flow.ExtentHeight < flow.ViewportHeight,
                "A one-page document that fits the window stays still");
            await reader.Command("Larger");
            ReaderWheel(reader, -120, 8100);
            Check(flow.VerticalOffset > 0 && reader.Index == 0, "Zoom makes a single tall page scrollable");
            await reader.Command("Fit");
            Check(flow.VerticalOffset == 0 && flow.HorizontalOffset == 0, "Fit restores a one-page document");
        }
        finally
        {
            await w.Execute("ExitWorkspace");
            File.Delete(single);
            File.Delete(large);
            File.Delete(path);
            Directory.Delete(folder);
        }
    }
}
