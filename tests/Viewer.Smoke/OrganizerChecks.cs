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
            VerifyAlbumMarks(root.FullName);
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
            string arrival = Path.Combine(folders[0], "later.jpg");
            external.Mark(arrival, new(5));
            File.Copy(files[0], arrival);
            await Until(() => w.ThumbList.Items.Cast<string>().Contains(arrival), "New marked file passes the active filter");
            File.Delete(arrival);
            await Until(() => w.ThumbList.Items.Count == 2, "Removed file leaves the filtered catalog");
            external.Mark(arrival, default);
            Check(w.ThumbList.Items.Cast<string>().SequenceEqual([files[0], files[2]]),
                "Folder refresh loads marks for arrivals and preserves the filtered order");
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

    private static void VerifyAlbumMarks(string folder)
    {
        var db = Path.Combine(folder, "indexed.sqlite");
        var library = new LibraryStore(db);
        string[] paths = Enumerable.Range(0, 131)
            .Select(i => Path.Combine(folder, $"앨범 {i / 50}", $"Étude %_{i}.png")).ToArray();
        Check(library.Marks(paths).Count == 0 && !File.Exists(db), "Looking up marks does not create the database");
        library.Mark(paths[0], new(5, true));
        library.Mark(paths[32], new(3, false, true));
        library.Mark(paths[^1], new(2, true, true));
        using (var connection = LocalData.Open(db))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                WITH RECURSIVE seq(n) AS (VALUES (1) UNION ALL SELECT n+1 FROM seq WHERE n < 4096)
                INSERT INTO marks SELECT 'C:\OLD\ALBUM\LONG-FILE-NAME-' || n || '.JPG', 1, 0, 0 FROM seq;
                """;
            command.ExecuteNonQuery();
        }
        var selection = paths.Select(p => p.ToLowerInvariant()).Append(paths[32]).ToArray();
        var marks = library.Marks(selection);
        Check(marks.Count == 3 && marks[paths[0]] == new FileMark(5, true) &&
            marks[paths[32]] == new FileMark(3, false, true) && marks[paths[^1]] == new FileMark(2, true, true),
            "Batched mark lookup preserves case-insensitive keys, duplicates, gaps and partial batches");
        var other = new LibraryStore(db);
        other.Mark(paths[^1], default);
        other.Mark(paths[31], new(4, false, true));
        marks = library.Marks(paths);
        Check(!marks.ContainsKey(paths[^1]) && marks[paths[31]] == new FileMark(4, false, true) &&
            library.Marks([]).Count == 0, "Scoped lookups reflect another window's insert and delete");

        string parent = Path.Combine(folder, "Été 앨범 %_[3] 🗻");
        var many = Enumerable.Range(1, 137).Select(i => Path.Combine(parent, $"Été {i}.jpg")).ToArray();
        Check(library.Marks(many).Count == 0, "Empty folder range ignores unrelated marks");
        other.Mark(many[0], new(2, true));
        other.Mark(many[^1], new(4, false, true));
        other.Mark(Path.Combine(parent, "removed.jpg"), new(1));
        other.Mark(Path.Combine(parent, "old", "Été 1.jpg"), new(3));
        other.Mark(Path.Combine(parent + "]", "Été 1.jpg"), new(5));
        var sameFolder = many.Select(p => p.ToLowerInvariant()).Append(many[0].ToLowerInvariant()).ToArray();
        marks = library.Marks(sameFolder);
        Check(marks.Count == 2 && marks[many[0]] == new FileMark(2, true) && marks[many[^1]] == new FileMark(4, false, true),
            "Folder range matches Unicode keys and excludes stale names, siblings and descendants");
        other.Mark(many[0], default);
        other.Mark(many[67], new(5, true, true));
        marks = library.Marks(sameFolder);
        Check(marks.Count == 2 && !marks.ContainsKey(many[0]) && marks[many[67]] == new FileMark(5, true, true),
            "A new folder lookup reads changes made by another window");

        string[] PrefixGroup(Func<int, string> name) =>
            Enumerable.Range(0, 70).Select(i => Path.Combine(parent, name(i) + ".jpg")).ToArray();
        string[][] groups = [
            PrefixGroup(i => $"코드 z{i}"),
            PrefixGroup(i => $"사진 9{i}"),
            PrefixGroup(i => (i % 2 == 0 ? "0" : "Z") + i),
            PrefixGroup(i => i % 2 == 0 ? $"사진📷{i}" : $"사진📸{i}")
        ];
        foreach (var group in groups)
        {
            other.Mark(group[0], new(3, true));
            other.Mark(group[^1], new(1, false, true));
            var selected = library.Marks(group);
            Check(selected.Count == 2 && selected[group[0]] == new FileMark(3, true) &&
                selected[group[^1]] == new FileMark(1, false, true),
                $"File prefix includes both endpoints of {Path.GetFileName(group[0])}");
        }

        string[] subset = [@"C:\old\album\missing.jpg", .. Enumerable.Range(1, 96)
            .Select(i => $@"C:\old\album\long-file-name-{i * 42}.jpg")];
        marks = library.Marks(subset);
        Check(marks.Count == 96 && subset.Skip(1).All(p => marks[p] == new FileMark(1)),
            "Large folder ranges fall back to exact keys without reading unrelated rows");
    }
}
