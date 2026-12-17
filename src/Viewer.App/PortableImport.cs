using System.Text.Json;
using Viewer.Core;

namespace Viewer.App;

internal static class PortableImport
{
    // Only the installer (before the first launch) calls this. Keep the old profile intact,
    // skip caches and arbitrary files, and publish the complete profile in one rename.
    internal static void Copy(string selected, string destination)
    {
        if (MediaLibrary.LocalPath(selected) is not string folder || !Directory.Exists(folder))
            throw new InvalidDataException("포터블 폴더를 확인하세요.");
        string data = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)).Equals("Data", StringComparison.OrdinalIgnoreCase)
            ? folder : Path.Combine(folder, "Data");
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("기존 설치판 데이터를 보존했습니다.");
        CheckPath(folder);
        CheckPath(data);
        string stage = destination + ".import-" + Guid.NewGuid().ToString("N");
        AppStorage.RequireDirectory(stage);
        try
        {
            string settings = Path.Combine(data, "settings.json");
            string library = Path.Combine(data, "library.sqlite");
            if (File.Exists(settings))
            {
                CheckPath(settings);
                var profile = ViewerSettings.Load(settings, out var warning);
                if (warning != null) throw new InvalidDataException(warning);
                File.WriteAllText(Path.Combine(stage, "settings.json"), JsonSerializer.Serialize(profile));
            }
            if (File.Exists(library))
            {
                CheckPath(library);
                foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
                    if (File.Exists(library + suffix)) CheckPath(library + suffix);
                CopyLibrary(library, Path.Combine(stage, "library.sqlite"));
            }
            PlaybackComponents.Import(data, stage);
            if (!Directory.EnumerateFileSystemEntries(stage).Any())
                throw new InvalidDataException("가져올 설정, 보관함 또는 호환되는 미디어 확장이 없습니다.");
            Directory.Move(stage, destination);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    private static void CheckPath(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("연결된 폴더나 파일에서 가져올 수 없습니다.");
    }

    private static void CopyLibrary(string source, string destination)
    {
        using var input = LocalData.Open(source, readOnly: true);
        using var output = LocalData.Open(destination);
        input.BackupDatabase(output);
        using var probe = output.CreateCommand();
        probe.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA quick_check";
        if (probe.ExecuteScalar() as string != "ok") throw new InvalidDataException("보관함이 손상되었습니다.");
        probe.CommandText = """
            SELECT count(*) FROM sqlite_master
            WHERE type IN ('trigger','view') OR (type = 'table' AND name NOT IN ('marks','lists','bookmarks'))
            """;
        if (Convert.ToInt64(probe.ExecuteScalar()) != 0) throw new InvalidDataException("지원하지 않는 보관함입니다.");
        probe.CommandText = """
            SELECT path, stars, favorite, held FROM marks LIMIT 0;
            SELECT name, data FROM lists LIMIT 0;
            SELECT path, name, data FROM bookmarks LIMIT 0;
            """;
        probe.ExecuteNonQuery();
    }
}
