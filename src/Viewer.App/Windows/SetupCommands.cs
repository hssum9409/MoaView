using Viewer.Core;

namespace Viewer.App;

// The per-user installer invokes the installed app directly. No elevation,
// shell commands or user choice writes. Only the wizard's opt-in media step goes online.
internal static class SetupCommands
{
    internal static int Run(string[] args)
    {
        if (!PlaybackComponents.PublicBuild) return 2;
        try
        {
            if (args is ["--setup-file-icons"])
            {
                FileAssociations.CurrentUser().RefreshFileIcons(libraryReplaced: true);
                return 0;
            }
            if (!AppStorage.Installed)
                return args switch
                {
                    ["--setup-check-portable", var version] => CheckFiles(version, Path.Combine(AppContext.BaseDirectory, "Data")),
                    ["--setup-refresh-portable"] => PlaybackComponents.RefreshBridges() ? 0 : 3,
                    _ => 2
                };
            switch (args)
            {
                case ["--setup-check", var version]:
                    return CheckFiles(version, Path.Combine(Environment.GetEnvironmentVariable("MOAVIEW_SETUP_TEST_ROOT") ??
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoaView"));
                case ["--setup-import", var selected]:
                    PortableImport.Copy(selected, AppStorage.DataPath);
                    return 0;
                case ["--setup-register", "1" or "0", var types]:
                    FileAssociations.CurrentUser().RegisterInstallation(args[1] == "1",
                        types == "-" ? [] : types.Split(','));
                    return 0;
                case ["--setup-remove"]:
                    FileAssociations.CurrentUser().RemoveInstallation();
                    return 0;
                case ["--setup-refresh"]:
                    return PlaybackComponents.RefreshBridges() ? 0 : 3;
                case ["--setup-media"]:
                    return SetupMedia.Run();
                case ["--setup-media-worker", var owner] when int.TryParse(owner, out int id):
                    return SetupMedia.RunWorker(id);
                case ["--setup-updates", "1" or "0"]:
                    ReleaseUpdates.SetAutomaticCheck(args[1] == "1");
                    return 0;
                case ["--setup-defaults"]:
                    FileAssociations.OpenDefaults(FileAssociations.CurrentUser().Read().Executable != null);
                    return 0;
                default:
                    return 2;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or
            UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or
            Microsoft.Data.Sqlite.SqliteException or System.ComponentModel.Win32Exception or
            System.Security.Cryptography.CryptographicException or NotSupportedException or System.Net.Http.HttpRequestException or
            OperationCanceledException or WaitHandleCannotBeOpenedException)
        {
            return 1;
        }
    }

    private static int CheckFiles(string version, string expectedData) =>
        version == typeof(Bootstrap).Assembly.GetName().Version?.ToString(3) &&
        string.Equals(ViewerSettings.DataPath, expectedData, StringComparison.OrdinalIgnoreCase) &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, "MoaFileIcons.dll")) &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, "MoaView.DecodeHost.exe")) &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, "frames", "MoaView.FrameReader.exe")) ? 0 : 2;
}
