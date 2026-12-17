using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using Viewer.Core;

namespace Viewer.App;

// Only small, fixed-layout BGRA previews are stored. No file paths, EXIF or encoded content.
internal sealed class ThumbnailStore
{
    private static readonly string FileName = Path.Combine(ViewerSettings.DataPath, "thumbs.sqlite");
    private readonly object _lock = new();
    private int _generation;
    private int _writes;
    private bool _failed;

    private static string Key(FileStamp file) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes($"2|{file.Path}|{file.Size}|{file.WriteTime}")));

    private SqliteConnection Connect()
    {
        var db = LocalData.Open(FileName);
        try
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS previews(k TEXT PRIMARY KEY, w INTEGER, h INTEGER, p BLOB, last_seen INTEGER)";
            cmd.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public int Generation => Volatile.Read(ref _generation);

    private T? Run<T>(int version, Func<SqliteConnection, T?> work) where T : class
    {
        lock (_lock)
        {
            if (_failed || version != Generation) return null;
            try { using var connection = Connect(); return work(connection); }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidCastException
                                       or DllNotFoundException or OverflowException or TypeInitializationException)
            {
                _failed = true;
                if (ex is SqliteException { SqliteErrorCode: 11 or 26 })
                {
                    try { File.Delete(FileName); _failed = false; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                return null;
            }
        }
    }

    public Frame? Load(FileStamp file, int version) => Run<Frame>(version, db =>
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT w,h,p FROM previews WHERE k=$k AND length(p)<=147456";
        cmd.Parameters.AddWithValue("$k", Key(file));
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        int w = reader.GetInt32(0), h = reader.GetInt32(1);
        if (w is <= 0 or > 192 || h is <= 0 or > 192 || reader[2] is not byte[] bytes || bytes.Length != w * h * 4) return null;
        return new Frame(new PictureInfo("Preview", w, h), w, h, 0, bytes);
    });

    public void Save(FileStamp file, Frame frame, int version) => Run<object>(version, db =>
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO previews(k,w,h,p,last_seen) VALUES ($k,$w,$h,$p,$t)";
        cmd.Parameters.AddWithValue("$k", Key(file));
        cmd.Parameters.AddWithValue("$w", frame.Width);
        cmd.Parameters.AddWithValue("$h", frame.Height);
        cmd.Parameters.AddWithValue("$p", frame.Pixels);
        cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.Ticks);
        cmd.ExecuteNonQuery();
        if ((++_writes % 32) == 0 && new FileInfo(FileName).Length > 500L * 1024 * 1024)
        {
            cmd.CommandText = "DELETE FROM previews WHERE k IN (SELECT k FROM previews ORDER BY last_seen LIMIT (SELECT count(*)/5 FROM previews)); VACUUM;";
            cmd.ExecuteNonQuery();
        }
        return null;
    });

    public void Clear()
    {
        lock (_lock)
        {
            Interlocked.Increment(ref _generation);
            _failed = false;
            if (File.Exists(FileName)) File.Delete(FileName);
        }
    }

    public void Forget(FileStamp file, int version)
    {
        if (!File.Exists(FileName)) return;
        Run<object>(version, db =>
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DELETE FROM previews WHERE k=$k";
            cmd.Parameters.AddWithValue("$k", Key(file));
            cmd.ExecuteNonQuery();
            return null;
        });
    }
}
