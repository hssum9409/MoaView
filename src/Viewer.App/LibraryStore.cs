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

    private T Run<T>(Func<SqliteCommand, T> callback, bool readOnly = false)
    {
        try
        {
            using var connection = LocalData.Open(file, readOnly);
            using var cmd = connection.CreateCommand();
            if (!readOnly)
            {
                cmd.CommandText = Schema;
                cmd.ExecuteNonQuery();
            }
            return callback(cmd);
        }
        catch (SqliteException ex) when (readOnly && ex.SqliteErrorCode is 1 or 8)
        {
            // Preserve the normal schema initialization for an older database.
            return Run(callback);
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

    internal Dictionary<string, FileMark> Marks(string[]? files = null)
    {
        var result = new Dictionary<string, FileMark>(StringComparer.OrdinalIgnoreCase);
        var database = new FileInfo(file);
        if (files is { Length: 0 } || !database.Exists) return result;
        return Run(cmd =>
        {
            // A scan is cheaper than many index probes on a small database.
            if (files == null || database.Length <= 65536 + 256L * files.Length)
            {
                cmd.CommandText = "SELECT path, stars, favorite, held FROM marks";
                using var all = cmd.ExecuteReader();
                while (all.Read()) result[all.GetString(0)] = ReadMark(all);
                return result;
            }
            int batch = Math.Min(32, files.Length);
            using var snapshot = files.Length > batch ? cmd.Connection!.BeginTransaction(deferred: true) : null;
            cmd.Transaction = snapshot;
            if (snapshot == null || !TryReadFolder(cmd, files, result))
                ReadKeys(cmd, files, batch, result);
            snapshot?.Commit();
            return result;
        }, readOnly: true);
    }

    private static bool TryReadFolder(SqliteCommand cmd, string[] files, Dictionary<string, FileMark> result)
    {
        int slash = files[0].LastIndexOf('\\');
        if (slash < 0) return false;
        // Restrict the index scan to the shared directory and file-name prefix.
        string first = files[0];
        int common = first.Length;
        foreach (string file in files)
        {
            common = first.AsSpan(0, common).CommonPrefixLength(file);
            if (common <= slash) return false;
        }

        // NOCASE folds ASCII letters to lowercase. If the next character cannot
        // be bounded this way, back up to a safe boundary in the shared prefix.
        int low = int.MaxValue, high = 0;
        foreach (string file in files)
        {
            if (file.Length == common || !char.IsAsciiLetterOrDigit(file[common]))
            {
                while (common > slash + 1 && !char.IsAsciiLetterOrDigit(first[common - 1])) common--;
                common--;
                low = high = char.ToLowerInvariant(first[common]);
                break;
            }
            int c = char.ToLowerInvariant(file[common]);
            low = Math.Min(low, c);
            high = Math.Max(high, c);
        }
        string stem = Key(first[..common]);
        string prefix = stem + (char)low;
        string after = stem + (char)(high + 1);
        cmd.Parameters.AddWithValue("$lo", prefix);
        cmd.Parameters.AddWithValue("$hi", after);
        const string range = " FROM marks WHERE path >= $lo AND path < $hi";
        // Bound work even if there are many deleted files or subfolders.
        // Both index queries see the same snapshot.
        cmd.CommandText = "SELECT 1" + range + " LIMIT 1 OFFSET $limit";
        var limit = cmd.Parameters.AddWithValue("$limit", 2L * files.Length);
        if (cmd.ExecuteScalar() != null)
        {
            cmd.Parameters.Clear();
            return false;
        }

        cmd.Parameters.Remove(limit);
        cmd.CommandText = "SELECT path, stars, favorite, held" + range;
        using var rows = cmd.ExecuteReader();
        HashSet<string>? album = null;
        while (rows.Read())
        {
            album ??= new(files, StringComparer.OrdinalIgnoreCase);
            if (album.TryGetValue(rows.GetString(0), out var path)) result[path] = ReadMark(rows);
        }
        return true;
    }

    private static void ReadKeys(SqliteCommand cmd, string[] files, int batch, Dictionary<string, FileMark> result)
    {
        // Return album indices to avoid copying the matching paths.
        var rows = new string[batch];
        for (int i = 0; i < batch; i++)
        {
            cmd.Parameters.Add("$p" + i, SqliteType.Text);
            rows[i] = $"({i},$p{i})";
        }
        cmd.CommandText = "WITH album(i, key) AS (VALUES " + string.Join(',', rows) + ") " +
            "SELECT i, stars, favorite, held FROM album JOIN marks ON marks.path = album.key";
        for (int start = 0; start < files.Length; start += batch)
        {
            for (int j = 0; j < batch; j++)
            {
                object value = DBNull.Value;
                if (start + j < files.Length)
                {
                    string path = files[start + j];
                    value = System.Text.Ascii.IsValid(path) ? path : Key(path);
                }
                cmd.Parameters[j].Value = value;
            }
            using var r = cmd.ExecuteReader();
            while (r.Read()) result[files[start + r.GetInt32(0)]] = ReadMark(r);
        }
    }

    private static FileMark ReadMark(SqliteDataReader row) =>
        new(Math.Clamp(row.GetInt32(1), 0, 5), row.GetBoolean(2), row.GetBoolean(3));

    internal void Mark(string path, FileMark value) => ChangeMark(path, _ => value);

    // A shortcut edits one file. Read the latest row under the same write lock
    // so that another viewer's stars or hold flag cannot be overwritten.
    internal FileMark ChangeMark(string path, Func<FileMark, FileMark> change) => Run(cmd =>
    {
        using var transaction = cmd.Connection!.BeginTransaction();
        cmd.Transaction = transaction;
        cmd.Parameters.AddWithValue("$path", Key(path));
        cmd.CommandText = "SELECT path, stars, favorite, held FROM marks WHERE path=$path";
        FileMark previous;
        using (var row = cmd.ExecuteReader()) previous = row.Read() ? ReadMark(row) : default;
        var value = change(previous);
        if (value == default) cmd.CommandText = "DELETE FROM marks WHERE path=$path";
        else
        {
            cmd.CommandText = "INSERT OR REPLACE INTO marks(path, stars, favorite, held) VALUES($path, $stars, $fav, $hold)";
            cmd.Parameters.AddWithValue("$stars", value.Stars);
            cmd.Parameters.AddWithValue("$fav", value.Favorite);
            cmd.Parameters.AddWithValue("$hold", value.Hold);
        }
        cmd.ExecuteNonQuery();
        transaction.Commit();
        return value;
    });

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
