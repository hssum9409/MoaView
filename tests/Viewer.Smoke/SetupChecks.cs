using System.Security.Cryptography;
using Microsoft.Win32;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static async Task VerifyInstalledUi(MainWindow w)
    {
        Check(PlaybackComponents.PublicBuild && AppStorage.Installed && !Directory.Exists(ViewerSettings.DataPath),
            "Clean installed profile, no settings created by setup");
        await Until(() => w.ChangePlayback.IsEnabled && w.ChangePlayback.Content != null, "Settings ready");
        await w.Execute("Settings");
        await Until(() => w.UpdateOptions.IsVisible && w.AutoUpdateCheck.IsVisible, "Installed settings panel visible");
        Check(w.AutoUpdateCheck.IsChecked == false && w.AutoInstallUpdate.IsEnabled == false,
            "Silent non-interactive setup leaves checks and automatic installation disabled");
        Check(!w.InstallUpdate.IsVisible && w.CheckUpdate.IsEnabled, "No unsolicited download");
        Check(w.OpenData.ToolTip as string == ViewerSettings.DataPath, "Installed settings panel uses the installed profile");
        w.UpdateOptions.BringIntoView();
        await Capture(w, "0.8.0/installed-settings");
        await w.Execute("Associations");
        Check(!w.LinkNewVersions.IsVisible, "Installed viewer does not follow new portable versions");
        await w.Execute("Escape");
        await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "03.avif"));
        Check(w.Picture.Source != null && !w.ErrorView.IsVisible, "Installed AVIF decode host opens a photo");
        Check(!Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Data")), "No profile written into installed program files");
    }

    private static async Task VerifyBackgroundMedia(MainWindow w)
    {
        Check(AppStorage.Installed && PlaybackComponents.PublicBuild, "Background monitor in installed viewer");
        await w.Execute("Settings");
        await Until(() => w.PlaybackProgress.IsVisible && !w.ChangePlayback.IsEnabled,
            "Only the installing worker owns the background download");
        Check(w.PlaybackStatus.Text.Contains("백그라운드"), "Settings reports background progress");
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (w.SetupNotice.Visibility != System.Windows.Visibility.Visible && started.Elapsed < TimeSpan.FromMinutes(16))
            await Task.Delay(150);
        Check(w.SetupNotice.IsVisible && w.SetupNoticeTitle.Text.Contains("완료") && w.SetupNoticeDetail.Text.Contains("다시"),
            "Background completion banner explains when the new engine takes effect");
        Check(w.ChangePlayback.IsEnabled && !w.PlaybackProgress.IsVisible && PlaybackComponents.Enabled,
            "Background installation finished and settings are interactive");
        await Capture(w, "0.8.0/background-notice");
    }

    private static int VerifySetupData()
    {
        string key = @"Software\MoaView-QA-" + Guid.NewGuid().ToString("N");
        var test = Directory.CreateTempSubdirectory("MoaSetup-");
        try
        {
            string source = test.CreateSubdirectory("구버전 portable").FullName;
            string data = Directory.CreateDirectory(Path.Combine(source, "Data")).FullName;
            string settings = Path.Combine(data, "settings.json");
            string library = Path.Combine(data, "library.sqlite");
            File.WriteAllText(settings, """{"LoopFolder":false,"Volume":17,"CheckForUpdates":true,"CompactControls":true,"Interval":13}""");
            File.WriteAllText(Path.Combine(data, "thumbs.sqlite"), "stale");
            File.WriteAllText(Path.Combine(data, "unexpected.dll"), "unknown");
            var profile = new LibraryStore(library);
            var file = new FileStamp(Path.Combine(source, "별점과 북마크.mp4"), 123, 456);
            profile.Mark(file.Path, new(5, true, true));
            profile.SaveList(new("이전한 목록", [source], true, MediaSort.Name, file, 1, 12));
            profile.SaveBookmark(new("중간", file, 23, 87));
            static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            string prior = Hash(library), priorSettings = Hash(settings);
            string destination = Path.Combine(test.FullName, "설치판");
            PortableImport.Copy(source, destination);
            var imported = new LibraryStore(Path.Combine(destination, "library.sqlite"));
            string importedSettings = Path.Combine(destination, "settings.json");
            var prefs = ViewerSettings.Load(importedSettings, out var warning);
            using (var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(importedSettings)))
                Check(prefs.LoopFolder && saved.RootElement.GetProperty("LoopFolder").GetBoolean() &&
                    saved.RootElement.GetProperty("LoopFolderDefaultApplied").GetBoolean(),
                    "Enable wrapping when importing an older portable profile");
            Check(warning == null && prefs is { Volume: 17, CompactControls: true, Interval: 13 } &&
                !File.ReadAllText(Path.Combine(destination, "settings.json")).Contains("CheckForUpdates") &&
                !File.Exists(Path.Combine(destination, "automatic-update-check")),
                "Imports portable settings without enabling network requests");
            Check(imported.Marks()[file.Path] == new FileMark(5, true, true) &&
                imported.Lists().Single().Name == "이전한 목록" && imported.Bookmarks(file.Path).Single().Start == 23,
                "Imports stars, favorites, hold, lists and bookmarks via SQLite backup");
            Check(Hash(library) == prior && Hash(settings) == priorSettings &&
                Directory.GetFiles(destination).Length == 2, "No changes to source, no cache or unknown DLL copied");
            try { PortableImport.Copy(data, destination); throw new Exception("Overwrote existing profile"); }
            catch (IOException) { }
            Check(imported.Marks().Count == 1, "Refuses to overwrite an installed profile");

            prefs.LoopFolder = false;
            File.WriteAllText(settings, System.Text.Json.JsonSerializer.Serialize(prefs));
            string optedOut = Path.Combine(test.FullName, "전환 후 포터블");
            PortableImport.Copy(data, optedOut);
            Check(!ViewerSettings.Load(Path.Combine(optedOut, "settings.json"), out _, persistUpgrade: true).LoopFolder,
                "Import preserves a wrap opt-out made after migration");

            string invalid = Path.Combine(test.FullName, "invalid");
            File.WriteAllText(settings, "{");
            try { PortableImport.Copy(data, invalid); throw new Exception("Imported invalid settings"); }
            catch (InvalidDataException) { }
            File.Delete(settings);
            File.WriteAllText(library, "corrupt");
            try { PortableImport.Copy(source, invalid); throw new Exception("Imported invalid library"); }
            catch (Microsoft.Data.Sqlite.SqliteException) { }
            catch (InvalidDataException) { }
            Check(!Directory.Exists(invalid) && !Directory.EnumerateDirectories(test.FullName, "*.import-*").Any(),
                "Invalid profiles are never partially applied");
            if (PlaybackComponents.PublicBuild && PlaybackComponents.Installed)
            {
                string media = test.CreateSubdirectory("media").FullName;
                Check(PlaybackComponents.Import(AppStorage.DataPath, media),
                    "Reused verified media packages without downloading");
                var folder = Directory.GetDirectories(Path.Combine(media, "Playback")).Single();
                Check(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count() == 163,
                    "Includes only 160 pinned files and three current bridges");
                File.WriteAllText(Path.Combine(folder, "vlc", "stale.dll"), "stale");
                try { PlaybackComponents.Import(media, invalid); throw new Exception("Imported unknown codec"); }
                catch (InvalidDataException) { }
                Check(!Directory.Exists(invalid), "Rejects unlisted media DLLs");
            }

            using var user = Registry.CurrentUser.CreateSubKey(key);
            string portable = Path.Combine(source, "MoaView.exe");
            string installed = Path.Combine(destination, "MoaView.exe");
            File.WriteAllText(portable, "test");
            File.WriteAllText(installed, "test");
            var old = new FileAssociations(user, portable, () => { }, version: new Version(0, 7, 1));
            var current = new FileAssociations(user, installed, () => { }, version: new Version(0, 8, 0));
            var future = new FileAssociations(user, portable, () => { }, version: new Version(1, 0, 0));
            old.Apply([".jpg", ".mp4"], true);
            current.RegisterInstallation(false, []);
            Check(current.Read().Executable == portable && !current.RemoveInstallation(), "No silent takeover or foreign uninstall");
            try { current.RegisterInstallation(false, [".png"]); throw new Exception("Registration implicitly migrated"); }
            catch (InvalidOperationException) { }
            Check(current.Read().Executable == portable, "Adding a group cannot silently migrate a different profile");
            current.RegisterInstallation(true, []);
            Check(current.Read() is { Extensions.Length: 2, FollowFrom: null } &&
                current.Read().Executable == installed && !future.FollowNewVersion(), "Migrates only selected formats to stable path");
            old.Apply([".jpg", ".mp4"], true);
            current.RegisterInstallation(true, [".avif", ".nef"]);
            Check(current.Read() is { FollowFrom: null } merged && merged.Executable == installed &&
                merged.Extensions.ToHashSet().SetEquals([".jpg", ".mp4", ".avif", ".nef"]),
                "A single import keeps the previous list and adds only the two checked extensions");
            try { current.RegisterInstallation(false, [".invalid"]); throw new Exception("Accepted unknown extension"); }
            catch (ArgumentException) { }
            Check(current.Read().Extensions.Length == 4, "Rejects unknown additions without changing the imported list");
            current.RegisterInstallation(false, FileAssociations.Raw);
            Check(current.Read().Extensions.Length == 3 + FileAssociations.Raw.Length, "RAW opt-in preserves other selections");
            current.RegisterInstallation(false, [.. FileAssociations.Pictures, .. FileAssociations.Videos]);
            Check(current.Read().Extensions.Length == FileAssociations.Formats.Length -
                FileAssociations.Ebooks.Length - FileAssociations.Audio.Length &&
                !current.Read().Extensions.Intersect(FileAssociations.Ebooks.Concat(FileAssociations.Audio)).Any(),
                "Pictures, videos and RAW stay independent from optional ebooks and audio");
            try { current.RegisterInstallation(false, [".zip"]); throw new Exception("Accepted generic ZIP"); }
            catch (ArgumentException) { }
            Check(!current.Read().Extensions.Contains(".zip"), "Generic ZIP is never registered");
            current.RegisterInstallation(false, FileAssociations.Ebooks);
            var beforeAudio = current.Read().Extensions;
            Check(beforeAudio.Length == 87 && !beforeAudio.Intersect(FileAssociations.Audio).Any(),
                "An existing 87-format selection does not opt into audio on upgrade");
            current.RegisterInstallation(false, [".mp3"]);
            Check(current.Read().Extensions.ToHashSet().SetEquals(beforeAudio.Append(".mp3")),
                "The installer can add MP3 alone to an existing installation");
            current.RegisterInstallation(false, FileAssociations.Audio);
            Check(current.Read().Extensions.Length == FileAssociations.Formats.Length &&
                FileAssociations.Audio.All(current.Read().Extensions.Contains) &&
                current.Read().Extensions.Contains(".epub") && current.Read().Extensions.Contains(".pdf"),
                "All installer groups are additive");
            using (var custom = user.CreateSubKey(@"Software\Classes\MoaView.jpg\shell\open\command"))
                custom.SetValue("", "Other app");
            try { current.RemoveInstallation(); throw new Exception("Removed a changed registration"); }
            catch (InvalidOperationException) { }
            Check(current.Read().Extensions.Length == FileAssociations.Formats.Length, "Conflicting uninstall is atomic");
            using (var own = user.CreateSubKey(@"Software\Classes\MoaView.jpg\shell\open\command"))
                own.SetValue("", $"\"{installed}\" \"%1\"");
            Check(current.RemoveInstallation() && current.Read().Executable == null && !current.RemoveInstallation(),
                "Uninstall only removes this installation's registration");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
            test.Delete(true);
        }
    }

    private static async Task<int> VerifyUpdateFeed()
    {
        var stage = Directory.CreateTempSubdirectory("MoaFeed-");
        try
        {
            using var client = new ReleaseUpdates();
            var release = await client.CheckAsync(new Version(0, 0, 0), default);
            Check(release != null, "Public GitHub stable release available");
            Console.WriteLine(release!.Page);
            if (!release.CanInstall) return release.Version < new Version(0, 8, 0) ? 0 : 1;
            var path = await client.DownloadAsync(release, stage.FullName, new Progress<int>(), default);
            using var guard = release.OpenVerified(path);
            Console.WriteLine($"Verified setup {guard.Length} bytes SHA256 {Convert.ToHexString(SHA256.HashData(guard))}");
            Check(await client.CheckAsync(release.Version, default) == null, "No repeated install for current version");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { stage.Delete(true); }
    }
}
