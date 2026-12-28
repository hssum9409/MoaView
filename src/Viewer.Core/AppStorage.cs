namespace Viewer.Core;

/// <summary>The viewer and its separate decode host must resolve the same media installation.</summary>
public static class AppStorage
{
    public const string Marker = "MoaView.install";
    public const string RunningMutex = @"Local\MoaView.Installed.Running";
    public static bool Installed { get; } = IsInstallation(AppContext.BaseDirectory);
    public static string DataPath { get; } = Resolve(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Installed,
        Environment.GetEnvironmentVariable("MOAVIEW_SETUP_TEST_ROOT"));

    internal static bool IsInstallation(string directory)
    {
        try
        {
            const string id = "MoaView.PerUser.v1";
            var marker = new FileInfo(Path.Combine(directory, Marker));
            return marker.Exists && marker.Length == id.Length && !marker.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                File.ReadAllText(marker.FullName) == id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static string Resolve(string app, string local, bool installed, string? fixture = null)
    {
        if (!installed) return Path.Combine(app, "Data");
        // Only the disposable installation created by VerifyInstaller -Isolated
        // may use its sibling profile. An unrelated path cannot redirect a viewer.
        if (fixture != null && Path.IsPathFullyQualified(fixture) &&
            Path.GetFileName(fixture) is { Length: 38 } name && name.StartsWith("setup-", StringComparison.Ordinal) &&
            Guid.TryParseExact(name.AsSpan(6), "N", out _) &&
            Path.TrimEndingDirectorySeparator(app).Equals(Path.Combine(fixture, "설치 테스트"), StringComparison.OrdinalIgnoreCase))
            local = fixture;
        if (!Path.IsPathFullyQualified(local)) throw new IOException("로컬 앱 데이터 폴더를 찾을 수 없습니다.");
        return Path.Combine(local, "MoaView");
    }

    public static void RequireDirectory(string path)
    {
        Directory.CreateDirectory(path);
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("연결된 폴더에 구성 요소를 저장할 수 없습니다.");
    }
}
