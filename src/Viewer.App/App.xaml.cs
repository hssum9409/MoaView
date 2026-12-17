using System.Windows;

namespace Viewer.App;

public partial class Bootstrap : Application
{
    private MainWindow.StartupPhoto? _first = Environment.GetCommandLineArgs() is [_, var file]
        ? Viewer.App.MainWindow.StartupPhoto.Begin(file) : null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var shell = new MainWindow(e.Args.Length == 1 ? e.Args[0] : null, _first, e.Args.Length > 1 ? e.Args : null);
        _first = null;
        MainWindow = shell;
        shell.Show();
    }
}
