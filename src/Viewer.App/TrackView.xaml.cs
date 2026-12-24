using System.Windows;
using System.Windows.Controls;
using Viewer.Core;

namespace Viewer.App;

internal partial class TrackView : UserControl
{
    internal TrackView(DecoderClient reader, FileStamp file, string format, CancellationToken token)
    {
        InitializeComponent();
        TrackTitle.Text = Path.GetFileNameWithoutExtension(file.Path);
        string? album = Path.GetFileName(Path.GetDirectoryName(file.Path));
        Album.Text = string.IsNullOrEmpty(album) ? format : $"{album}   ·   {format}";
        _ = LoadCover(reader, file, token);
    }

    private async Task LoadCover(DecoderClient reader, FileStamp file, CancellationToken token)
    {
        // Cover decoding uses the same isolated, bounded worker as photos. It
        // never blocks audio startup or changes playback on a failed read.
        try
        {
            var picture = await MainWindow.ReadFrame(reader, file, 0, 960, token, hdr: false);
            if (token.IsCancellationRequested) return;
            Cover.Source = picture.Bitmap;
            Record.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            OperationCanceledException or TimeoutException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // No readable cover. Keep the default record.
        }
    }
}
