using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static void Press(MainWindow w, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        w.RaiseEvent(e);
        if (!e.Handled) throw new InvalidOperationException("Key was not handled: " + key);
    }

    private static async Task VerifyLibrary(MainWindow w)
    {
        var root = Directory.CreateDirectory(Path.Combine(Reports, "파일 테스트 🏞 " + Guid.NewGuid().ToString("N")));
        string file(string name) => Path.Combine(root.FullName, name);
        string copy(string name, string source)
        {
            File.Copy(Path.Combine(Samples, source), file(name), true);
            return file(name);
        }
        try
        {
            var path = copy("사진 2.jpg", "reference.jpg");
            copy("사진 10.webp", "lossless.webp");
            await w.OpenAsync(path);
            Check(w.Picture.Source is BitmapSource { PixelWidth: 96 } && w.Counter.Text.Contains('2'), "Photo and two paths");
            await w.OpenAsync(Directory.CreateDirectory(file("비어 있음")).FullName);
            Check(w.Counter.Text.Contains('2') && w.NextButton.IsEnabled, "Empty folder preserves navigation");
            File.Move(path, file("사진 3.jpg"));
            await Until(() => w.FileTitle.Text == "사진 3.jpg" && w.ImageStats.Text.Contains("JPEG"), "Rename while viewing");
            Press(w, Key.Right);
            await Until(() => w.FileTitle.Text == "사진 10.webp" && w.ImageStats.Text.Contains("WebP"), "Key navigation");
            Press(w, Key.Left);
            await Until(() => w.FileTitle.Text == "사진 3.jpg" && w.ImageStats.Text.Contains("JPEG"), "Reverse key navigation");
            Press(w, Key.R);
            Check(Math.Abs(w.Paper.RenderTransform.Value.M11) < 0.001, "Rotated via keyboard");
            w.InfoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, w.InfoButton));
            w.UpdateLayout();
            Check(w.InfoPanel.IsVisible, "Button click routing " + w.SidePanel.Visibility + " / " + w.InfoPanel.Visibility);
            Press(w, Key.Escape);
            Check(!w.SidePanel.IsVisible, "Escape closes panel");
            copy("사진 3.jpg", "lossless.webp");
            await Until(() => w.ImageStats.Text.Contains("WebP"), "Replace with different content under same name");
            copy("사진 3.jpg", "ori1.jpg");
            await Until(() => w.Picture.Source is BitmapSource { PixelWidth: 96 } && w.ImageStats.Text.Contains("JPEG"), "Show original orientation");
            var old = FileStamp.Inspect(file("사진 3.jpg"));
            copy("사진 3.jpg", "ori6.jpg");
            File.SetLastWriteTimeUtc(old.Path, new DateTime(old.WriteTime, DateTimeKind.Utc));
            Check(FileStamp.Inspect(old.Path) == old, "Same name, size and timestamp");
            await Until(() => w.Picture.Source is BitmapSource { PixelWidth: 64, PixelHeight: 96 }, "Refresh identical stamp");
            File.Delete(file("사진 3.jpg"));
            await Until(() => w.FileTitle.Text == "사진 10.webp" && w.ImageStats.Text.Contains("WebP"), "Move after deletion");
            File.Delete(file("사진 10.webp"));
            await Until(() => w.ErrorView.IsVisible, "Deleted last file");
            copy("사진 5.png", "corners.png");
            await Until(() => w.FileTitle.Text == "사진 5.png" && w.ImageStats.Text.Contains("PNG"), "Repopulate after empty");
            Check(true, "Unicode names, rename, replace, delete and repopulate");
            await w.OpenAsync(copy("사진 6.mp4", "alpha.avif"));
            Check(w.ImageStats.Text.Contains("AVIF") && !w.Playback.Initialized, "AVIF image with misleading MP4 extension");
            var movie = copy("사진 7.avif", "silent.mp4");
            var probe = await MediaProbe.ReadAsync(FileStamp.Inspect(movie), CancellationToken.None);
            Check(probe.Kind == MediaKind.Video, "Video identified from header despite AVIF extension");
            await w.OpenAsync(movie);
            // Some Windows codecs reject an incorrect suffix even after the viewer identified the video.
            // The extended player must render the mislabeled file itself.
            if (PlaybackComponents.Windows)
            {
                await Until(() => w.Playback.Session?.VoutCount > 0 || w.ErrorView.IsVisible, "Windows video result");
                if (w.ErrorView.IsVisible)
                {
                    Check(w.ErrorText.Text.Contains("Windows") && w.ErrorText.Text.Contains("미디어"),
                        "Windows reports the codec limitation and suggests the media extension");
                    await w.OpenAsync(copy("사진 7.mp4", "silent.mp4"));
                }
            }
            await Until(() => w.Playback.Session?.VoutCount > 0, "MP4 video output");
            Check(w.MovieArea.IsVisible && !w.ErrorView.IsVisible, "Video is visible after opening MP4");
            var deep = Directory.CreateDirectory(Path.Combine(root.FullName, new string('한', 94), new string('글', 97)));
            var deepFile = Path.Combine(deep.FullName, "작은 사진 10.jpg");
            File.Copy(Path.Combine(Samples, "reference.jpg"), deepFile);
            await w.OpenAsync(deepFile);
            Check(deepFile.Length > 260 && w.ImageStats.Text.Contains("JPEG"), "Long local path and recovery from video");
            await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
        }
        finally { root.Delete(recursive: true); }

        var store = new ThumbnailStore();
        var stamp = FileStamp.Inspect(Path.Combine(Samples, "reference.jpg"));
        int version = store.Generation;
        var image = new Viewer.Core.Frame(new PictureInfo("Test", 2, 1), 2, 1, 0, [255, 0, 0, 255, 0, 255, 0, 255]);
        await Task.Run(() => store.Save(stamp, image, version));
        Check(store.Load(stamp, version)?.Pixels.SequenceEqual(image.Pixels) == true, "SQLite thumbnail roundtrip");
        store.Clear();
        store.Save(stamp, image, version);
        string database = Path.Combine(ViewerSettings.DataPath, "thumbs.sqlite");
        Check(!File.Exists(database), "Stale cache writes discarded after clear");
        File.WriteAllText(database, "invalid sqlite");
        Check(store.Load(stamp, store.Generation) == null, "Damaged cache discarded");
        store.Save(stamp, image, store.Generation);
        Check(store.Load(stamp, store.Generation)?.Pixels.SequenceEqual(image.Pixels) == true, "SQLite recovers");
        store.Clear();
        Press(w, Key.F2);
        await w.Execute("Bind:Rotate");
        Press(w, Key.Left);
        Check(w.SettingsMessage.Text.Contains("이미"), "Key conflict detected");
        await w.Execute("Bind:Rotate");
        Press(w, Key.Q);
        await Until(() => ViewerSettings.Load(out _).Keys.GetValueOrDefault("Rotate") == "Q", "Wait for shortcut save");
        var restored = ViewerSettings.Load(out var warning);
        Check(warning == null && restored.Keys.GetValueOrDefault("Rotate") == "Q", "Custom shortcut persisted");
        Check(w.RotateButton.ToolTip.ToString()!.Contains("(Q)"), "Custom key shown in tooltip");
        await w.Execute("ResetKeys");
        Check(w.RotateButton.ToolTip.ToString()!.Contains("(R)"), "Default tooltip restored");
        await w.Execute("HidePanel");
        Press(w, Key.R);
        Check(Math.Abs(w.Paper.RenderTransform.Value.M11) < 0.001, "Default keys restored");
        await Until(() => ViewerSettings.Load(out _).Keys.Count == 0, "Wait for reset keys to save");
        var config = Path.Combine(ViewerSettings.DataPath, "settings.json");
        var saved = File.ReadAllBytes(config);
        try
        {
            File.WriteAllText(config, """{"Keys":{"Rotate":"L","Info":"Shift+L"}}""");
            var previous = ViewerSettings.Load(out var previousWarning);
            Check(previousWarning == null && previous.Keys.GetValueOrDefault("Rotate") == "L" &&
                previous.Keys.GetValueOrDefault("Info") == "Shift+L" && previous.Keys.TryGetValue("Repeat", out string? repeat) &&
                repeat != "L" && repeat != "Shift+L", "Keep existing shortcuts when adding video repeat");
            File.WriteAllText(config, """{"Keys":{"Rotate":"S","Info":"OemComma","Mute":"OemOpenBrackets","Fit":"OemCloseBrackets"}}""");
            var migrated = ViewerSettings.Load(out _);
            Check(migrated.Keys.GetValueOrDefault("Rotate") == "S" && migrated.Keys.GetValueOrDefault("Info") == "OemComma" &&
                new[] { "RandomPhoto", "StepBack", "Faster", "Slower" }.All(migrated.Keys.ContainsKey) &&
                migrated.Keys.Values.Distinct().Count() == migrated.Keys.Count && migrated.AutoHdr && migrated.MonitorIcc,
                "Protect customized keys and initialize color options on upgrade");
            File.WriteAllText(config, "{");
            var clean = ViewerSettings.Load(out var recovery);
            Check(recovery != null && clean.Keys.Count == 0 && !clean.DiskCache && clean.StartMuted, "Damaged settings use safe defaults");
        }
        finally { File.WriteAllBytes(config, saved); }
    }
}
