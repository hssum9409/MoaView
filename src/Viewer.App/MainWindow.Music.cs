using System.Windows;
using Viewer.Core;

namespace Viewer.App;

public partial class MainWindow
{
    private MusicPanel? _music;
    internal MusicPanel Music => _music ??= new MusicPanel(this, _settings, QueueSave);

    internal void ShowMusic(bool open)
    {
        if (_closing) return;
        if (open)
        {
            if (Workspace == null && SidePanel.IsVisible) TogglePanel("HidePanel");
            MusicPopup.Child ??= Music;
            MusicPopup.PlacementTarget = Root;
            MusicPopup.HorizontalOffset = Math.Max(8, Root.ActualWidth - 366);
            MusicPopup.VerticalOffset = _full ? 12 : 52;
        }
        MusicPopup.IsOpen = open;
        TrackPointer();
    }

    private async void DropMusic(object sender, DragEventArgs e)
    {
        try
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths || !paths.All(MusicQueue.Accepts)) return;
            // A single drop belongs to the main viewer or the target split pane.
            if (paths.Length == 1 && !MusicButton.IsMouseOver && !e.KeyStates.HasFlag(DragDropKeyStates.ControlKey)) return;
            e.Handled = true;
            ShowMusic(true);
            await Music.AddFiles(paths);
        }
        catch (System.Runtime.InteropServices.COMException) { e.Handled = true; Notify("음악 파일을 읽을 수 없습니다."); }
    }
}
