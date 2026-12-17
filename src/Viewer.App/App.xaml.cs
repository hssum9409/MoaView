using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Viewer.Core;

namespace Viewer.App;

public partial class Bootstrap : Application
{
    internal FileStream? PendingSetup { private get; set; }
    private readonly Mutex? _installed = AppStorage.Installed ? new(false, AppStorage.RunningMutex) : null;
    private MainWindow.StartupPhoto? _first = Environment.GetCommandLineArgs() is [_, var file] &&
        !file.StartsWith("--setup-", StringComparison.Ordinal)
        ? Viewer.App.MainWindow.StartupPhoto.Begin(file) : null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length > 0 && e.Args[0].StartsWith("--setup-", StringComparison.Ordinal))
        {
            Shutdown(SetupCommands.Run(e.Args));
            return;
        }
        var shell = new MainWindow(e.Args.Length == 1 ? e.Args[0] : null, _first, e.Args.Length > 1 ? e.Args : null);
        _first = null;
        MainWindow = shell;
        shell.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _installed?.Dispose();
        // Release the running-app mutex after WPF has finished closing video,
        // decoders and the settings store. Other open viewers still own their handles.
        if (PendingSetup is { } setup)
        {
            using (setup)
            {
                try
                {
                    using var started = Process.Start(new ProcessStartInfo(setup.Name)
                    {
                        UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(setup.Name)!
                    });
                    if (started == null) throw new InvalidOperationException();
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { /* Windows prompt cancelled */ }
                catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    MessageBox.Show("설치 프로그램을 열지 못했습니다. 기존 버전을 계속 사용할 수 있습니다.\n" +
                        "모아뷰에서 F2를 누르고 릴리스 페이지에서 직접 받아 보세요.",
                        "모아뷰 업데이트", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
        base.OnExit(e);
    }
}
