using Viewer.Core;

namespace Viewer.Tests;

public class MusicQueueTests
{
    [Fact]
    public void AddingTracksRetainsOrderAndDoesNotAddAudioToPhotoNavigation()
    {
        var queue = new MusicQueue();
        queue.Add(["10.MP3", "2.flac", "cover.png", "10.mp3", "01.wav", "a.m4a", "movie.mp4", "song.ogg"]);
        Assert.Equal(["10.MP3", "2.flac", "01.wav", "a.m4a", "song.ogg"], queue.Tracks);
        Assert.Equal(["cover.png", "movie.mp4"], MediaLibrary.Sort([.. queue.Tracks, "movie.mp4", "cover.png"]));
        Assert.False(MusicQueue.Accepts("https://example.org/track.mp3"));
        Assert.False(MusicQueue.Accepts(@"\\computer\share\file.wav"));
        Assert.False(MusicQueue.Accepts("stations.m3u"));
    }

    [Theory]
    [InlineData("01 바람.wav", "WAV")]
    [InlineData("02 산책.mp3", "MP3")]
    [InlineData("02 산책.m4a", "M4A")]
    [InlineData("02 산책.flac", "FLAC")]
    [InlineData("02 산책.aac", "AAC")]
    [InlineData("02 산책.ogg", "OGG")]
    [InlineData("02 산책.opus", "Opus")]
    [InlineData("02 산책.wma", "WMA")]
    [InlineData("02 산책.aiff", "AIFF")]
    public async Task RecognizesStandaloneTrackFromItsHeader(string name, string format)
    {
        var file = FileStamp.Inspect(PictureTests.Sample(Path.Combine("..", "checks", "music", name)));
        var probe = await MediaProbe.ReadAsync(file, default);
        Assert.Equal(MediaKind.Audio, probe.Kind);
        Assert.Equal(format, probe.Format);
    }

    [Fact]
    public void TrackNavigationExcludesVisualsAndDoesNotChangeOrdinaryFolders()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var first = root.CreateSubdirectory("01");
            var photos = root.CreateSubdirectory("02");
            var next = root.CreateSubdirectory("10");
            foreach (string name in new[] { "10.MP3", "2.aif", "cover.png", "film.mkv", "list.m3u" })
                File.WriteAllText(Path.Combine(first.FullName, name), "");
            File.WriteAllText(Path.Combine(photos.FullName, "test.gif"), "");
            File.WriteAllText(Path.Combine(next.FullName, "01.mp3"), "");
            var visual = FolderCatalog.Read([first.FullName], false, MediaSort.Name, default);
            var audio = FolderCatalog.Read([first.FullName], false, MediaSort.Name, default, audioOnly: true);
            Assert.Equal(["cover.png", "film.mkv"], visual.Files.Select(Path.GetFileName));
            Assert.Equal(["2.aif", "10.MP3"], audio.Files.Select(Path.GetFileName));
            Assert.Equal(photos.FullName, FolderCatalog.FindSibling(first.FullName, 1, false, default));
            Assert.Equal(next.FullName, FolderCatalog.FindSibling(first.FullName, 1, false, default, audioOnly: true));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void RenamedPlaylistsAndIncompleteAudioHeadersAreNotPlayed()
    {
        Assert.Equal(MediaKind.Unknown, MediaProbe.Identify("#EXTM3U\nhttps://example.org/music"u8, "renamed.mp3").Kind);
        Assert.Equal(MediaKind.Unknown, MediaProbe.Identify("ID3"u8, "short.aac").Kind);
        Assert.Equal(MediaKind.Unknown, MediaProbe.Identify("RIFF0000JUNK"u8, "wrong.wav").Kind);
        Assert.Equal(MediaKind.Picture, MediaProbe.Identify("GIF89a0000"u8, "photo.mp3").Kind);
    }

    [Fact]
    public void EndOfTrackRespectsModeButManualSkipAlwaysMoves()
    {
        var queue = new MusicQueue();
        Assert.Equal(-1, queue.Next(1, false));
        queue.Add(["a.mp3", "b.wav"]);
        queue.Index = 0;
        Assert.Equal(1, queue.Next(1, true));
        Assert.Equal(1, queue.Next(-1, false));
        queue.Index = 1;
        Assert.Equal(0, queue.Next(1, true));
        queue.Mode = MusicRepeat.One;
        Assert.Equal(1, queue.Next(1, true));
        Assert.Equal(0, queue.Next(1, false));
        queue.Mode = MusicRepeat.Off;
        Assert.Equal(-1, queue.Next(1, true));
        Assert.Equal(0, queue.Next(1, false));
    }

    [Fact]
    public void RemovingEarlierTracksKeepsTheCurrentSong()
    {
        var queue = new MusicQueue();
        queue.Add(["a.mp3", "b.wav", "c.flac"]);
        queue.Index = 1;
        queue.Remove(0);
        Assert.Equal("b.wav", queue.Current);
        queue.Remove(0);
        Assert.Equal("c.flac", queue.Current);
        queue.Clear();
        Assert.Null(queue.Current);
        Assert.Equal(-1, queue.Index);
    }
}
