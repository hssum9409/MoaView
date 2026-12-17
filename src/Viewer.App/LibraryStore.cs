using System.Text.Json;
using Microsoft.Data.Sqlite;
using Viewer.Core;

namespace Viewer.App;

internal static class LocalData
{
    private static readonly Lazy<bool> Initialized = new(() =>
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        return true;
    });

    internal static SqliteConnection Open(string path, bool readOnly = false)
    {
        _ = Initialized.Value;
        if (!readOnly) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = 1
        }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }
}

// This database is opt-in. It is never created by ordinary viewing or by
// reading an empty list. Thumbnail cache eviction must not remove these rows.
internal sealed class LibraryStore(string file)
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS lists(name TEXT PRIMARY KEY COLLATE NOCASE, data TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS marks(path TEXT PRIMARY KEY COLLATE NOCASE, stars INTEGER, favorite INTEGER, held INTEGER);
        CREATE TABLE IF NOT EXISTS bookmarks(path TEXT COLLATE NOCASE, name TEXT COLLATE NOCASE, data TEXT NOT NULL, PRIMARY KEY(path, name));
        """;
    private static string Key(string path) => path.ToUpperInvariant();

    private T Run<T>(Func<SqliteCommand, T> callback)
    {
        try
        {
            using var connection = LocalData.Open(file);
            using var cmd = connection.CreateCommand();
            cmd.CommandText = Schema;
            cmd.ExecuteNonQuery();
            return callback(cmd);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or JsonException or
            InvalidCastException or TypeInitializationException or DllNotFoundException or OverflowException or FormatException)
        {
            throw new InvalidDataException("보관함을 읽거나 저장하지 못했습니다. 데이터 폴더의 쓰기 권한과 여유 공간을 확인해 주세요.", ex);
        }
    }

    private void Write(string sql, params (string Name, object Value)[] args) => Run(cmd =>
    {
        cmd.CommandText = sql;
        foreach (var (key, value) in args) cmd.Parameters.AddWithValue("$" + key, value);
        return cmd.ExecuteNonQuery();
    });

    internal Dictionary<string, FileMark> Marks()
    {
        var result = new Dictionary<string, FileMark>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(file)) return result;
        return Run(cmd =>
        {
            cmd.CommandText = "SELECT path, stars, favorite, held FROM marks";
            using var r = cmd.ExecuteReader();
            while (r.Read()) result[r.GetString(0)] = new(Math.Clamp(r.GetInt32(1), 0, 5), r.GetBoolean(2), r.GetBoolean(3));
            return result;
        });
    }

    internal void Mark(string path, FileMark value)
    {
        if (value == default) Write("DELETE FROM marks WHERE path=$path", ("path", Key(path)));
        else Write("INSERT OR REPLACE INTO marks(path, stars, favorite, held) VALUES($path, $stars, $fav, $hold)",
            ("path", Key(path)), ("stars", value.Stars), ("fav", value.Favorite), ("hold", value.Hold));
    }

    internal List<SavedList> Lists()
    {
        if (!File.Exists(file)) return [];
        return Run(cmd =>
        {
            var lists = new List<SavedList>();
            cmd.CommandText = "SELECT data FROM lists ORDER BY name";
            using var rows = cmd.ExecuteReader();
            while (rows.Read())
            {
                var list = JsonSerializer.Deserialize<SavedList>(rows.GetString(0));
                if (list is not { Name.Length: > 0, Roots.Length: > 0, Last.Path.Length: > 0 } || !Enum.IsDefined(list.Sort)
                    || list.Roots.Any(root => string.IsNullOrWhiteSpace(root))) continue;
                lists.Add(list);
            }
            return lists;
        });
    }

    internal void SaveList(SavedList list) =>
        Write("INSERT OR REPLACE INTO lists(name, data) VALUES($name,$data)", ("name", list.Name), ("data", JsonSerializer.Serialize(list)));

    internal void UpdatePosition(SavedList before, SavedList after) =>
        Write("UPDATE lists SET data=$data WHERE name=$name AND data=$before",
            ("name", before.Name), ("data", JsonSerializer.Serialize(after)), ("before", JsonSerializer.Serialize(before)));

    internal void RemoveList(string name) => Write("DELETE FROM lists WHERE name=$name", ("name", name));

    internal List<VideoBookmark> Bookmarks(string path)
    {
        if (!File.Exists(file)) return [];
        return Run(cmd =>
        {
            var items = new List<VideoBookmark>();
            cmd.CommandText = "SELECT data FROM bookmarks WHERE path=$path";
            cmd.Parameters.AddWithValue("$path", Key(path));
            using var rows = cmd.ExecuteReader();
            while (rows.Read())
            {
                var item = JsonSerializer.Deserialize<VideoBookmark>(rows.GetString(0));
                if (item is { Name.Length: > 0, Start: >= 0 } && item.End is null or >= 0) items.Add(item);
            }
            return items.OrderBy(b => b.Start).ToList();
        });
    }

    internal void SaveBookmark(VideoBookmark item) =>
        Write("INSERT OR REPLACE INTO bookmarks(path,name,data) VALUES($path,$name,$data)",
            ("path", Key(item.File.Path)), ("name", item.Name), ("data", JsonSerializer.Serialize(item)));

    internal void RemoveBookmark(string path, string name) =>
        Write("DELETE FROM bookmarks WHERE path=$path AND name=$name", ("path", Key(path)), ("name", name));
}
