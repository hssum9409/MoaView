using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.App;
using Viewer.Core;
using Microsoft.Win32;

namespace Viewer.Smoke;

internal static partial class Program
{
    // This check only queries the actual shell. No buttons that change state
    // or launch Settings are invoked. All write tests below use a private key.
    private static async Task VerifyAssociationStatus(MainWindow w)
    {
        w.Associations = FileAssociations.CurrentUser();
        var registration = w.Associations.Read();
        var defaults = FileAssociations.Formats.Where(e => w.Associations.DefaultFor(e).IsMoaView).ToArray();
        await w.Execute("Settings");
        await w.Execute("Associations");
        Check(w.AssociationDefaults.Text == $"등록 {registration.Extensions.Length}개   ·   기본 {defaults.Length}개",
            "Panel reflects current Windows file handlers");
        Console.WriteLine($"Current folder: {Path.GetFileName(Path.GetDirectoryName(registration.Executable))}");
        Console.WriteLine("Effective MoaView defaults: " + string.Join(", ", defaults));
        int matching = defaults.Count(ext => string.Equals(w.Associations.DefaultFor(ext).Executable,
            registration.Executable, StringComparison.OrdinalIgnoreCase));
        Console.WriteLine($"Default executable matches the registered path for {matching}/{defaults.Length} extensions.");
        int changes = w.Associations.CheckMigration(registration);
        Console.WriteLine($"Read-only upgrade preflight: {changes} changed values, no conflicts, nothing written.");
        await Capture(w, "0.7.0/associations-readonly");
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, out IntPtr large, out IntPtr small, uint count);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    private static void CheckFileIcons(string executable, Func<string, string, string?> read)
    {
        string library = Path.Combine(Path.GetDirectoryName(executable)!, "MoaFileIcons.dll");
        HashSet<int> resources = [];
        HashSet<string> largePixels = [], smallPixels = [];
        Dictionary<int, int[]> marks = [];
        foreach (string ext in FileAssociations.Formats)
        {
            int id = FileAssociations.IconId(ext);
            if (!resources.Add(id) || read(@"Software\Classes\MoaView" + ext + @"\DefaultIcon", "") != $"\"{library}\",-{id}")
                throw new Exception($"Wrong file icon registration: {ext}");
            var count = ExtractIconEx(library, -id, out var large, out var small, 1);
            try
            {
                if (count == 0 || large == IntPtr.Zero || small == IntPtr.Zero)
                    throw new Exception($"Windows cannot extract both icon sizes: {ext}");
                foreach (var (handle, pixels) in new[] { (large, largePixels), (small, smallPixels) })
                {
                    var bitmap = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty,
                        System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                    var image = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
                    int size = image.PixelWidth;
                    var argb = new int[size * image.PixelHeight];
                    image.CopyPixels(argb, size * 4, 0);
                    // All formats share the mint background and dark mountain/sun.
                    // Only the extension below the mark may differ.
                    var top = argb.AsSpan(0, size * (image.PixelHeight * 55 / 100));
                    if (!marks.TryGetValue(size, out var mark)) marks[size] = mark = top.ToArray();
                    if (!top.SequenceEqual(mark) || !top.Contains(unchecked((int)0xff92e8c0)) ||
                        !top.Contains(unchecked((int)0xff152d28)))
                        throw new Exception($"Unexpected MoaView mark or palette in {size}px icon: {ext}");
                    if (!pixels.Add(Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes(argb.AsSpan()))))
                        throw new Exception($"Duplicate {size}px icon: {ext}");
                }
            }
            finally
            {
                if (large != IntPtr.Zero) DestroyIcon(large);
                if (small != IntPtr.Zero) DestroyIcon(small);
            }
        }
        Check(largePixels.Count == FileAssociations.Formats.Length && smallPixels.Count == largePixels.Count,
            $"Windows extracts the same MoaView mark and distinct labels at both sizes for all {largePixels.Count} formats");
        Check(read(FileAssociations.Applications + @"\DefaultIcon", "") == $"\"{executable}\",0" &&
            read(FileAssociations.Capabilities, "ApplicationIcon") == $"\"{executable}\",0", "Application branding is unchanged");
    }

    private static async Task VerifyAssociations(MainWindow w)
    {
        string sandbox = @"Software\MoaView-QA-" + Guid.NewGuid().ToString("N");
        string relocated = Directory.CreateDirectory(Path.Combine(Reports, "등록 이동 " + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            using var user = Registry.CurrentUser.CreateSubKey(sandbox);
            string app = Path.Combine(AppContext.BaseDirectory, "MoaView.exe");
            int notices = 0;
            int settingsOpened = 0;
            var defaults = new HashSet<string>();
            ShellDefault Resolve(string ext) => defaults.Contains(ext)
                ? new(ext == ".png" ? @"Applications\MoaView.exe" : FileAssociations.ProgId(ext), null)
                : new("Other", null);
            w.Associations = new FileAssociations(user, app, () => notices++, Resolve, new Version(0, 5, 0, 0))
            {
                ShowSettings = registered => { if (registered) settingsOpened++; }
            };
            await w.Execute("Settings");
            await w.Execute("Associations");
            await Task.Delay(120);
            var panel = Require<FrameworkElement>(w, "AssociationPanel");
            Check(panel.IsVisible, "File association panel opens from settings");
            Check(w.PictureTypes.Children.Count == 16 && w.MovieTypes.Children.Count == 11 &&
                w.RawTypes.Children.Count == FileAssociations.Raw.Length && w.RawTypes.Children.Count >= 45 &&
                w.AudioTypes.Children.Count == 10 &&
                w.AudioTypes.Children.OfType<CheckBox>().Select(box => box.Content as string)
                    .SequenceEqual(MusicQueue.Formats.Split(';').Select(pattern => pattern[1..])) &&
                FileAssociations.Audio.All(ext => MediaLibrary.Classify("track" + ext) == MediaKind.Audio) &&
                w.EbookTypes.Children.Count == FileAssociations.Ebooks.Length &&
                FileAssociations.Ebooks.SequenceEqual([".epub", ".pdf"]) &&
                !FileAssociations.Formats.Contains(".zip", StringComparer.OrdinalIgnoreCase) &&
                !w.RegisterTypes.IsEnabled,
                "Every supported extension present with no automatic registration");
            string? read(string path, string value)
            {
                using var key = user.OpenSubKey(path);
                return key?.GetValue(value) as string;
            }
            const string mp3Key = @"Software\Classes\.mp3";
            const string mp3Command = @"Software\Classes\MoaView.mp3\shell\open\command";
            using (var key = user.CreateSubKey(mp3Key)) key.SetValue("", "Existing.Player");
            const string jpgKey = @"Software\Classes\.jpg";
            const string jpgOpen = jpgKey + @"\OpenWithProgids";
            const string jpgCommand = @"Software\Classes\MoaView.jpg\shell\open\command";
            const string types = FileAssociations.Capabilities + @"\FileAssociations";
            using (var key = user.CreateSubKey(jpgKey)) key.SetValue("", "Original.Image");
            using (var key = user.CreateSubKey(jpgOpen)) key.SetValue("Original.Image", "");
            using (var key = user.CreateSubKey(@"Software\Classes\.heic\OpenWithProgids")) { }
            await w.Execute("PictureTypes");
            var jpg = w.PictureTypes.Children.OfType<CheckBox>().Single(c => c.Content as string == ".jpg");
            SetCheckBox(jpg, false);
            Check(w.RegisterTypes.Content.ToString()!.Contains("15"), "Individual opt-out");
            SetCheckBox(jpg, true);
            w.RegisterTypes.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, w.RegisterTypes));
            Check(notices == 1 && w.Associations.Read().Extensions.Length == 16 &&
                read(jpgCommand, "") == $"\"{app}\" \"%1\"" && read(types, ".mp4") == null &&
                read(types, ".epub") == null && read(types, ".pdf") == null &&
                FileAssociations.Audio.All(ext => read(types, ext) == null) &&
                read(jpgOpen, "MoaView.jpg") == "" && read(jpgKey, "") == "Original.Image",
                "Bulk pictures use quoted commands and preserve file defaults");
            Check(w.FindName("AssociationDefaults") is TextBlock summary &&
                summary.Text.Contains("등록 16개") && summary.Text.Contains("기본 0개"),
                "Open With registration is distinguished from the real Windows default");
            Check(w.FindName("LinkNewVersions") is CheckBox { IsChecked: false },
                "New version path changes require an explicit opt-in");
            using (var key = user.CreateSubKey(FileAssociations.Capabilities))
                key.SetValue("ApplicationDescription", "사진과 동영상을 한 창에서 탐색하고 재생합니다.");
            defaults.UnionWith([".jpg", ".png"]);
            await w.Execute("MovieTypes");
            await w.Execute("RefreshTypes");
            Check(w.AssociationDefaults.Text.Contains("기본 2개") && w.RegisterTypes.Content.ToString()!.Contains("27") &&
                  System.Windows.Automation.AutomationProperties.GetItemStatus(jpg) == "Windows 기본 앱",
                "Refresh reads ProgID and Applications defaults without losing pending checks");
            var mp3 = w.AudioTypes.Children.OfType<CheckBox>().Single(c => c.Content as string == ".mp3");
            SetCheckBox(mp3, true);
            Check(w.AudioTypesLabel.Text == "오디오  1 / 10" && w.RegisterTypes.Content.ToString()!.Contains("28"),
                "Selecting only MP3 adds one audio type");
            await w.Execute("AudioTypes");
            Check(w.AudioTypesLabel.Text == "오디오  10 / 10" && w.AudioTypesButton.Content as string == "오디오 해제" &&
                w.AudioTypes.Children.OfType<CheckBox>().All(c => c.IsChecked == true) &&
                w.RegisterTypes.Content.ToString()!.Contains("37"), "Complete a partial audio selection");
            await w.Execute("AudioTypes");
            Check(w.AudioTypes.Children.OfType<CheckBox>().All(c => c.IsChecked == false) &&
                w.RegisterTypes.Content.ToString()!.Contains("27"), "Deselect audio without removing photos or movies");
            await w.Execute("AudioTypes");
            defaults.Add(".mp3");
            await w.Execute("RefreshTypes");
            Check(w.AssociationDefaults.Text.Contains("기본 3개") &&
                System.Windows.Automation.AutomationProperties.GetItemStatus(mp3) == "Windows 기본 앱",
                "Windows MP3 default is independent from pending registration");
            w.AudioTypes.BringIntoView();
            await Task.Delay(150);
            await Capture(w, "audio-updates/associations");
            await w.Execute("RawTypes");
            Check(w.RawTypes.Children.OfType<CheckBox>().All(box => box.IsChecked == true) &&
                w.EbookTypes.Children.OfType<CheckBox>().All(box => box.IsChecked == false) &&
                w.RegisterTypes.Content.ToString()!.Contains((FileAssociations.Formats.Length - FileAssociations.Ebooks.Length).ToString()),
                "RAW bulk control and count are independent of ordinary pictures, movies and ebooks");
            ((FrameworkElement)w.RawTypes.Children[w.RawTypes.Children.Count - 1]).BringIntoView();
            await Task.Delay(150);
            await Capture(w, "0.7.0/raw-types");
            await w.Execute("EbookTypes");
            Check(w.EbookTypes.Children.OfType<CheckBox>().All(box => box.IsChecked == true) &&
                w.EbookTypesLabel.Text == $"전자책  {FileAssociations.Ebooks.Length} / {FileAssociations.Ebooks.Length}" &&
                w.RegisterTypes.Content.ToString()!.Contains(FileAssociations.Formats.Length.ToString()),
                "Ebook bulk control selects EPUB and PDF independently");
            await w.Execute("EbookTypes");
            Check(w.EbookTypes.Children.OfType<CheckBox>().All(box => box.IsChecked == false),
                "Ebook bulk control can clear EPUB and PDF");
            var epub = w.EbookTypes.Children.OfType<CheckBox>().Single(c => c.Content as string == ".epub");
            SetCheckBox(epub, true);
            Check(w.EbookTypesLabel.Text == $"전자책  1 / {FileAssociations.Ebooks.Length}" &&
                w.RegisterTypes.Content.ToString()!.Contains((FileAssociations.Formats.Length - 1).ToString()),
                "Individual ebook selection updates count");
            await w.Execute("EbookTypes");
            await w.Execute("DefaultApps");
            Check(settingsOpened == 1 && w.Associations.Read().Extensions.Length == FileAssociations.Formats.Length,
                "One action registers candidates then opens the app-specific Windows settings target");
            await Capture(w, "file-associations");
            Check(w.RegisterTypes.TranslatePoint(new Point(0, w.RegisterTypes.ActualHeight), w.Root).Y < w.Root.ActualHeight
                && w.RegisterTypes.IsVisible, "Registration action remains in view");
            Check(w.Associations.Read().Extensions.Length == FileAssociations.Formats.Length && FileAssociations.Formats.All(ext =>
                read(types, ext) == FileAssociations.ProgId(ext) &&
                read(FileAssociations.Applications + @"\SupportedTypes", ext) == "" &&
                read(@"Software\Classes\" + ext + @"\OpenWithProgids", FileAssociations.ProgId(ext)) == ""),
                $"All {FileAssociations.Formats.Length} registered in Open With, SupportedTypes and Capabilities");
            Check(read(FileAssociations.RegisteredApps, "MoaView") == FileAssociations.Capabilities &&
                read(FileAssociations.Applications + @"\shell\open\command", "") == $"\"{app}\" \"%1\"" &&
                read(@"Software\Classes\MoaView.epub", "") == "EPUB 전자책" &&
                read(@"Software\Classes\MoaView.pdf", "") == "PDF 전자책",
                "Current-user application registration");
            Check(read(mp3Command, "") == $"\"{app}\" \"%1\"" && read(mp3Key, "") == "Existing.Player" &&
                FileAssociations.Audio.All(ext => read(@"Software\Classes\MoaView" + ext, "") ==
                    $"{ext[1..].ToUpperInvariant()} 오디오") &&
                read(FileAssociations.Capabilities, "ApplicationDescription")!.Contains("오디오"),
                "Upgrade the legacy description and register audio without changing the Windows default");
            CheckFileIcons(app, read);
            await w.Execute("ClearTypes");
            Check(w.RegisterTypes.Content as string == "모든 등록 해제", "Explicit unregister action");
            await w.Execute("SelectAllTypes");
            await w.Execute("RegisterTypes");
            Check(notices == 3 && w.Associations.Read().Extensions.Length == FileAssociations.Formats.Length, "Idempotent full registration");
            var moved = Path.Combine(relocated, "MoaView.exe");
            File.Copy(app, moved);
            var other = new FileAssociations(user, moved, () => notices++);
            const string pdfIcon = @"Software\Classes\MoaView.pdf\DefaultIcon";
            const string jpgIcon = @"Software\Classes\MoaView.jpg\DefaultIcon";
            const string pngIcon = @"Software\Classes\MoaView.png\DefaultIcon";
            string stock = $"\"{app}\",0";
            using (var key = user.CreateSubKey(pdfIcon)) key.SetValue("", stock);
            using (var key = user.CreateSubKey(jpgIcon)) key.SetValue("", "Custom.ico");
            using (var key = user.CreateSubKey(pngIcon)) key.SetValue("", stock);
            Check(!other.RefreshFileIcons(libraryReplaced: true) && read(pdfIcon, "") == stock && notices == 3, "A different installation cannot take over legacy icons");
            using (var key = user.CreateSubKey(jpgCommand)) key.SetValue("", "Foreign");
            using (var key = user.CreateSubKey(jpgIcon)) key.SetValue("", stock);
            Check(w.Associations.RefreshFileIcons() && read(pdfIcon, "") == FileAssociations.FileIcon(app, ".pdf") &&
                read(pngIcon, "") == FileAssociations.FileIcon(app, ".png") && read(jpgIcon, "") == stock &&
                read(jpgCommand, "") == "Foreign" && read(jpgKey, "") == "Original.Image",
                "An in-place upgrade migrates only stock icons with matching commands");
            using (var key = user.CreateSubKey(jpgIcon)) key.SetValue("", "Custom.ico");
            using (var key = user.CreateSubKey(jpgCommand)) key.SetValue("", $"\"{app}\" \"%1\"");
            Check(!w.Associations.RefreshFileIcons() && read(jpgIcon, "") == "Custom.ico" && notices == 4,
                "Repeat icon refresh leaves a custom icon untouched and does not notify the shell");
            Check(!w.Associations.RefreshFileIcons(libraryReplaced: true) && notices == 5 &&
                read(jpgIcon, "") == "Custom.ico" && read(pdfIcon, "") == FileAssociations.FileIcon(app, ".pdf"),
                "Replacing the icon library refreshes Explorer once without rewriting registrations");
            try { other.Apply([".jpg"]); throw new Exception("Overwrote a custom icon"); }
            catch (InvalidOperationException) { }
            using (var key = user.CreateSubKey(jpgIcon)) key.SetValue("", stock);
            using (var key = user.CreateSubKey(pdfIcon)) key.SetValue("", stock);
            other.Apply([".jpg", ".mp4"]);
            Check(read(jpgIcon, "") == FileAssociations.FileIcon(moved, ".jpg") && read(pdfIcon, "") == null,
                "Move and removal accept the previous version's stock icon");
            Check(read(mp3Key, "") == "Existing.Player" && read(mp3Command, "") == null &&
                FileAssociations.Audio.All(ext => read(types, ext) == null),
                "Removing audio leaves the original player in place");
            Check(other.Read().Extensions.Length == 2 && read(jpgCommand, "") == $"\"{moved}\" \"%1\"" &&
                read(types, ".heic") == null && read(types, ".mp4") == "MoaView.mp4",
                "Move installation and narrow registration without orphaned commands");
            using (var foreign = user.CreateSubKey(@"Software\Classes\MoaView.mov"))
                foreign.SetValue("", "Foreign");
            try { other.Apply([".jpg", ".mov"]); throw new Exception("Overwrote foreign association"); }
            catch (InvalidOperationException) { }
            Check(read(types, ".mp4") == "MoaView.mp4" && read(@"Software\Classes\MoaView.mov", "") == "Foreign",
                "Conflict aborts entire selection before mutation");
            try { other.Apply([".txt"]); throw new Exception("Unsupported extension allowed"); }
            catch (ArgumentException) { }
            try { other.Apply([".zip"]); throw new Exception("Generic ZIP allowed"); }
            catch (ArgumentException) { }
            other.Apply([]);
            using var originallyEmpty = user.OpenSubKey(@"Software\Classes\.heic\OpenWithProgids");
            using var newKey = user.OpenSubKey(@"Software\Classes\.mp4");
            Check(other.Read().Executable == null && read(jpgCommand, "") == null && read(jpgOpen, "MoaView.jpg") == null &&
                read(jpgKey, "") == "Original.Image" && read(jpgOpen, "Original.Image") == "" &&
                originallyEmpty != null && newKey == null && read(FileAssociations.RegisteredApps, "MoaView") == null,
                "Unregistration keeps foreign values and originally empty keys");

            string[] original = [".jpg", ".png", ".mp4"];
            w.Associations.Apply(original);
            var next = new FileAssociations(user, moved, () => notices++, Resolve, new Version(0, 7, 0, 0));
            Check(!next.FollowNewVersion() && next.Read().Executable == app, "No automatic takeover of a legacy or opted-out registration");
            w.Associations = next;
            await w.Execute("HidePanel");
            await w.Execute("Associations");
            Check(w.RegisterTypes.Content.ToString()!.Contains("이전") && w.LinkNewVersions.IsChecked == false,
                "Relocated copy offers migration without selecting extra formats");
            SetCheckBox(w.LinkNewVersions, true);
            await w.Execute("RegisterTypes");
            Check(next.Read().FollowFrom == new Version(0, 7, 0, 0) && next.Read().Executable == moved &&
                  next.Read().Extensions.Order().SequenceEqual(original.Order()) && read(types, ".jpg") == "MoaView.jpg" &&
                  read(jpgCommand, "") == $"\"{moved}\" \"%1\"" && read(jpgKey, "") == "Original.Image",
                "Opting in migrates the same extension list and open commands, never default choices");
            await Capture(w, "0.7.0/associations-upgrade");
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            await Capture(w, "0.7.0/associations-minimum");
            Check(w.PanelScroll.ViewportHeight > 60 && w.DefaultAppsButton.IsVisible &&
                w.DefaultAppsButton.TranslatePoint(new Point(0, w.DefaultAppsButton.ActualHeight), w.Root).Y <= w.Root.ActualHeight,
                "Default app actions and scrollable extension list fit at minimum size");
            var same = new FileAssociations(user, app, () => notices++, Resolve, new Version(0, 7, 0, 0));
            var newer = new FileAssociations(user, app, () => notices++, Resolve, new Version(0, 8, 0, 0));
            Check(!same.FollowNewVersion() && next.Read().Executable == moved, "Same version at another path does not steal links");
            using (var changed = user.CreateSubKey(jpgCommand)) changed.SetValue("", "Foreign");
            try { newer.FollowNewVersion(); throw new Exception("Overwrote an altered registration on upgrade"); }
            catch (InvalidOperationException) { }
            Check(next.Read().Executable == moved && read(jpgCommand, "") == "Foreign",
                "Automatic updates reject foreign commands before writing");
            using (var own = user.CreateSubKey(jpgCommand)) own.SetValue("", $"\"{moved}\" \"%1\"");
            File.Delete(moved);
            Check(newer.FollowNewVersion() && newer.Read().Executable == app &&
                  newer.Read().Extensions.Order().SequenceEqual(original.Order()) && newer.Read().FollowFrom == new Version(0, 8, 0, 0) &&
                  read(jpgCommand, "") == $"\"{app}\" \"%1\"" && read(types, ".png") == "MoaView.png" &&
                  read(FileAssociations.Applications + @"\shell\open\command", "") == $"\"{app}\" \"%1\"",
                "Newer release follows opt-in even when the former folder is gone");
            File.Copy(app, moved);
            Check(!next.FollowNewVersion() && !newer.FollowNewVersion() && newer.Read().Executable == app,
                "No repeated writes or automatic downgrade");
            newer.Apply(original, false);
            var future = new FileAssociations(user, moved, () => notices++, Resolve, new Version(1, 0, 0, 0));
            Check(!future.FollowNewVersion() && newer.Read().FollowFrom == null, "Opting out prevents later migrations");
            newer.Apply([]);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(sandbox, false);
            Directory.Delete(relocated, true);
        }
    }
}
