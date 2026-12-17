using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Viewer.App;
using Viewer.Web;

namespace Viewer.Smoke;

internal static partial class Program
{
    private sealed class WebSamples : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path == "/slow") await Task.Delay(8000, token);
            if (path == "/album" || path == "/delay")
            {
                string html = "<img src='/a'><img data-src='/b'><img src='/missing'><img src='/a'>";
                if (path == "/delay") html += "<img src='/slow'>";
                return new(HttpStatusCode.OK) { Content = new StringContent(html, System.Text.Encoding.UTF8, "text/html") };
            }
            if (path == "/missing") return new(HttpStatusCode.NotFound);
            string file = path == "/a" ? "02.webp" : path == "/b" ? "03.avif" : "05.png";
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(Samples, "한글 테스트", file))) };
        }
    }

    private static async Task VerifyPasteOffline(MainWindow w)
    {
        w.PointerOverride = () => null;
        var data = new DataObject();
        w.ReadPasteData = () => data;
        int requests = 0;
        w.CreateWebReader = () => { requests++; return new WebPhotos(new WebSamples()); };
        string local(string name) => Path.Combine(Samples, "한글 테스트", name);
        await w.OpenAsync(local("01.jpg"));
        var before = w.Picture.Source;
        data.SetText("https://album.example/album");
        w.ReadModifiers = () => ModifierKeys.Control;
        Press(w, Key.V);
        w.ReadModifiers = () => ModifierKeys.None;
        await Until(() => !w.FetchingWeb, "Finish pasting URL");
        Check(requests == 0 && w.Picture.Source == before && w.WebHeading.Text.Contains("중지") &&
            !w.WebKeep.IsVisible, "Pasting a page cannot start any download or replace the active photo");
        await w.Execute("Split4");
        var split = (SplitView)w.Workspace!;
        split.Activate(split.Panes[1]);
        await split.Active.Open(local("03.avif"));
        data.SetText("https://album.example/photo.png");
        await w.Execute("Paste");
        Check(requests == 0 && split.Active.Current == local("03.avif") && !w.FetchingWeb,
            "Direct photo URLs are inactive in split view");
        data = new DataObject();
        data.SetImage((System.Windows.Media.Imaging.BitmapSource)before!);
        await w.Execute("Paste");
        Check(split.Active.HasPhoto && split.Active.Current == null, "Local clipboard bitmap in a pane");
        await w.Execute("Escape");
        await w.Execute("Paste");
        Check(w.FileTitle.Text == "클립보드 이미지" && w.Picture.Source != null, "Local bitmap still pastes");
        data = new DataObject();
        data.SetFileDropList(new System.Collections.Specialized.StringCollection { local("02.webp") });
        await w.Execute("Paste");
        Check(w.FileTitle.Text == "02.webp", "Local clipboard file opens in its own folder");
    }

    private static async Task VerifyWeb(MainWindow w)
    {
        w.PointerOverride = () => null;
        var data = new DataObject();
        w.ReadPasteData = () => data;
        w.CreateWebReader = () => new WebPhotos(new WebSamples());
        void Link(string path) { data = new DataObject(); data.SetText("https://album.example/" + path); }
        string local(string name) => Path.Combine(Samples, "한글 테스트", name);
        string current() => (string)w.ThumbList.Items.GetItemAt(w.ThumbList.SelectedIndex < 0 ? 0 : w.ThumbList.SelectedIndex);
        await w.OpenAsync(local("01.jpg"));
        Link("album");
        w.ReadModifiers = () => ModifierKeys.Control;
        Press(w, Key.V);
        w.ReadModifiers = () => ModifierKeys.None;
        await Until(() => !w.FetchingWeb && w.FileTitle.Text == "001.webp" && w.Picture.Source != null, "Paste a page with Ctrl+V");
        string root = Path.GetDirectoryName(current())!;
        Check(w.ThumbList.Items.Count == 2 && Directory.Exists(root) && w.WebHeading.Text.Contains("2장"),
            "WebP and AVIF from a page, missing and repeated images skipped");
        await w.Execute("Next");
        Check(w.FileTitle.Text == "002.avif", "Browse downloaded page pictures");
        await w.Execute("Split4");
        var split = (SplitView)w.Workspace!;
        var a = split.Panes[0];
        var b = split.Panes[1];
        split.Activate(b);
        Link("direct");
        await w.Execute("Paste");
        Check(b.Current?.EndsWith("001.png") == true && b.HasPhoto && a.Current?.EndsWith("002.avif") == true,
            "Direct image paste is restricted to the selected pane");
        string firstFolder = Path.GetDirectoryName(b.Current)!;
        var kept = Directory.CreateDirectory(Path.Combine(Reports, "saved-" + Guid.NewGuid().ToString("N")));
        try
        {
            Check(w.WebKeep.IsVisible, "Success message offers a permanent copy");
            await w.SaveWebCopies(kept.FullName);
            string[] copies = Directory.GetFiles(kept.FullName, "*.png", SearchOption.AllDirectories);
            Check(copies.Length == 1 && File.ReadAllBytes(copies[0]).SequenceEqual(File.ReadAllBytes(b.Current!)) &&
                Path.GetDirectoryName(copies[0]) != kept.FullName, "Keep web images in a fresh subfolder without re-encoding");
        }
        finally { kept.Delete(true); }
        Link("delay");
        var loading = w.Execute("Paste");
        await Until(() => w.WebFinish.IsVisible, "Offer early display");
        await CaptureElement(w.WebStatus, "0.6.0/web-progress");
        w.WebFinish.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent, w.WebFinish));
        await loading;
        Check(!Directory.Exists(firstFolder) && b.HasPhoto && b.Current?.EndsWith("001.webp") == true &&
            a.HasPhoto && Directory.Exists(root), "Finish early without removing an album in another pane");
        string secondFolder = Path.GetDirectoryName(b.Current)!;
        Link("slow");
        var pending = w.Execute("Paste");
        await Until(() => w.FetchingWeb, "Slow request");
        await w.Execute("Escape");
        await pending;
        Check(!w.FetchingWeb && w.Workspace == split && b.Current?.EndsWith("001.webp") == true, "Escape cancels only the pending fetch");
        Link("missing");
        await w.Execute("Paste");
        Check(w.WebDetail.Text.Contains("404") && b.HasPhoto, "HTTP failure leaves the original pane intact");
        data.SetText("http://127.0.0.1/no");
        await w.Execute("Paste");
        Check(w.WebHeading.Text.Contains("붙여넣기") && b.HasPhoto, "Refuse non-public links before download");
        await w.Execute("Escape");
        Check(!Directory.Exists(secondFolder) && Directory.Exists(root), "Close split cleans independent web files");
        Link("slow");
        var superseded = w.Execute("Paste");
        await w.OpenAsync(local("05.png"));
        await superseded;
        Check(w.FileTitle.Text == "05.png" && !Directory.Exists(root), "Opening a local file supersedes the request and removes obsolete web files");
        var image = (System.Windows.Media.Imaging.BitmapSource)w.Picture.Source;
        data = new DataObject();
        data.SetImage(image);
        await w.Execute("Paste");
        Check(w.FileTitle.Text == "클립보드 이미지" && w.Picture.Source != null, "Clipboard bitmap still works");
        data = new DataObject();
        data.SetFileDropList(new System.Collections.Specialized.StringCollection { local("03.avif") });
        await w.Execute("Paste");
        Check(w.FileTitle.Text == "03.avif", "Clipboard file paste still opens its local folder");
    }

}
