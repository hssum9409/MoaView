using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Viewer.Core;
using System.Windows.Input;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifySplit(MainWindow w)
    {
        Point? pointer = null;
        w.PointerOverride = () => pointer;
        void Hover(MediaPane? pane)
        {
            pointer = pane?.TranslatePoint(new Point(50, 62), w.Root);
            w.TrackPointer();
        }
        string mixed = Path.Combine(Samples, "한글 테스트");
        await w.OpenAsync(Path.Combine(mixed, "02.webp"));
        var settings = ViewerSettings.Load(out _);
        w.SlideSeconds.Text = "1";
        SetCheckBox(w.WrapNavigation, true);
        SetCheckBox(w.PicturesOnly, false);
        SetCheckBox(w.WaitForVideoEnd, false);
        SetCheckBox(w.ShuffleSlides, false);
        SetCheckBox(w.AutoPlay, true);
        SetCheckBox(w.StartWithSound, false);
        await w.Execute("Sort:Name");
        await w.Execute("Tools");
        await Capture(w, "0.6.0/tools");
        w.ReadModifiers = static () => ModifierKeys.Control;
        Press(w, Key.D2);
        w.ReadModifiers = static () => ModifierKeys.None;
        await Until(() => w.Workspace is SplitView s && s.Panes[0].HasPhoto, "Initial split loaded");
        Check(!w.Stage.IsVisible && w.FindName("WorkspaceHost") is FrameworkElement { IsVisible: true },
            "Split replaces single viewer inside the same window");
        var deck = (SplitView)w.Workspace!;
        var left = deck.Panes[0];
        var right = deck.Panes[1];
        Check(left.Current?.EndsWith("02.webp") == true && right.Current == null, "First pane retains the original photo");
        Check(!right.Header.Open && !left.Footer.Open && Math.Abs(left.Surface.ActualHeight - left.ActualHeight) < 9,
            "No idle controls or reserved toolbar space");
        var area = left.Surface.RenderSize;
        Hover(left);
        Check(left.Header.Open && left.Footer.Open && !right.Header.Open && area == left.Surface.RenderSize,
            "Mouse reveals only the hovered pane without moving the image");
        Hover(right);
        Check(right.Header.Open && right.Footer.Open && !left.Footer.Open && !left.Header.Open, "Overlay follows the mouse");
        Hover(null);
        Check(!right.Footer.Open && !right.Header.Open, "Leaving the pane hides its controls");
        await right.Open(Path.Combine(mixed, "01.jpg"));
        Press(w, Key.Tab);
        Press(w, Key.Right);
        await Until(() => right.Current?.EndsWith("02.webp") == true && right.HasPhoto, "Move in second pane");
        Check(left.HasPhoto && left.Current == right.Current, "Tab and Right affect the selected pane only");
        await right.Open(Path.Combine(Samples, "corners.png"));
        await Capture(w, "0.6.0/split-two");
        await w.Execute("Split3");
        Check(deck.Panes.Count == 3 && deck.Panes[0] == left && deck.Panes[1] == right && right.HasPhoto, "Resize to three panes without discarding state");
        var third = deck.Panes[2];
        await deck.Command("Arrangement");
        w.UpdateLayout();
        Check(left.ActualHeight > right.ActualHeight * 1.9 && third.TranslatePoint(new(), deck).Y > 140,
            "A wide video can use the left side with two pictures stacked on the right");
        await deck.Command("Arrangement");
        w.UpdateLayout();
        await third.Open(mixed);
        await right.Open(Path.Combine(mixed, "01.jpg"));
        await left.Open(Path.Combine(mixed, "04.mp4"));
        await left.Command("Pin");
        await Until(() => left.Video.Player?.VoutCount > 0 && left.Video.Player.IsPlaying, "Video in left pane");
        var movie = left.Video.Player!;
        await deck.Command("Arrangement");
        await Until(() => movie.Length > 4000, "Video duration for seeking");
        Hover(left);
        left.Seek.Value = 240;
        await Until(() => movie.Time >= 950, "Independent timeline");
        Check(left.Video.Player == movie && movie.IsPlaying && left.VideoStrip.IsVisible && left.ActualHeight > right.ActualHeight * 1.9,
            "Rearrange and seek without restarting the player");
        Hover(null);
        int before = _nonSilent;
        await left.Command("Mute");
        await Until(() => _nonSilent > before && movie.Time > 0, "Independent PCM");
        long position = movie.Time;
        Press(w, Key.Right);
        await Until(() => right.HasPhoto && right.Current?.EndsWith("02.webp") == true, "Browse beside playing video");
        await w.Execute("Slide");
        await Until(() => right.Current?.EndsWith("03.avif") == true && third.Current?.EndsWith("02.webp") == true &&
            right.HasPhoto && third.HasPhoto, "Concurrent photo slides", 2700);
        await w.Execute("Slide");
        Check(!left.Sliding && !right.Sliding && !third.Sliding && movie == left.Video.Player && movie.IsPlaying &&
            movie.Time > position && movie.VoutCount > 0, "Movie keeps playing through manual navigation and two simultaneous slides");
        await left.Command("Mute");
        await left.Command("Pin");
        await left.Open(Path.Combine(mixed, "01.jpg"));
        await w.Execute("Slide");
        await Until(() => left.Current?.EndsWith("02.webp") == true && third.Current?.EndsWith("03.avif") == true &&
            right.Video.Player?.VoutCount > 0, "All panes advance and a movie starts", 2700);
        await Until(() => right.Current?.EndsWith("05.png") == true && right.HasPhoto, "Timed slide leaves the 5-second movie early", 2500);
        await w.Execute("Slide");
        await left.Open(Path.Combine(Samples, "ori6.jpg"));
        await right.Open(Path.Combine(Samples, "4000x3000.webp"));
        await third.Open(Path.Combine(Samples, "corners.png"));
        await Capture(w, "0.6.0/split-large-left");
        await deck.Command("Arrangement");
        await Capture(w, "0.6.0/split-three");
        w.Width = w.MinWidth;
        w.Height = w.MinHeight;
        await Capture(w, "0.6.0/split-compact");
        Hover(third);
        Check(third.Pin.IsVisible && third.Pin.TranslatePoint(new Point(third.Pin.ActualWidth, 0), third.PaneFooter).X <= third.PaneFooter.ActualWidth &&
            third.PaneFooter.ActualWidth <= third.ActualWidth,
            "Compact three-pane controls fit");
        Hover(null);
        w.Width = 1100;
        w.Height = 720;
        await w.Execute("Split2");
        Check(deck.Panes.Count == 2 && third.Video.Player == null, "Narrowing frees the last pane");
        await w.Execute("Escape");
        Check(w.Stage.IsVisible && w.FileTitle.Text == "02.webp", "Close split restores original selection");
        await w.Execute("Split2");
        var duo = (SplitView)w.Workspace!;
        await duo.Command("Arrangement");
        await Task.WhenAll(duo.Panes.Select(p => p.Open(Path.Combine(mixed, "04.mp4"))));
        await Until(() => duo.Panes.All(p => p.Video.Player is { IsPlaying: true, VoutCount: > 0 }), "Two video outputs");
        var running = duo.Panes[1].Video.Player!;
        await duo.Panes[0].Command("Play");
        await Until(() => !duo.Panes[0].Video.Player!.IsPlaying, "Pause first video");
        Check(running.IsPlaying && duo.Panes[1].Muted && duo.Panes[0].ActualWidth > 1000 && duo.Panes[0].ActualHeight < 340,
            "Two stacked video players have independent playback");
        await w.Execute("Escape");
        await VerifyMergedPanes(w, mixed);
        await w.OpenAsync(Path.Combine(mixed, "02.webp"));
        var paths = new[] { "01.jpg", "02.webp", "03.avif", "05.png" }.Select(p => Path.Combine(mixed, p)).ToArray();
        if (w.ShowStrip.IsChecked != true) await w.Execute("Thumbs");
        w.ThumbList.SelectedItems.Add(paths[0]);
        w.ThumbList.SelectedItems.Add(paths[2]);
        w.ThumbList.SelectedItems.Add(paths[3]);
        await w.Execute("Compare");
        deck = (SplitView)w.Workspace!;
        Check(deck.Comparing && deck.Linked && deck.Panes.Count == 4 && deck.Panes.All(p => p.HasPhoto), "Compare four selected thumbnails");
        left = deck.Panes[0];
        left.Zoom(3, new Point(0, 0));
        left.Pan(-42, 12);
        Check(deck.Panes.All(p => Math.Abs(p.View.X + 42) < .5 && Math.Abs(p.View.Y - 12) < .5), "Synchronize zoom and pan");
        await Capture(w, "0.6.0/compare");
        deck.Link.IsChecked = false;
        left.Pan(14, 0);
        Check(Math.Abs(left.View.X - deck.Panes[1].View.X - 14) < .5, "Unlinked pan is independent");
        await w.Execute("Escape");
        Check(w.FileTitle.Text == "02.webp" && w.Stage.IsVisible && w.Picture.Source != null, "Compare returns to original");
        if (w.ShowStrip.IsChecked != settings.Thumbnails) await w.Execute("Thumbs");

        await w.OpenAsync(Path.Combine(mixed, "04.mp4"));
        await Until(() => w.Playback.Player?.Time > 400, "Start single video");
        await w.Execute("Split2");
        deck = (SplitView)w.Workspace!;
        await Until(() => deck.Panes[0].Video.Player?.Time > 500, "Continue in first pane");
        await w.Execute("Escape");
        await Until(() => w.Playback.Player?.IsPlaying == true && w.Playback.Player.Time > 500 &&
            w.Playback.Player.VoutCount > 0, "Playback restored after split");
        Check(w.MovieArea.IsVisible, "Original video visible and playing after leaving split");
        await w.OpenAsync(paths[0]);
        w.SlideSeconds.Text = settings.Interval.ToString();
        SetCheckBox(w.WrapNavigation, settings.LoopFolder);
        SetCheckBox(w.PicturesOnly, settings.PicturesOnly);
        SetCheckBox(w.WaitForVideoEnd, settings.WaitForVideoEnd);
        SetCheckBox(w.ShuffleSlides, settings.ShuffleSlides);
        SetCheckBox(w.AutoPlay, settings.AutoPlay);
        SetCheckBox(w.StartWithSound, !settings.StartMuted);
        await w.Execute("Sort:" + settings.Sort);
    }

    private static async Task VerifyDividerActions(MainWindow w, SplitView grid, MediaPane a, MediaPane b, MediaPane d)
    {
        var border = grid.Cells.Children.OfType<GridSplitter>().Single(g => g.Tag is PaneDivider { First: 1, Second: 3 });
        var point = border.TranslatePoint(new Point(28, 4), w.Root);
        var previousPointer = w.PointerOverride;
        try
        {
            w.PointerOverride = () => point;
            w.TrackPointer();
            Check(grid.EdgePopup.IsOpen && grid.EdgePopup.PlacementTarget == border &&
                grid.EdgePopup.Placement == PlacementMode.Center, "Hover right divider to show the central join button");
            point = border.TranslatePoint(new Point(border.ActualWidth / 2 + 5, 15), w.Root);
            await CaptureElement((FrameworkElement)grid.EdgePopup.Child, "0.6.0/divider-join");
            Check(grid.EdgePopup.IsOpen && grid.JoinEdge.IsVisible && grid.JoinEdge.ActualWidth > border.ActualHeight,
                "Join button stays open across its clickable surface after pointer polling");
            point = a.TranslatePoint(new Point(80, 80), w.Root);
            w.TrackPointer();
            Check(!grid.EdgePopup.IsOpen, "Join button disappears when moving away from the boundary");
            point = border.TranslatePoint(new Point(28, 4), w.Root);
            w.TrackPointer();
        }
        finally { w.PointerOverride = previousPointer; }
        double height = b.ActualHeight;
        border.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        border.RaiseEvent(new DragDeltaEventArgs(0, 39) { RoutedEvent = Thumb.DragDeltaEvent });
        border.RaiseEvent(new DragCompletedEventArgs(0, 39, false) { RoutedEvent = Thumb.DragCompletedEvent });
        w.UpdateLayout();
        Check(!grid.EdgePopup.IsOpen && b.ActualHeight > height + 30 && a.ActualHeight == b.ActualHeight && grid.Panes.Count == 4,
            "Drag outside the button resizes the grid without merging");
        grid.Activate(d);
        grid.TrackDivider(w.Root, border.TranslatePoint(new Point(20, 4), w.Root));
        grid.JoinEdge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, grid.JoinEdge));
        Check(grid.Active == d && !b.IsVisible && d.ActualHeight > a.ActualHeight && grid.Panes.Count == 3 && !grid.EdgePopup.IsOpen,
            "Click central button to keep active bottom right and merge upward");
        d.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
        { RoutedEvent = UIElement.PreviewMouseRightButtonUpEvent });
        Check(grid.MergeMenu.IsOpen && grid.MergeMenu.Placement == PlacementMode.MousePoint, "Merged pane right-click opens the split action");
        await CaptureElement((FrameworkElement)grid.MergeMenu.Child, "0.6.0/divider-separate");
        var button = grid.MergeActions.Children.OfType<Button>().Single(item => item.Content?.ToString() == "분리");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Check(grid.Panes.Count == 4 && b.IsVisible && b.ActualHeight > height + 30 && !grid.MergeMenu.IsOpen, "Right-click split restores the dragged proportions");
        await grid.Command("Equal");
    }

    private static async Task VerifyMergedPanes(MainWindow w, string mixed)
    {
        var root = Directory.CreateDirectory(Path.Combine(Reports, "grid-" + Guid.NewGuid().ToString("N")));
        try
        {
            var dirs = Enumerable.Range(1, 4).Select(i => Directory.CreateDirectory(Path.Combine(root.FullName, "a" + i)).FullName).ToArray();
            var images = new[] { "ori6.jpg", "corners.png", "reference.jpg", "ori3.jpg" };
            for (int i = 0; i < 4; i++)
            {
                File.Copy(Path.Combine(Samples, images[i]), Path.Combine(dirs[i], "01" + Path.GetExtension(images[i])));
                File.Copy(Path.Combine(mixed, "02.webp"), Path.Combine(dirs[i], "02.webp"));
            }
            await w.OpenItemsAsync(dirs);
            w.ReadModifiers = static () => ModifierKeys.Control;
            Press(w, Key.D4);
            w.ReadModifiers = static () => ModifierKeys.None;
            await Until(() => w.Workspace is SplitView s && s.Panes.Count == 4 && s.Panes.All(p => p.HasPhoto), "Ctrl+4");
            var grid = (SplitView)w.Workspace!;
            var original = grid.Panes.ToArray();
            var a = original[0];
            var b = original[1];
            var c = original[2];
            var d = original[3];
            Check(original.Select(p => Path.GetDirectoryName(p.Current)).SequenceEqual(dirs) &&
                Math.Abs(a.ActualWidth - d.ActualWidth) <= 1 && Math.Abs(c.ActualHeight - b.ActualHeight) <= 1, "Four folders populate a 2 by 2 cross");
            await Capture(w, "0.6.0/grid-four");
            await VerifyDividerActions(w, grid, a, b, d);
            await w.Execute("Slide");
            await Until(() => original.All(p => p.Current?.EndsWith("02.webp") == true && p.HasPhoto), "Four slides advance", 2800);
            await w.Execute("Slide");
            Check(original.All(p => !p.Sliding), "All four slides stop together");
            await Task.WhenAll(original.Select(p => p.Command("First")));
            grid.Activate(b);
            await grid.Command("MergeMenu");
            Check(grid.MergeMenu.IsOpen && grid.MergeActions.Children.Count == 2, "Only the two neighboring cells can be merged");
            var join = grid.MergeActions.Children.OfType<Button>().Single(btn => btn.Tag?.ToString() == "Merge4");
            join.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, join));
            Check(grid.Panes.Count == 3 && !d.IsVisible && b.ActualHeight > a.ActualHeight * 1.9 &&
                c.TranslatePoint(new(), grid).Y > 100 && !grid.MergeMenu.IsOpen, "Right side tall, left side stacked via menu");
            await Capture(w, "0.6.0/grid-right");
            grid.Activate(a);
            await grid.Command("Merge3");
            Check(grid.Panes.SequenceEqual([a, b]) && grid.Cells.Children.OfType<GridSplitter>().Count() == 1, "Two independent column merges");
            await grid.Command("Separate");
            Check(grid.Panes.Count == 3 && c.HasPhoto && !d.IsVisible, "Split only the active pair");
            await grid.Command("SeparateAll");
            Check(grid.Panes.SequenceEqual(original) && original.All(p => p.HasPhoto && p.IsVisible), "Restore all original sessions");
            grid.Activate(d);
            await grid.Command("Merge3");
            grid.Activate(b);
            await grid.Command("Merge1");
            Check(grid.Panes.SequenceEqual([b, d]) && b.ActualWidth > 1000 && d.ActualWidth > 1000, "Stacked rows can retain both right-hand sessions");
            await grid.Command("SeparateAll");
            grid.Activate(a);
            await w.Execute("Split3");
            await grid.Command("Merge2");
            Check(grid.Panes.SequenceEqual([a, c]) && a.ActualWidth > 1.9 * c.ActualWidth, "Three columns combine the left pair");
            await Capture(w, "0.6.0/columns-merged");
            await grid.Command("Separate");
            grid.Activate(c);
            var rightLine = grid.Cells.Children.OfType<GridSplitter>().Single(g =>
                g.Tag is PaneDivider { Vertical: true, First: 1, Second: 2 });
            Check(grid.TrackDivider(w.Root, rightLine.TranslatePoint(new Point(4, 30), w.Root)) &&
                grid.EdgePopup.IsOpen && grid.EdgePopup.PlacementTarget == rightLine, "Vertical divider in a three-column layout");
            grid.JoinEdge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, grid.JoinEdge));
            Check(grid.Panes.SequenceEqual([a, c]) && c.ActualWidth > 1.9 * a.ActualWidth, "Three columns combine the right pair");
            await grid.Command("Separate");
            await w.Execute("Split4");
            Check(grid.Panes.SequenceEqual(original) && d.HasPhoto, "Changing presets keeps previous pane contents");
            grid.Activate(a);
            w.ReadModifiers = static () => ModifierKeys.Control;
            Press(w, Key.Right);
            w.ReadModifiers = static () => ModifierKeys.None;
            await Until(() => a.Current == b.Current && a.HasPhoto, "Ctrl+Right in a specific pane");
            Check(Path.GetDirectoryName(c.Current) == dirs[2], "Sibling navigation affects only the selected pane");
            await d.Open(Path.Combine(mixed, "04.mp4"));
            await Until(() => d.Video.Player is { Time: > 320, IsPlaying: true, VoutCount: > 0 }, "Playback in cell 4");
            var player = d.Video.Player!;
            int audio = _nonSilent;
            await d.Command("Mute");
            await Until(() => _nonSilent > audio, "Audio before covering fourth pane");
            grid.Activate(b);
            await grid.Command("Merge4");
            await Until(() => !player.IsPlaying, "Pause covered video");
            await Task.Delay(120);
            long prior = player.Time;
            audio = _nonSilent;
            await Task.Delay(380);
            Console.WriteLine($"Hidden video {prior} -> {player.Time} ms, visible={d.IsVisible}, playing={player.IsPlaying}, track={player.AudioTrack}, nonSilent={_nonSilent - audio}");
            Check(!d.IsVisible && !player.IsPlaying && Math.Abs(player.Time - prior) < 80 && player.AudioTrack < 0 && _nonSilent == audio,
                "Covered video stops advancing and stays silent");
            await grid.Command("Separate");
            await Until(() => player.IsPlaying && player.Time > prior + 150 && player.VoutCount > 0, "Resume covered video");
            await Until(() => _nonSilent > audio, "Restore original audio track");
            Check(d.IsVisible && d.Video.Player == player && !d.Muted, "Revealed video continues at its original position and mute state");
            grid.Activate(d);
            await grid.Command("Merge2");
            d.Video.InputLayer!.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
            { RoutedEvent = UIElement.PreviewMouseRightButtonUpEvent });
            Check(grid.MergeMenu.IsOpen && grid.Active == d && !b.IsVisible, "Right-click on a visible merged movie opens its menu");
            var split = grid.MergeActions.Children.OfType<Button>().Single(item => item.Content?.ToString() == "분리");
            split.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, split));
            Check(b.IsVisible && d.Video.Player == player && grid.Panes.Count == 4 && !grid.MergeMenu.IsOpen,
                "Splitting through the movie input layer keeps the video session");
            await w.Execute("Escape");
            Check(d.Video.Player == null, "Leaving split releases retained sessions");
        }
        finally
        {
            if (w.Workspace != null) await w.Execute("Escape");
            await w.OpenAsync(Path.Combine(mixed, "02.webp"));
            root.Delete(true);
        }
    }
}
