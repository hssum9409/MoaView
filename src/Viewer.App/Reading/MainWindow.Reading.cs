using System.IO;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private readonly Stack<(IWorkspace View, string Heading)> _readers = [];
    private Task? _returning;
    private bool IsReading => Workspace is BookView or ReadingView or ArchiveBrowser or ArchivePlayer;

    private void PushReader(IWorkspace child, string title)
    {
        if (Workspace is not (BookView or ArchiveBrowser))
        {
            MountWorkspace(child, title);
            return;
        }
        if (Workspace is BookView book) book.Suspend();
        StopOverlays();
        _readers.Push((Workspace, WorkspaceHeading.Text));
        AttachWorkspace(child, title);
    }

    private Task ReaderBack()
    {
        if (_endingWorkspace is { IsCompleted: false }) return _endingWorkspace;
        if (_returning is { IsCompleted: false }) return _returning;
        return _returning = PopReader();
    }

    private async Task PopReader()
    {
        if (!_readers.TryPop(out var previous) || Workspace is not { } current) return;
        await current.DisposeAsync();
        AttachWorkspace(previous.View, previous.Heading);
        if (previous.View is BookView book && !_closing)
            await book.Show(current is ReadingView comic ? comic.Index : book.Index, book.Vertical);
    }

    internal async Task BrowseArchive(FileStamp archive)
    {
        if (_readers.TryPeek(out var previous) && previous.View is ArchiveBrowser)
        {
            await ReaderBack();
            return;
        }
        await CloseWorkspace();
        if (!_closing) await OpenArchive(archive.Path, true);
    }

    private async Task OpenBooks(string[] files)
    {
        try
        {
            var books = new List<FileStamp>();
            foreach (string file in files)
            {
                if (MediaLibrary.LocalPath(file) is not { } path) throw new InvalidDataException("이 PC에 있는 전자책을 선택해 주세요.");
                books.Add(FileStamp.Inspect(path));
            }
            if (books.Count == 1) await OpenBook(new(books[0]), books[0].Path);
            else MountWorkspace(new ArchiveBrowser(books), "선택한 전자책");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        { Notify(ErrorReason(ex)); }
    }

    private async Task OpenBook(BookSource source, string name)
    {
        var reader = new ReadingView(source, name);
        string heading = Path.GetFileName(name);
        if (source.Entry >= 0) heading += "  ·  " + Path.GetFileName(source.File.Path);
        PushReader(reader, heading);
        await reader.Start();
    }

    internal async Task OpenComic(ArchivePicture[] pictures, FileStamp? archive, int first, DecoderClient? decoder = null)
    {
        if (pictures.Length == 0 || _closing) return;
        var comic = new ReadingView(pictures, archive, first, decoder);
        PushReader(comic, archive == null ? "이미지 읽기" : Path.GetFileName(archive.Value.Path));
        await comic.Start();
    }

    internal async Task OpenMember(ArchiveBrowser browser, FileStamp file, ArchiveMember member, ArchiveMember? subtitle = null)
    {
        if (Workspace != browser || _closing || _endingWorkspace is { IsCompleted: false }) return;
        var contents = browser.Contents;
        switch (member.Kind)
        {
            case ArchiveKind.Ebook:
                await OpenBook(new(file, member.Ordinal), member.Name);
                break;
            case ArchiveKind.Picture when contents != null:
                var photos = new BookView(contents.Pictures, file, _settings.RepeatGifs);
                PushReader(photos, Path.GetFileName(file.Path));
                await photos.Show(Array.FindIndex(contents.Pictures, p => p.Ordinal == member.Ordinal), false);
                break;
            case ArchiveKind.Audio or ArchiveKind.Video when contents != null:
                var player = new ArchivePlayer(file, contents, _settings, _videoPlayer, subtitle);
                PushReader(player, Path.GetFileName(file.Path));
                await player.Open(Array.IndexOf(contents.Tracks, member));
                break;
        }
    }
}
