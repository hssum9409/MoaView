using System.IO.Compression;

namespace Viewer.Core;

// Both Windows Media and the optional player need a seekable source. Stage only
// the selected track under our own name. Never combine a member path with a disk path.
public sealed class ArchivePlayback : IAsyncDisposable
{
    public string Filename { get; }
    public SubtitleTrack? Subtitles { get; private set; }
    public bool SubtitleError { get; private set; }

    private ArchivePlayback(string extension)
    {
        var folder = Directory.CreateTempSubdirectory("MoaView-play-");
        Filename = Path.Combine(folder.FullName, "track" + extension);
    }

    public static Task<ArchivePlayback> PrepareAsync(FileStamp stamp, ArchiveMember track, ArchiveMember? subtitle,
        CancellationToken token = default) => Task.Run(async () =>
    {
        using var source = PhotoArchive.Open(stamp);
        using var zip = new ZipArchive(source, ZipArchiveMode.Read);
        var entry = PhotoArchive.Member(zip, track);
        if (track.Kind is not (ArchiveKind.Video or ArchiveKind.Audio) || entry.Length <= 0)
            throw new InvalidDataException("재생할 수 없는 항목입니다.");
        var staged = new ArchivePlayback(Path.GetExtension(track.Name));
        try
        {
            using (var output = new FileStream(staged.Filename, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.SequentialScan))
            {
                File.SetAttributes(staged.Filename, FileAttributes.Temporary);
                PhotoArchive.Copy(entry, output, token);
            }
            if (subtitle?.Kind == ArchiveKind.Subtitle)
            {
                try
                {
                    var text = PhotoArchive.ReadEntry(PhotoArchive.Member(zip, subtitle), SubtitleTrack.MaxBytes, token: token);
                    staged.Subtitles = SubtitleTrack.Parse(text);
                    staged.SubtitleError = staged.Subtitles.Count == 0;
                }
                catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException)
                { staged.SubtitleError = true; }
            }
            token.ThrowIfCancellationRequested();
            return staged;
        }
        catch
        {
            await staged.DisposeAsync();
            throw;
        }
    }, token);

    public async ValueTask DisposeAsync()
    {
        // The OS decoder can drop its last file handle just after Close() returns.
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                File.Delete(Filename);
                Directory.Delete(Path.GetDirectoryName(Filename)!);
                return;
            }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt != 5) await Task.Delay(40 << attempt).ConfigureAwait(false);
            }
        }
    }
}
