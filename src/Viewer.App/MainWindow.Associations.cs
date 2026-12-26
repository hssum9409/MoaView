using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace Viewer.App;

public partial class MainWindow
{
    private readonly Dictionary<string, CheckBox> _extensionBoxes = new();
    private Registration _registered = new(null, []);
    private FileAssociations? _associations;
    internal FileAssociations Associations
    {
        get => _associations ??= FileAssociations.CurrentUser();
        set => _associations = value;
    }

    private async Task FollowNewVersion()
    {
        if (Viewer.Core.AppStorage.Installed || Application.Current is not Bootstrap ||
            Environment.GetEnvironmentVariable("MOAVIEW_SKIP_ASSOCIATION_UPDATE") == "1" ||
            !string.Equals(Environment.ProcessPath, Associations.Executable, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(Path.Combine(AppContext.BaseDirectory, "MoaView.DecodeHost.exe")) ||
            !File.Exists(Path.Combine(AppContext.BaseDirectory, "frames", "MoaView.FrameReader.exe"))) return;

        try
        {
            var service = Associations;
            if (!await Task.Run(service.FollowNewVersion) || _closing) return;
            if (AssociationPanel.IsVisible) ShowAssociations();
            Notify("기존 파일 연결을 이 버전으로 이전했습니다.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or IOException
            or System.Security.SecurityException or ArgumentException or Win32Exception)
        {
            if (!_closing) Notify("F2에서 기존 파일 연결 경로를 확인해 주세요.");
        }
    }

    private void ShowAssociations()
    {
        if (_extensionBoxes.Count == 0)
        {
            foreach (string ext in FileAssociations.Formats)
            {
                var check = new CheckBox { Content = ext, Tag = "Extension", ToolTip = ext + " 연결 프로그램 등록" };
                _extensionBoxes.Add(ext, check);
                var panel = FileAssociations.Pictures.Contains(ext) ? PictureTypes :
                    FileAssociations.Raw.Contains(ext) ? RawTypes :
                    FileAssociations.Ebooks.Contains(ext) ? EbookTypes : MovieTypes;
                panel.Children.Add(check);
            }
        }
        try
        {
            _registered = Associations.Read();
            foreach (var (ext, box) in _extensionBoxes) box.IsChecked = _registered.Extensions.Contains(ext);
            LinkNewVersions.Visibility = ShowIf(!Viewer.Core.AppStorage.Installed);
            LinkNewVersions.IsChecked = !Viewer.Core.AppStorage.Installed && _registered.FollowFrom != null;
            AssociationMessage.Text = RegistrationMoved
                ? MigrationMessage(_registered.Executable!)
                : "기본 앱으로 쓰려면 Windows 설정에서 모아뷰를 선택하세요.";
            RefreshDefaults();
            AssociationMessage.ToolTip = _registered.Executable ?? Associations.Executable;
            UpdateTypeCounts();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            AssociationMessage.Text = "Windows의 등록 정보를 읽지 못했습니다.";
            RegisterTypes.IsEnabled = DefaultAppsButton.IsEnabled = false;
        }
    }

    private static string MigrationMessage(string registered)
    {
        if (Viewer.Core.MediaLibrary.LocalPath(registered) is not string path || !File.Exists(path))
            return "등록된 실행 파일이 없습니다. 이 버전으로 기존 연결을 이전하세요.";
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.FileVersion != null && string.Equals(info.ProductName, "MoaView", StringComparison.OrdinalIgnoreCase))
                return $"모아뷰 {info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}에 연결되어 있습니다. 이전해도 기본 앱 선택은 유지됩니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { }
        return "다른 폴더에 연결되어 있습니다. 기존 선택을 유지한 채 이 버전으로 이전할 수 있습니다.";
    }

    private void RefreshDefaults()
    {
        int defaults = 0;
        var names = new List<string>();
        foreach (var (ext, box) in _extensionBoxes)
        {
            var handler = Associations.DefaultFor(ext);
            bool active = handler.IsMoaView;
            if (active) { defaults++; names.Add(ext); }
            AutomationProperties.SetItemStatus(box, active ? "Windows 기본 앱" : "");
            string status = active ? "Windows 기본 앱 · 모아뷰" :
                handler.ProgId == null && handler.Executable == null ? "Windows 기본 앱 미확인" : "현재 기본 앱 · 다른 앱";
            box.ToolTip = $"{ext}  ·  {status}" +
                (active && handler.Executable != null ? "\n" + handler.Executable : "");
        }
        AssociationDefaults.Text = $"등록 {_registered.Extensions.Length}개   ·   기본 {defaults}개";
        AssociationDefaults.ToolTip = defaults == 0 ? "모아뷰로 열리는 기본 확장자가 없습니다." : string.Join("  ", names);
    }

    private bool RegistrationMoved => _registered.Executable != null &&
        !string.Equals(_registered.Executable, Associations.Executable, StringComparison.OrdinalIgnoreCase);

    private void UpdateTypeCounts()
    {
        int photos = FileAssociations.Pictures.Count(type => _extensionBoxes[type].IsChecked == true);
        int videos = FileAssociations.Videos.Count(type => _extensionBoxes[type].IsChecked == true);
        PictureTypesLabel.Text = $"사진  {photos} / {FileAssociations.Pictures.Length}";
        MovieTypesLabel.Text = $"동영상  {videos} / {FileAssociations.Videos.Length}";
        PictureTypesButton.Content = photos == FileAssociations.Pictures.Length ? "사진 해제" : "사진 전체";
        MovieTypesButton.Content = videos == FileAssociations.Videos.Length ? "영상 해제" : "영상 전체";
        int raw = FileAssociations.Raw.Count(type => _extensionBoxes[type].IsChecked == true);
        RawTypesLabel.Text = $"카메라 RAW  {raw} / {FileAssociations.Raw.Length}";
        RawTypesButton.Content = raw == FileAssociations.Raw.Length ? "RAW 해제" : "RAW 전체";
        int ebooks = FileAssociations.Ebooks.Count(type => _extensionBoxes[type].IsChecked == true);
        EbookTypesLabel.Text = $"전자책  {ebooks} / {FileAssociations.Ebooks.Length}";
        EbookTypesButton.Content = ebooks == FileAssociations.Ebooks.Length ? "전자책 해제" : "전자책 전체";
        int total = photos + videos + raw + ebooks;
        RegisterTypes.IsEnabled = total != 0 || _registered.Executable != null;
        LinkNewVersions.IsEnabled = total > 0;
        bool same = total == _registered.Extensions.Length && _registered.Extensions.All(e => _extensionBoxes[e].IsChecked == true);
        bool apply = total > 0 && (!same || RegistrationMoved || LinkNewVersions.IsChecked != (_registered.FollowFrom != null));
        RegisterTypes.Content = total == 0 && _registered.Executable != null ? "모든 등록 해제" :
            total == 0 ? "확장자를 선택하세요" :
            RegistrationMoved && same ? "기존 연결을 이 버전으로 이전" : $"선택한 {total}개 등록만 적용";
        DefaultAppsButton.IsEnabled = true;
        DefaultAppsButton.Content = !apply ? "Windows 기본 앱 설정 열기 ↗" :
            RegistrationMoved && same ? "이 버전으로 이전 후 기본 앱 설정 ↗" : "등록 후 Windows 기본 앱 설정 열기 ↗";
    }

    private void AssociationCommand(string action)
    {
        if (!AssociationPanel.IsVisible) return;
        try
        {
            if (action == "RefreshTypes") { RefreshDefaults(); return; }
            if (action is "RegisterTypes" or "DefaultApps")
            {
                string[] selected = _extensionBoxes.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToArray();
                bool follow = LinkNewVersions.IsChecked == true;
                bool goToSettings = action == "DefaultApps";
                int removed = _registered.Extensions.Except(selected).Count();
                bool changed = removed > 0 || selected.Length != _registered.Extensions.Length ||
                    RegistrationMoved || follow != (_registered.FollowFrom != null);
                if (!goToSettings || (selected.Length > 0 && changed))
                {
                    if (removed > 0)
                    {
                        var message = selected.Length == 0 ? "모아뷰를 연결 프로그램 목록에서 제거할까요?" :
                            $"선택을 해제한 {removed}개 확장자의 모아뷰 등록을 지울까요?";
                        if (MessageBox.Show(this, message + "\n해제한 항목은 Windows에서 기본 앱을 다시 선택해야 할 수 있습니다.",
                            "파일 연결", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    }
                    Associations.Apply(selected, follow);
                    ShowAssociations();
                    Notify(selected.Length == 0 ? "연결 프로그램 등록을 해제했습니다." :
                        $"연결 프로그램에 {selected.Length}개를 등록했습니다. 기본 앱은 Windows에서 선택합니다.");
                }
                if (goToSettings) Associations.ShowSettings(_registered.Executable != null);
                return;
            }
            string[] group = action switch
            {
                "PictureTypes" => FileAssociations.Pictures,
                "MovieTypes" => FileAssociations.Videos,
                "RawTypes" => FileAssociations.Raw,
                "EbookTypes" => FileAssociations.Ebooks,
                _ => FileAssociations.Formats
            };
            bool enable = action == "SelectAllTypes" || action != "ClearTypes" && group.Any(e => _extensionBoxes[e].IsChecked != true);
            foreach (string ext in group) _extensionBoxes[ext].IsChecked = enable;
            UpdateTypeCounts();
        }
        catch (InvalidOperationException ex) { AssociationMessage.Text = ex.Message; }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            AssociationMessage.Text = action == "DefaultApps" ? "Windows 설정에서 앱 › 기본 앱을 열어 주세요." :
                "등록하지 못했습니다. 앱 경로와 현재 사용자의 쓰기 권한을 확인해 주세요.";
        }
    }
}
