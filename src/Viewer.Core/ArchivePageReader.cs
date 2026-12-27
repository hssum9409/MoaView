using System.IO.Compression;

namespace Viewer.Core;

// The worker serializes requests. ZipArchive remembers its directory, but the
// file must be closed between requests so it can be renamed, edited or deleted.
internal sealed class ArchivePageReader : Stream
{
    private ZipArchive? _zip;
    private FileStream? _file;
    private FileStamp _stamp;
    private byte[]? _directory;
    private readonly HashSet<int> _opened = [];

    internal byte[] ReadPhoto(FileStamp stamp, int ordinal, out string name)
    {
        using var file = PhotoArchive.Open(stamp, out long start);
        int length = checked((int)(file.Length - start));
        // Avoid retaining unusually large entry names and comments.
        if (length > 2 * 1024 * 1024)
        {
            Reset();
            using var one = new ZipArchive(file, ZipArchiveMode.Read);
            return PhotoArchive.ReadPhoto(one, ordinal, out name);
        }
        _file = file;
        try
        {
            file.Position = start;
            // ZipArchiveEntry also memoizes the payload offset after Open().
            // A local header can change without changing any directory bytes.
            // Reuse the parsed archive only for entries not opened in it yet.
            if (_zip == null || stamp != _stamp || _opened.Contains(ordinal) ||
                _directory?.Length != length || !Matches(file, _directory))
            {
                Reset();
                _stamp = stamp;
                _directory = new byte[length];
                file.Position = start;
                file.ReadExactly(_directory);
                file.Position = 0;
                _zip = new ZipArchive(this, ZipArchiveMode.Read, leaveOpen: true);
            }
            _opened.Add(ordinal);
            return PhotoArchive.ReadPhoto(_zip, ordinal, out name);
        }
        finally { _file = null; }
    }

    // File length and last-write time alone cannot identify a replaced ZIP.
    // Compare the entire bounded directory and end record, not just the name.
    private static bool Matches(FileStream file, ReadOnlySpan<byte> expected)
    {
        Span<byte> chunk = stackalloc byte[16384];
        while (!expected.IsEmpty)
        {
            var part = chunk[..Math.Min(chunk.Length, expected.Length)];
            file.ReadExactly(part);
            if (!part.SequenceEqual(expected[..part.Length])) return false;
            expected = expected[part.Length..];
        }
        return true;
    }

    internal void Reset()
    {
        _zip?.Dispose();
        _zip = null;
        _directory = null;
        _opened.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Reset();
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _file!.Length;
    public override long Position { get => _file!.Position; set => _file!.Position = value; }
    public override long Seek(long offset, SeekOrigin origin) => _file!.Seek(offset, origin);
    public override int Read(byte[] buffer, int offset, int count) => _file!.Read(buffer, offset, count);
    public override int Read(Span<byte> buffer) => _file!.Read(buffer);
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
