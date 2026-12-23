using System.Windows;
using System.Windows.Controls;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyOrganizer(MainWindow w)
    {
        var root = Directory.CreateDirectory(Path.Combine(Reports, "organize-" + Guid.NewGuid().ToString("N")));
        var db = Path.Combine(root.FullName, "data", "library.sqlite");
        var folders = new[] { "a1", "a2", "a3" }.Select(d => root.CreateSubdirectory(d).FullName).ToArray();
        var files = folders.Select(f => Path.Combine(f, "photo.jpg")).ToArray();
        foreach (string path in files) File.Copy(Path.Combine(Samples, "한글 테스트", "01.jpg"), path);
        string movie = Path.Combine(folders[1], "video.mp4");
        File.Copy(Path.Combine(Samples, "한글 테스트", "04.mp4"), movie);
        var stamps = files.Append(movie).Select(FileStamp.Inspect).ToArray();
        var settings = ViewerSettings.Load(out _);
        w.LibraryData = new LibraryStore(db);
        async Task CloseWindow(MainWindow other)
        {
            var done = new TaskCompletionSource();
            other.Closed += (_, _) => done.TrySetResult();
            other.Close();
            await done.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }
        MainWindow SecondWindow()
        {
            var auxiliary = new MainWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -14000,
                Top = 30,
                ShowInTaskbar = false,
                ShowActivated = false,
                LibraryData = new LibraryStore(db)
            };
            auxiliary.Playback.ConfiguringAudio += CaptureAudio;
            auxiliary.Show();
            return auxiliary;
        }
        try
        {
            await w.Execute("Sort:Name");
            SetCheckBox(w.ShufflePhotos, false);
            SetCheckBox(w.ShuffleSlides, false);
            SetCheckBox(w.WrapNavigation, false);
            SetCheckBox(w.AutoPlay, true);
            w.SlideSeconds.Text = "1";
            await w.OpenItemsAsync(folders);
            await w.Execute("Organize");
            await Until(() => w.OrganizePanel.IsVisible, "Organizer panel mounted");
            Check(!File.Exists(db), "Ordinary browsing creates no library database");
            // A second viewer edits the same file while our panel is already open.
            var external = new LibraryStore(db);
            external.Mark(files[0], new(3, false, true));
            await w.Execute("Favorite");
            Check(external.Marks()[files[0]] == new FileMark(3, true, true), "Shortcut preserves external stars and hold");
            await w.Execute("HidePanel");
            external.Mark(files[0], new(0, true));
            await w.Execute("Favorite");
            Check(!external.Marks().ContainsKey(files[0]), "Last flag cleared deletes the row while the organizer is hidden");
            await w.Execute("Organize");
            await w.Execute("Stars4");
            await w.Execute("Favorite");
            await w.Execute("NextFolder");
            await w.Execute("Hold");
            await w.Execute("Stars2");
            await w.Execute("NextFolder");
            await w.Execute("Stars5");
            var marks = new LibraryStore(db).Marks();
            Check(marks[files[0]] == new FileMark(4, true) && marks[files[1]] == new FileMark(2, false, true) &&
                marks[files[2]].Stars == 5, "Marks survive a reload and distinguish identical file names");
            await w.Execute("KindPicture");
            await w.Execute("Minimum4");
            w.FilterExtensions.Text = ".JPG, avif";
            await w.Execute("ApplyFilter");
            Check(w.ThumbList.Items.Cast<string>().SequenceEqual([files[0], files[2]]) && w.FolderTitle.ToolTip as string == folders[2],
                "Media, extension and minimum stars intersect in folder order");
            await w.Execute("First");
            await Capture(w, "0.6.0/organizer");
            await w.Execute("Slide");
            await Until(() => w.FolderTitle.ToolTip as string == folders[2] && w.Picture.Source != null, "Filtered slideshow");
            await w.Execute("Slide");
            await w.Execute("Organize");
            await w.Execute("ClearFilter");
            w.FilterHold.IsChecked = true;
            await w.Execute("ApplyFilter");
            Check(w.ThumbList.Items.Count == 1 && w.FolderTitle.ToolTip as string == folders[1], "Held only");
            await w.Execute("ClearFilter");
            w.FilterFavorite.IsChecked = true;
            await w.Execute("ApplyFilter");
            Check(w.ThumbList.Items.Count == 1 && w.FolderTitle.ToolTip as string == folders[0], "Favorites only");
            await w.Execute("HidePanel");
            external.Mark(files[2], new(5, true));
            await w.Execute("Favorite");
            Check(w.ThumbList.Items.Cast<string>().SequenceEqual([files[2]]) && w.FolderTitle.ToolTip as string == folders[2],
                "A hidden favorite filter picks up changes in another viewer");
            await w.Execute("Favorite");
            Check(w.ThumbList.Items.Count == 4 && !w.Counter.Text.Contains("필터"), "Removing the last favorite restores the list");
            await w.Execute("Organize");
            await w.Execute("ClearFilter");
            await w.Execute("KindVideo");
            await w.Execute("ApplyFilter");
            await Until(() => w.Playback.Session?.VoutCount > 0, "Video filter");
            Check(w.ThumbList.Items.Count == 1 && w.FileTitle.Text == "video.mp4", "Video only");
            await w.Execute("ClearFilter");
            await w.Execute("Bookmarks");
            await Until(() => w.Playback.Session?.Time > 350, "Movie time");
            var p = w.Playback.Session!;
            await w.Execute("Play");
            await Until(() => !p.IsPlaying, "Pause for markers");
            w.BookmarkName.Text = "장면 전환";
            await w.Execute("SaveBookmark");
            await w.Execute("Loop");
            p.Time = 2350;
            await Until(() => p.Time > 2100, "Move to B");
            await w.Execute("Loop");
            w.BookmarkName.Text = "다시 볼 구간";
            await w.Execute("SaveBookmark");
            var bookmarks = w.LibraryData.Bookmarks(movie);
            Check(bookmarks.Count == 2 && bookmarks.Single(b => b.End != null).End > 2100, "Named point and A–B bookmarks persisted");
            await Capture(w, "0.6.0/bookmarks");
            await w.Execute("Loop");
            p.Time = 3300;
            await w.Execute("GoBookmark");
            await Until(() => p.IsPlaying && p.Time > 0 && p.Time < 2000, "Play saved range");
            Check(w.LoopButton.Content.ToString() == "A ↔ B", "Saved A–B loop restored");
            w.Bookmarks.SelectedIndex = bookmarks.FindIndex(b => b.Name == "장면 전환");
            await w.Execute("GoBookmark");
            Check(w.LoopButton.Content.ToString() == "A-B", "Point clears range");
            await w.Execute("Next");
            await w.Execute("Sort:NameDescending");
            await w.Execute("PreviousFolder");
            await w.Execute("Next");
            await w.Execute("Collections");
            w.ListName.Text = "세 폴더 · 한글";
            await w.Execute("SaveList");
            await Capture(w, "0.6.0/lists");
            var saved = w.LibraryData.Lists().Single();
            Check(saved.Last.Path == files[1] && saved.Roots.SequenceEqual(folders) && saved.Sort == MediaSort.NameDescending,
                "Save ordered roots, sort and second-folder position");
            await w.OpenAsync(files[0]);
            var second = SecondWindow();
            try
            {
                await second.Execute("Collections");
                await second.Execute("ResumeList");
                Check(second.FileTitle.Text == "photo.jpg" && second.FolderTitle.ToolTip as string == folders[1] &&
                    second.ThumbList.Items.Cast<string>().SequenceEqual([files[0], movie, files[1], files[2]]), "Fresh window restores selection and sorting");
                await second.Execute("Previous");
                await Until(() => second.Playback.Session is { VoutCount: > 0, Time: > 850 }, "Video for checkpoint");
                second.Playback.Session!.Time = 2220;
                await Until(() => second.Playback.Session?.Time > 1900, "Persist video offset");
            }
            finally { await CloseWindow(second); }
            Check(w.LibraryData.Lists().Single().Position >= 1900, "Close stores current video position");
            await w.Execute("HidePanel");
            await w.Execute("Collections");
            await w.Execute("ResumeList");
            await Until(() => w.Playback.Session?.VoutCount > 0, "Resumed movie");
            await Until(() => w.Playback.Session!.Time >= 1850, "Seek to persisted time", 1350);
            Check(w.FileTitle.Text == "video.mp4", "Resume at the stored time");
            await w.Execute("RestartList");
            Check(w.FolderTitle.ToolTip as string == folders[0], "Start from first item");
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
            var moved = Path.Combine(root.FullName, "a3-moved");
            Directory.Move(folders[2], moved);
            await w.Execute("HidePanel");
            await w.Execute("Collections");
            Check(w.MissingRoots.Items.Count == 1, "Missing folder can be relinked");
            await w.Execute("ResumeList");
            Check(w.FolderList.Items.Count == 2, "Skip missing folder");
            w.Relink(w.LibraryData.Lists().Single(), folders[2], moved);
            await w.Execute("ResumeList");
            Check(w.FolderList.Items.Count == 3, "Relink replacement folder");
            await w.Execute("ForgetList");
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
            Directory.Move(moved, folders[2]);
            Check(w.LibraryData.Lists().Count == 0 && files.Append(movie).Select(FileStamp.Inspect).SequenceEqual(stamps),
                "Forgetting a list preserves source files and timestamps");
        }
        finally
        {
            w.SlideSeconds.Text = settings.Interval.ToString();
            SetCheckBox(w.WrapNavigation, settings.LoopFolder);
            SetCheckBox(w.ShufflePhotos, settings.ShufflePhotos);
            SetCheckBox(w.ShuffleSlides, settings.ShuffleSlides);
            SetCheckBox(w.AutoPlay, settings.AutoPlay);
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
            await w.Execute("Sort:" + settings.Sort);
            root.Delete(true);
        }
    }
}
