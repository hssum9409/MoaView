using System.Windows;
using Viewer.App;
using Viewer.Core;

namespace Viewer.Smoke;

internal static partial class Program
{
    private static int SwitchPlayback(string command)
    {
        try
        {
            Check(PlaybackComponents.PublicBuild, "Public build");
            if (command == "--install-playback")
            {
                PlaybackComponents.InstallAsync(new Progress<int>(), CancellationToken.None).GetAwaiter().GetResult();
                Check(PlaybackComponents.Enabled && !PlaybackComponents.Windows, "Verified both optional playback packages");
            }
            else
            {
                PlaybackComponents.UseWindows();
                Check(!PlaybackComponents.Enabled && PlaybackComponents.Windows, "Switched back to Windows");
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static async Task VerifyPublic(MainWindow w, bool windows)
    {
        Check(PlaybackComponents.PublicBuild && PlaybackComponents.Windows == windows,
            windows ? "Public Windows playback" : "Verified optional libraries");
        await Until(() => w.StartWithSound != null, "Ready for playback");
        Check(w.PlaybackOptions.Visibility == Visibility.Visible && w.ComponentNotices.Visibility == Visibility.Visible,
            "Playback choice and notices available");
        await w.Execute("Settings");
        await Until(() => w.ChangePlayback.IsEnabled && w.ChangePlayback.Content != null, "Settings ready");
        await Until(() => w.UpdateOptions.IsVisible, "Update controls ready");
        Check(w.AutoUpdateCheck.IsVisible && w.AutoInstallUpdate.IsVisible &&
            w.AutoInstallUpdate.IsEnabled == (w.AutoUpdateCheck.IsChecked == true) &&
            !w.InstallUpdate.IsVisible && w.CheckUpdate.IsEnabled &&
            w.OpenData.ToolTip as string == ViewerSettings.DataPath, "Correct update and data controls for this distribution");
        w.PlaybackOptions.BringIntoView();
        await Capture(w, "0.8.0/media-settings");
        Check(w.ChangePlayback.IsVisible && w.ChangePlayback.ActualWidth > 100 && w.UseGpu.IsEnabled != windows,
            "Installation and acceleration reflect active playback");
        await w.Execute("Escape");
        SetCheckBox(w.StartWithSound, false);
        SetCheckBox(w.AutoPlay, true);
        await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "03.avif"));
        Check(w.Picture.Source != null && !w.ErrorView.IsVisible, "AVIF through packaged image worker");
        await VerifyNumberedClip(w);
        Check((w.Playback.Player == null) == windows, "Expected player owns the session");
        await w.Execute("Split2");
        var paused = ((SplitView)w.Workspace!).Panes[0];
        await Until(() => paused.Video.Session is { Paused: true, VoutCount: > 0 }, "Paused video stays paused in split");
        await w.Execute("Escape");
        Check(w.Playback.Session?.Paused == true, "Closing split preserves a manual pause");
        await w.OpenAsync(Path.Combine(Samples, "한글 테스트", "01.jpg"));
        Check(w.Picture.Source != null && w.Playback.Session == null, "Switch a paused movie to a photo");
        w.ShowMusic(true);
        var panel = w.Music;
        double previousVolume = panel.Volume.Value;
        panel.Volume.Value = 0;
        await panel.AddFiles([Path.Combine(Reports, "music", "01 바람.wav")]);
        await Until(() => panel.Audio.Session is { IsPlaying: true, Time: > 120 }, "Audio-only clock");
        w.ShowMusic(false);
        await w.Execute("Split4");
        var split = (SplitView)w.Workspace!;
        await split.Panes[1].Open(Path.Combine(Samples, "한글 테스트", "04.mp4"));
        await Until(() => split.Panes[1].Video.Session is { VoutCount: > 0, Time: > 120 }, "Split video plays");
        var movie = split.Panes[1];
        await movie.Command("Play");
        await Until(() => movie.Video.Session?.Paused == true, "Paused split movie");
        movie.Seek.Value = 530;
        await Until(() => movie.Video.Session is { Length: > 0 } p && Math.Abs(p.Time - p.Length * 0.53) < 150,
            "Split timeline seeks within the active movie");
        await movie.Command("Play");
        await Until(() => movie.Video.Session?.IsPlaying == true, "Split video resumes");
        await split.Panes[0].Command("Next");
        Check(split.Panes[1].Video.Session?.IsPlaying == true && panel.Audio.Session?.IsPlaying == true,
            "Picture navigation preserves music and video");
        await panel.Command("Clear");
        panel.Volume.Value = previousVolume;
        await w.Execute("Escape");
        if (!windows)
        {
            await w.OpenAsync(Path.Combine(Samples, "color", "pq.heic"));
            Check(w.Picture.Source != null && !w.ErrorView.IsVisible, "HEIC through optional decoder");
        }
        Console.WriteLine("PASS  Public playback");
    }
}
