using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyFolders(MainWindow w)
    {
        bool wrap = ViewerSettings.Load(out _).LoopFolder;
        await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "02.webp"));
        await w.Execute("Library");
        await Capture(w, "folders-single");
        Check(Require<FrameworkElement>(w, "LibraryPanel").IsVisible, "Folder list is accessible during viewing");
        var root = Directory.CreateDirectory(Path.Combine(Reports, "folders-" + Guid.NewGuid().ToString("N")));
        string directory(string name) => Directory.CreateDirectory(Path.Combine(root.FullName, name)).FullName;
        string add(string folder, string name, int day, string source = "01.jpg")
        {
            string path = Path.Combine(folder, name);
            File.Copy(Path.Combine(Samples, "한글 테스트", source), path);
            File.SetLastWriteTimeUtc(path, new DateTime(2025, 1, day, 0, 0, 0, DateTimeKind.Utc));
            return path;
        }
        string[] items() => w.ThumbList.Items.Cast<string>().ToArray();
        bool showing(string path) => w.FileTitle.Text == Path.GetFileName(path)
            && w.FolderTitle.ToolTip as string == Path.GetDirectoryName(path);
        string a1 = directory("a1"), a2 = directory("a2"), a10 = directory("a10");
        var one = add(a1, "1.jpg", 4);
        var two = add(a1, "2.jpg", 9);
        var ten = add(a1, "10.jpg", 7);
        var twin = add(a2, "1.jpg", 28);
        var movie = add(a2, "2.mp4", 2, "04.mp4");
        var end = add(a10, "1.jpg", 31);
        var child = add(directory(Path.Combine("a2", "하위")), "3.jpg", 11);
        try
        {
            SetCheckBox(w.ShufflePhotos, false);
            SetCheckBox(w.ShuffleSlides, false);
            SetCheckBox(w.WrapNavigation, false);
            await Until(() => !ViewerSettings.Load(out _).LoopFolder, "Turning off wrapping in settings survives a reload");
            await w.Execute("Sort:Name");
            await w.OpenAsync(two);
            Check(w.FolderSteps.IsVisible, "Single photo exposes adjacent folder actions");
            w.ReadModifiers = static () => ModifierKeys.Control;
            Press(w, Key.Right);
            w.ReadModifiers = static () => ModifierKeys.None;
            await Until(() => showing(twin) && w.Picture.Source != null, "Ctrl+Right from Explorer single-photo open");
            Check(showing(twin), "Single photo to next sibling folder");
            directory("a3");
            await w.Execute("NextFolder");
            Check(showing(end), "Skip empty siblings in natural order");
            await w.Execute("NextFolder");
            Check(showing(end), "Stay at last folder when wrapping is disabled");
            SetCheckBox(w.WrapNavigation, true);
            await w.Execute("NextFolder");
            Check(showing(one), "Sibling wrap follows folder loop preference");
            await w.Execute("PreviousFolder");
            Check(showing(end), "Reverse wrap to last sibling");
            SetCheckBox(w.WrapNavigation, false);
            await w.OpenItemsAsync([a2, a1, a2 + Path.DirectorySeparatorChar]);
            Check(items().SequenceEqual([one, two, ten, twin, movie]) && w.FolderList.Items.Count == 2,
                "Duplicate folders collapsed, natural root order, files grouped");
            await w.Execute("Next");
            await w.OpenItemsAsync([a10, a1], append: true);
            Check(showing(two) && items().SequenceEqual([one, two, ten, twin, movie, end]), "Append preserves current photo and avoids duplicates");
            await Capture(w, "folders-multiple");
            await w.Execute("Next");
            Press(w, Key.Right);
            await Until(() => showing(twin) && w.Picture.Source != null, "a1 to a2 via Right");
            Press(w, Key.Left);
            await Until(() => showing(ten) && w.Picture.Source != null, "a2 to a1 via Left");
            Check(true, "Cross folder boundary in both directions");
            await w.Execute("NextFolder");
            Check(showing(twin), "Jump to first item in a2");
            await w.Execute("PreviousFolder");
            Check(showing(one), "Jump to first item in a1");
            await w.Execute("Sort:NameDescending");
            Check(showing(one) && items().SequenceEqual([ten, two, one, movie, twin, end]), "Reverse names retain root order");
            await w.Execute("Sort:Newest");
            Check(showing(one) && items().SequenceEqual([two, ten, one, twin, movie, end]), "Newest inside each folder");
            await Until(() => ViewerSettings.Load(out _).Sort == MediaSort.Newest, "Wait for sort preference save");
            Check(ViewerSettings.Load(out _).Sort == MediaSort.Newest, "Sort persists");
            await w.Execute("Sort:Oldest");
            Check(showing(one) && items().SequenceEqual([one, ten, two, movie, twin, end]), "Oldest inside each folder");
            await w.Execute("NextFolder");
            await Until(() => showing(movie) && w.Playback.Session?.VoutCount > 0, "Start second folder movie");
            var session = w.Playback.Session;
            await w.Execute("Sort:Smallest");
            Check(showing(movie) && w.Playback.Session == session && items()[4] == movie, "Smallest first leaves video session intact");
            await w.Execute("Sort:Biggest");
            Check(showing(movie) && w.Playback.Session == session && items()[3] == movie, "Largest first leaves video session intact");
            await w.Execute("Sort:Name");
            w.FolderList.SelectedIndex = 1;
            await w.Execute("FolderUp");
            Check(w.FolderList.SelectedIndex == 0 && showing(movie) && w.Playback.Session == session && items()[0] == twin,
                "Move active folder up without restarting video");
            await w.Execute("FolderDown");
            Check(items()[0] == one && showing(movie), "Move active folder down");
            w.FolderList.SelectedIndex = 2;
            await w.Execute("FolderJump");
            Check(showing(end), "Selected folder jump");
            await w.Execute("FolderRemove");
            Check(w.FolderList.Items.Count == 2 && showing(one) && File.Exists(end), "Remove active folder without deleting files");
            await w.OpenItemsAsync([a1, a2, a10]);
            SetCheckBox(w.IncludeChildren, true);
            await Until(() => items().Contains(child), "Recursive checkbox");
            Check(items().SequenceEqual([one, two, ten, twin, movie, child, end]), "Child before next root");
            string extra = add(a2, "22.jpg", 8);
            await Until(() => items().Contains(extra), "Watch noncurrent folder");
            File.Delete(extra);
            await Until(() => !items().Contains(extra), "Watch removal in noncurrent folder");
            Check(showing(one), "Other folders refresh without moving current file");
            SetCheckBox(w.IncludeChildren, false);
            await Until(() => !items().Contains(child), "Disable recursion");
            await w.Execute("Last");
            Check(showing(end) && !w.NextButton.IsEnabled, "No wrap at final root when disabled");
            SetCheckBox(w.WrapNavigation, true);
            await w.Execute("Next");
            Check(showing(one), "Wrap after final folder");
            SetCheckBox(w.WrapNavigation, false);
            w.SlideSeconds.Text = "1";
            SetCheckBox(w.PicturesOnly, true);
            await w.Execute("NextFolder");
            await w.Execute("Slide");
            await Until(() => showing(end) && w.Picture.Source != null, "Skip a2 video and show a10 photo", 2800);
            await w.Execute("Slide");
            Check(showing(end), "Grouped photo slideshow crosses to next folder");
            var pending = w.OpenItemsAsync([a1, a2, a10]);
            await w.OpenAsync(two);
            await pending;
            Check(w.FileTitle.Text == "2.jpg" && items().SequenceEqual([one, two, ten]), "New open supersedes queued multi-folder scan");
            await w.OpenItemsAsync([directory("empty")]);
            Check(items().SequenceEqual([one, two, ten]), "Empty folder leaves current list untouched");
            await w.OpenAsync(root.FullName);
            await Task.Delay(140);
            Check(w.LibraryPanel.IsVisible && items().SequenceEqual([one, two, ten]), "Parent with only subfolders offers recursion and preserves selection");
            SetCheckBox(w.IncludeChildren, true);
            await Until(() => items().SequenceEqual([one, two, ten, twin, movie, child, end]), "Read requested parent from recursion prompt");
            Check(showing(one), "Browse selected parent from first child");
            await w.Execute("HidePanel");
            await w.OpenAsync(two);
            await w.OpenItemsAsync([a1, a2, a10]);
            await w.Execute("Library");
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            await Capture(w, "folders-compact");
            Check(w.LibraryButton.IsVisible && w.FileTitle.ActualWidth > 20 && w.FolderList.ActualWidth > 160, "Compact folder panel");
        }
        finally
        {
            if (w.SlideButton.Content.ToString() == "슬라이드쇼 중지") await w.Execute("Slide");
            w.SlideSeconds.Text = "5";
            SetCheckBox(w.PicturesOnly, false);
            SetCheckBox(w.WrapNavigation, wrap);
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
            await w.Execute("Sort:Name");
            root.Delete(true);
        }
    }
}
