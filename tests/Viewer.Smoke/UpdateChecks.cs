using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    // Serve the actual local installer over a fake GitHub transport. Never invoke it
    // from a UI test. The installer verifier exercises the same switches separately.
    private sealed class UpdateFixture
    {
        private readonly string _path, _setup;
        private readonly byte[] _metadata, _sums;
        internal bool Fresh { get; } = !Directory.Exists(AppStorage.DataPath);
        internal int Checks, Downloads;
        internal bool Stall, Offline;

        internal UpdateFixture(string path)
        {
            if (AppStorage.Installed || !PlaybackComponents.PublicBuild ||
                !File.Exists(Path.Combine(AppContext.BaseDirectory, "MoaView.UpdateTests")))
                throw new InvalidOperationException("Only run in the installer verifier's disposable portable copy.");
            _path = path;
            string version = FileVersionInfo.GetVersionInfo(path).ProductVersion!.Trim();
            string tag = "v" + version;
            _setup = $"MoaView-{version}-Setup-x64.exe";
            using var file = File.OpenRead(path);
            string digest = Convert.ToHexStringLower(SHA256.HashData(file));
            _sums = Encoding.ASCII.GetBytes($"{digest}  {_setup}\n");
            object Asset(string name, string hash, long size) => new
            {
                name, size, state = "uploaded", digest = "sha256:" + hash,
                browser_download_url = $"{ReleaseUpdates.Releases}/download/{tag}/{name}"
            };
            _metadata = JsonSerializer.SerializeToUtf8Bytes(new
            {
                tag_name = tag, draft = false, prerelease = false, html_url = $"{ReleaseUpdates.Releases}/tag/{tag}",
                assets = new[] { Asset(_setup, digest, file.Length), Asset("SHA256SUMS.txt",
                    Convert.ToHexStringLower(SHA256.HashData(_sums)), _sums.Length) }
            });
        }

        internal ReleaseUpdates CreateClient() => new(new Handler(this));
        private sealed class Handler(UpdateFixture fixture) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                var url = request.RequestUri!.AbsoluteUri;
                if (url == ReleaseUpdates.Latest)
                {
                    fixture.Checks++;
                    if (fixture.Offline) throw new HttpRequestException("Test offline");
                    return new(HttpStatusCode.OK) { Content = new ByteArrayContent(fixture._metadata) };
                }
                if (url.EndsWith("/SHA256SUMS.txt", StringComparison.Ordinal))
                    return new(HttpStatusCode.OK) { Content = new ByteArrayContent(fixture._sums) };
                if (!url.EndsWith("/" + fixture._setup, StringComparison.Ordinal)) throw new InvalidOperationException(url);
                fixture.Downloads++;
                if (fixture.Stall) await Task.Delay(Timeout.Infinite, token);
                return new(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(fixture._path)) };
            }
        }
    }

    private static async Task VerifyUpdateUi(MainWindow w, UpdateFixture feed, bool now)
    {
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        await Until(() => w.UpdateBanner.IsVisible && w.CheckUpdate.IsEnabled, "Startup update banner");
        Check(feed.Checks == 1 && feed.Downloads == 0 && w.UpdateAction.Content.ToString() == "지금 업데이트" &&
            w.AutoUpdateCheck.IsChecked == true && w.AutoInstallUpdate.IsChecked == false, "One check at startup, no implicit download");
        if (feed.Fresh) Check(!Directory.Exists(AppStorage.DataPath), "A version check leaves the portable folder pristine");
        await Capture(w, "audio-updates/update");
        w.Width = w.MinWidth;
        await Capture(w, "audio-updates/update-narrow");
        Check(w.UpdateAction.IsVisible && w.UpdateLater.IsVisible && w.UpdateDetail.ActualWidth > 250,
            "Both actions fit at minimum window width");
        Click(w.UpdateLater);
        w.Width = 1100;
        await w.Execute("Settings");
        await Until(() => w.UpdateOptions.IsVisible, "Settings opened");
        w.UpdateOptions.BringIntoView();
        Check(!w.UpdateBanner.IsVisible && w.InstallUpdate.IsVisible, "Later keeps the F2 offer");
        await Capture(w, "audio-updates/update-settings");
        SetCheckBox(w.AutoUpdateCheck, false);
        Check(!ReleaseUpdates.AutomaticCheck && !w.AutoInstallUpdate.IsEnabled, "Disable automatic checks");
        feed.Offline = true;
        SetCheckBox(w.AutoUpdateCheck, true);
        await Until(() => w.UpdateStatus.Text.Contains("확인하지 못") && w.CheckUpdate.IsEnabled, "Offline recovery");
        feed.Offline = false;
        Click(w.CheckUpdate);
        await Until(() => w.UpdateBanner.IsVisible, "Manual retry");
        Check(feed.Checks == 3, "Manual retry after offline failure");
        feed.Stall = true;
        Click(w.InstallUpdate);
        await Until(() => feed.Downloads == 1 && !w.ChangePlayback.IsEnabled, "Download");
        Click(w.UpdateAction);
        await Until(() => w.CheckUpdate.IsEnabled && w.UpdateStatus.Text.Contains("취소"), "Cancel download");
        Check(w.PendingUpdate == null && w.ChangePlayback.IsEnabled, "Cancelled download leaves viewer usable");
        feed.Stall = false;
        await w.OpenAsync(Path.Combine(Samples, "silent.mp4"));
        await Until(() => w.Playback.Session is { IsPlaying: true, Time: > 0 }, "Active film before update");
        var player = w.Playback.Session!;
        long previousTime = player.Time;
        SetCheckBox(w.AutoInstallUpdate, true);
        await Until(() => w.UpdateHeading.Text.Contains("준비 완료") || w.CheckUpdate.IsEnabled, "Downloaded and verified", 30000);
        if (w.CheckUpdate.IsEnabled) throw new InvalidOperationException(w.UpdateStatus.Text);
        await Until(() => w.Playback.Session is { IsPlaying: true } active && (active != player || active.Time > previousTime),
            "Playback continues through a verified download");
        Check(w.IsVisible && ReleaseUpdates.InstallOnExit && !w.ChangePlayback.IsEnabled && w.PendingUpdate == null,
            "Verified update waits for exit without interrupting playback");
        await Capture(w, "audio-updates/update-ready");
        var done = new TaskCompletionSource();
        w.Closed += (_, _) => done.TrySetResult();
        if (now)
        {
            using (var other = new Mutex(false, AppStorage.RunningMutex))
            {
                Click(w.UpdateAction);
                Check(w.IsVisible && w.UpdateDetail.Text.Contains("다른 모아뷰") && w.PendingUpdate == null,
                    "Another running copy prevents a premature close");
            }
            SetCheckBox(w.AutoInstallUpdate, false);
            Check(!ReleaseUpdates.InstallOnExit && w.ChangePlayback.IsEnabled && w.CheckUpdate.IsEnabled,
                "Opt-out discards staged update before exit");
            Click(w.UpdateAction);
        }
        else w.Close();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var pending = w.PendingUpdate ?? throw new Exception("Missing verified update");
        using (pending.Setup)
        {
            var command = pending.Setup.Command(AppContext.BaseDirectory, AppStorage.Installed, pending.Restart);
            Check(pending.Restart == now && command.UseShellExecute &&
                command.ArgumentList.Contains(now ? "/SILENT" : "/VERYSILENT") &&
                command.ArgumentList.Contains("/MOAUPDATE=portable") && command.ArgumentList.Contains(now ? "/MOARESTART=1" : "/MOARESTART=0") &&
                command.ArgumentList.Contains("/DIR=" + Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)),
                now ? "One click verifies, closes and requests restart" : "Ordinary exit updates without relaunch");
            Check(File.ReadAllText(command.FileName + ":Zone.Identifier").Contains("ZoneId=3"), "Retains Windows download protection");
            try { File.Delete(command.FileName); throw new Exception("Verified setup was replaceable"); }
            catch (IOException) { }
        }
        ReleaseUpdates.SetInstallOnExit(false);
    }
}
