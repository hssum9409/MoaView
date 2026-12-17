using System.Security.Cryptography;
using Viewer.Core;

namespace Viewer.Web;

public sealed class WebAlbum : IDisposable
{
    private readonly DirectoryInfo _root;
    private readonly Dictionary<string, (int Ordinal, string Path)> _entries = [];
    private readonly HashSet<string> _owned = new(StringComparer.OrdinalIgnoreCase);
    public string Folder { get; }
    public string Host { get; }
    public int Count { get { lock (_entries) return _entries.Count; } }
    public string[] Pictures => _entries.Values.OrderBy(e => e.Ordinal).Select(e => e.Path).ToArray();
    public bool Limited { get; internal set; }

    internal WebAlbum(string host)
    {
        Host = host;
        _root = Directory.CreateTempSubdirectory("MoaView-");
        Folder = _root.CreateSubdirectory("웹 사진").FullName;
    }

    internal async Task<bool> TryAdd(byte[] bytes, int number, bool direct, DecoderClient decoder, CancellationToken token)
    {
        var probe = MediaProbe.Identify(bytes);
        if (probe.Kind != MediaKind.Picture) return false;
        string extension = probe.Format switch
        {
            "JPEG" => "jpg",
            "TIFF" => "tif",
            _ => probe.Format.ToLowerInvariant()
        };
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        lock (_entries)
            if (_entries.TryGetValue(hash, out var found) && found.Ordinal < number) return true;

        string path = Path.Combine(Folder, $"{number:D3}.{extension}");
        bool created = false, keep = false;
        try
        {
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                lock (_entries) _owned.Add(path);
                await output.WriteAsync(bytes, token).ConfigureAwait(false);
            }
            // Reject mislabeled, truncated and oversized files before switching
            // the active viewer. Even the first frame goes through the worker.
            var frame = await decoder.ReadAsync(FileStamp.Inspect(path), 0, 128, token).ConfigureAwait(false);
            if (!direct && (frame.Info.Width <= 1 || frame.Info.Height <= 1)) return false;
            lock (_entries)
            {
                if (_entries.TryGetValue(hash, out var existing))
                {
                    if (existing.Ordinal < number) return true;
                    File.Delete(existing.Path);
                    _owned.Remove(existing.Path);
                }
                _entries[hash] = (number, path);
                keep = true;
            }
            return true;
        }
        finally
        {
            if (created && !keep)
            {
                File.Delete(path);
                lock (_entries) _owned.Remove(path);
            }
        }
    }

    public void Dispose()
    {
        // Only delete files we created. Files a user has deliberately copied
        // into this folder, including exported copies, must survive cleanup.
        try
        {
            if (!_root.Exists || !Directory.Exists(Folder)) return;
            if ((File.GetAttributes(_root.FullName) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0) return;
            foreach (var path in _owned)
            {
                try { File.Delete(path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            Directory.Delete(Folder, recursive: false);
            _root.Delete(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
