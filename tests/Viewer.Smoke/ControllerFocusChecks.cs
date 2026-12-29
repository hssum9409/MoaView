using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Viewer.App;
using Viewer.TestData;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyControllerFocus(MainWindow w)
    {
        // Route input from the controller and actual focus owner, never straight to
        // the window. Routed mouse events don't set physical button state, so raise
        // Click explicitly between press and release, as ButtonBase does on release.
        static void MouseClick(Control control)
        {
            UIElement hit = control switch
            {
                Slider slider => ((Track)slider.Template.FindName("PART_Track", slider)).Thumb,
                Button { Content: UIElement icon } => icon,
                _ => control
            };
            void MouseEvent(RoutedEvent routedEvent) =>
                hit.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = routedEvent });
            MouseEvent(Mouse.PreviewMouseDownEvent);
            MouseEvent(Mouse.MouseDownEvent);
            if (control is ButtonBase button)
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            MouseEvent(Mouse.PreviewMouseUpEvent);
            MouseEvent(Mouse.MouseUpEvent);
        }

        static bool FocusedKey(Key key)
        {
            if (Keyboard.FocusedElement is not UIElement target) throw new InvalidOperationException("Missing keyboard focus");
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(e);
            return e.Handled;
        }

        bool compact = w.UseCompact.IsChecked == true;
        var mixed = Path.Combine(Samples, "한글 테스트");
        var folder = Directory.CreateDirectory(Path.Combine(Reports, $"focus-{Guid.NewGuid():N}")).FullName;
        var pdf = Path.Combine(folder, "controller.pdf");
        var photo = Path.Combine(folder, "01.jpg");
        var gif = Path.Combine(folder, "02.gif");
        var playlist = Path.Combine(folder, "clips.zip");
        Point? pointer = new Point(90, w.Root.ActualHeight - 15);
        w.PointerOverride = () => pointer;
        try
        {
            await w.OpenAsync(Path.Combine(mixed, "01.jpg"));
            SetCheckBox(w.UseCompact, true);
            w.UpdateLayout();
            w.TrackPointer();
            var mini = ((Panel)w.MiniBar.Child).Children.OfType<Button>().Single(b => Equals(b.Tag, "Next"));
            await Until(() => mini.IsVisible && mini.ActualWidth > 0, "Compact navigation ready");
            Check(w.IsActive && w.Focus(), "Keyboard focus initialized in an isolated window");
            Check(PresentationSource.FromVisual(mini) != PresentationSource.FromVisual(w), "Mini controls use a separate popup");

            async Task Navigate(Button next, string mode)
            {
                MouseClick(next);
                await Until(() => w.FileTitle.Text == "02.webp", mode + " click advances one photo");
                Check(FocusedKey(Key.Left), mode + " Left after mouse click reaches the viewer");
                await Until(() => w.FileTitle.Text == "01.jpg", mode + " Left returns to the previous photo");
                Check(!next.IsKeyboardFocused, mode + " click leaves no keyboard focus on the button");
            }
            await Navigate(mini, "Compact");
            MouseClick(w.MiniMore);
            await Until(() => w.FullBarVisible && w.NextButton.IsVisible, "Expanded popup ready");
            Check(Keyboard.FocusedElement == w, "Expanding the mini bar releases the hidden button");
            await Navigate(w.NextButton, "Expanded");
            SetCheckBox(w.UseCompact, false);
            w.UpdateLayout();
            await Navigate(w.NextButton, "Docked");
            await w.Execute("Full");
            pointer = new Point(120, w.Root.ActualHeight - 6);
            w.TrackPointer();
            await Until(() => w.FullBarVisible && w.NextButton.IsVisible, "Fullscreen overlay ready");
            await Navigate(w.NextButton, "Fullscreen");
            Check(FocusedKey(Key.Escape) && w.TitleBar.IsVisible, "Escape leaves fullscreen after a popup click");

            Check(w.NextButton.Focus() && w.NextButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                Keyboard.FocusedElement is Button, "Keyboard navigation still reaches toolbar buttons");
            await w.Execute("Settings");
            w.UpdateLayout();
            Check(w.ShowStrip.Focus() && !FocusedKey(Key.Space), "Keyboard-selected checkbox keeps Space");
            MouseClick(w.ShowStrip);
            Check(!w.ShowStrip.IsKeyboardFocused, "Mouse-selected checkbox releases Space");
            var bind = (Button)((DockPanel)w.KeyRows.Children[0]).Children[0];
            MouseClick(bind);
            Check(bind.IsKeyboardFocused && FocusedKey(Key.Escape) && w.SidePanel.IsVisible, "Shortcut capture keeps focus until cancelled");
            Check(w.SlideSeconds.Focus() && !FocusedKey(Key.Left), "Left edits a text field");
            Check(FocusedKey(Key.Enter) && !w.SlideSeconds.IsKeyboardFocused, "Enter ends text editing");
            Check(w.SlideSeconds.Focus(), "Re-enter text editing");
            MouseClick(w.InfoButton);
            Check(w.InfoPanel.IsVisible && FocusedKey(Key.Escape) && !w.InfoPanel.IsVisible, "Click exits text editing and Escape closes the panel");

            w.ShowMusic(true);
            var music = w.Music;
            await Until(() => music.Volume.IsVisible && music.Volume.ActualWidth > 0, "Music tools ready");
            MouseClick(music.Volume);
            Check(!music.Volume.IsKeyboardFocusWithin && FocusedKey(Key.Right), "Music volume thumb releases navigation keys");
            await Until(() => w.FileTitle.Text == "02.webp", "Right changes the photo after volume");
            Check(music.Volume.Focus() && !FocusedKey(Key.Left) && music.Volume.IsKeyboardFocused,
                "Keyboard-selected volume slider keeps Left");
            w.ShowMusic(false);

            var presenter = new PresenterWindow(w) { Owner = w };
            presenter.Show();
            presenter.Activate();
            try
            {
                await Until(() => presenter.IsActive, "Presenter window active");
                MouseClick(presenter.Run);
                MouseClick(presenter.Run); // Stop the slideshow before asserting the selected photo.
                Check(Keyboard.FocusedElement == presenter && FocusedKey(Key.Left), "Presenter controls return keys to their own window");
                await Until(() => w.FileTitle.Text == "01.jpg", "Presenter Left changes the photo");
            }
            finally
            {
                // This single-desktop fixture has no presentation origin. Mirror
                // EndPresentation's activation when returning from the desk.
                presenter.Close();
                w.Activate();
            }
            await Until(() => w.IsActive, "Main window active after presenter closes");

            await w.Execute("Split2");
            var split = (SplitView)w.Workspace!;
            var second = split.Panes[1];
            await second.Open(Path.Combine(mixed, "01.jpg"));
            pointer = second.TranslatePoint(new Point(50, 62), w.Root);
            w.TrackPointer();
            await Until(() => second.Number.IsVisible, "Pane header ready");
            MouseClick(second.Number);
            Check(split.Active == second && FocusedKey(Key.Right), "Right after a pane header click reaches the active pane");
            await Until(() => second.Current?.EndsWith("02.webp") == true && second.HasPhoto, "Active pane advanced");
            Check(FocusedKey(Key.Tab) && split.Active != second, "Tab still cycles split panes");
            await w.Execute("ExitWorkspace");

            await w.OpenAsync(Path.Combine(mixed, "01.jpg"));
            await w.Execute("Vertical");
            var book = (BookView)w.Workspace!;
            w.UpdateLayout();
            MouseClick(book.One);
            await Until(() => !book.Vertical, "Single image selected");
            Check(!book.One.IsKeyboardFocused && FocusedKey(Key.Right), "Photo book controls release arrow keys");
            await Until(() => book.Index == 1, "Right goes to the next photo");
            Check(book.Jump.Focus() && !FocusedKey(Key.Left), "Photo book jump field keeps editing keys");
            Check(FocusedKey(Key.Escape) && !book.Jump.IsKeyboardFocused, "Escape releases the photo book jump field");
            await w.Execute("ExitWorkspace");

            File.Copy(Path.Combine(mixed, "01.jpg"), photo);
            File.Copy(Path.Combine(Samples, "loop.gif"), gif);
            await w.OpenAsync(gif);
            w.UpdateLayout();
            await Until(() => w.SeekBar.IsVisible && w.SeekBar.ActualWidth > 0, "Seek bar ready");
            MouseClick(w.SeekBar);
            Check(!w.SeekBar.IsKeyboardFocusWithin && FocusedKey(Key.Left), "Playback seek releases Left to the viewer");
            await Until(() => w.FileTitle.Text == "01.jpg" && w.Picture.Source != null, "Left after seeking opens the previous file");

            File.WriteAllBytes(pdf, BookSamples.Pdf());
            await w.OpenAsync(pdf);
            var reader = (ReadingView)w.Workspace!;
            reader.ShowTools();
            w.UpdateLayout();
            MouseClick(reader.Next);
            await Until(() => reader.Index == 1 && reader.Rendered, "Reader click turns one page");
            Check(!reader.Next.IsKeyboardFocused && FocusedKey(Key.Left), "Left turns back after a PDF control click");
            await Until(() => reader.Index == 0 && reader.Rendered, "Reader key turns back one page");
            MouseClick(reader.PageLabel);
            Check(reader.Jump.IsKeyboardFocused && !FocusedKey(Key.Left), "Opening a page number field preserves its caret");
            Check(FocusedKey(Key.Escape) && !reader.Jump.IsVisible, "Escape dismisses the page number field");
            MouseClick(reader.ScrollMode);
            await Until(() => reader.Continuous && reader.PdfFlow.IsVisible, "Continuous view opened");
            Check(FocusedKey(Key.Down) && reader.PdfFlow.VerticalOffset > 0, "Down scrolls the PDF after clicking continuous view");
            await w.Execute("ExitWorkspace");

            string clip = Path.Combine(mixed, "04.mp4");
            await w.OpenAsync(clip);
            await Until(() => w.VolumeSlider.IsVisible && w.VolumeSlider.ActualWidth > 0, "Video volume ready");
            await Until(() => w.Playback.Session is { Length: > 1000 } && w.Playback.HasVideoOutput, "Video playback ready");
            await w.Execute("Play");
            await Until(() => w.Playback.Session?.Paused == true, "Pause before seeking");
            w.Playback.Seek(0);
            MouseClick(w.VolumeSlider);
            Check(!w.VolumeSlider.IsKeyboardFocusWithin && FocusedKey(Key.Right), "Video volume releases Right to the viewer");
            await Until(() => w.Playback.Session is { } video && video.Time >= Math.Min(10000, video.Length - 1) - 500 ||
                w.FileTitle.Text != "04.mp4", "Right seeks within the video");
            Check(w.FileTitle.Text == "04.mp4" && w.Playback.Session?.Paused == true, "Right after volume seeks without leaving the paused video");
            Check(FocusedKey(Key.PageDown), "Page Down navigates out of playback");
            await Until(() => w.FileTitle.Text == "05.png", "Page Down opens the next picture");

            using (var zip = ZipFile.Open(playlist, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(clip, "01.mp4");
                zip.CreateEntryFromFile(clip, "02.mp4");
            }
            await w.OpenAsync(playlist);
            var archive = (ArchiveBrowser)w.Workspace!;
            MouseClick(archive.BySize);
            Check(!archive.BySize.IsKeyboardFocused && FocusedKey(Key.Home) && archive.Rows.SelectedIndex == 0,
                "Archive sorting releases Home to the entry list");
            Check(FocusedKey(Key.Enter), "Enter opens the selected entry instead of re-sorting");
            await Until(() => w.Workspace is ArchivePlayer { Video.HasVideoOutput: true }, "Archived clip starts", 16000);
            var player = (ArchivePlayer)w.Workspace!;
            MouseClick(player.Speed);
            Check(!player.Speed.IsKeyboardFocused && FocusedKey(Key.Right), "Archive video overlay releases Right to the viewer");
            Check(player.Index == 0, "Right stays on the selected archived clip");
            Check(FocusedKey(Key.PageDown), "Archive accepts Page Down after seeking");
            await Until(() => player.Index == 1 && player.Video.HasVideoOutput, "Page Down plays the next archived clip", 16000);
            await w.Execute("ExitWorkspace");
            await w.Execute("ExitWorkspace");
        }
        finally
        {
            w.ShowMusic(false);
            if (w.Workspace != null) await w.Execute("ExitWorkspace");
            SetCheckBox(w.UseCompact, compact);
            w.PointerOverride = null;
            File.Delete(playlist);
            File.Delete(gif);
            File.Delete(photo);
            File.Delete(pdf);
            Directory.Delete(folder);
        }
    }
}
