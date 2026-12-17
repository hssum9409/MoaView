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
        Assert.All(queue.Tracks, p => Assert.Equal(MediaKind.Unknown, MediaLibrary.Classify(p)));
        Assert.False(MusicQueue.Accepts("https://example.org/track.mp3"));
        Assert.False(MusicQueue.Accepts(@"\\computer\share\file.wav"));
        Assert.False(MusicQueue.Accepts("stations.m3u"));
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
