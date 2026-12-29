{ Custom pages for the per-user installer. Only standard Windows controls handle input. }
const
  LastFormatGroup = 4;
  SurfaceColor = $1D1917;
  TileColor = $292523;
  SecondaryColor = $BCB5B0;
  TextColor = $F7F5F4;
  Mint = $C0E892;
  LineColor = $403938;

var
  Basics, Associations, Media: TWizardPage;
  Steps: array[0..2] of TLabel;
  StepMark: TPanel;
  StartMenu, Desktop, AutoUpdates, Defaults: TNewCheckBox;
  GroupChecks: array[0..LastFormatGroup] of TNewCheckBox;
  GroupSummary: array[0..LastFormatGroup] of TLabel;
  GroupDetails: array[0..LastFormatGroup] of TNewButton;
  Groups: array[0..LastFormatGroup] of TStringList;
  Registered, Additions: TStringList;
  FormatHeading, FormatDetail: TLabel;
  MoveOnlyButton: TNewButton;
  MoveOnly, UpdatingFormats: Boolean;
  SourcePath, LicenseList: TNewComboBox;
  SourceFolders: TStringList;
  LicenseText: TNewMemo;
  NoticeLines: TArrayOfString;
  LicenseButton, BackgroundButton: TNewButton;
  SearchStatus: TLabel;
  SearchLimit: Int64;
  Remaining: Integer;
  UseWindows, UseExtensions: TNewRadioButton;
  MediaNotice, BasicDetail, FinishedStatus, TransferTitle, TransferHint, TransferStatus: TLabel;
  BackgroundEvent: THandle;
  MediaResult: String;

function RoundShape(Left, Top, Right, Bottom, RadiusX, RadiusY: Integer): THandle;
  external 'CreateRoundRectRgn@gdi32.dll stdcall';
function ApplyShape(Window: HWND; Region: THandle; Redraw: Boolean): Integer;
  external 'SetWindowRgn@user32.dll stdcall';

function NewEvent(Sec: NativeUInt; Manual, Initial: Boolean; Name: String): THandle;
  external 'CreateEventW@kernel32.dll stdcall';
function SignalEvent(Handle: THandle): Boolean;
  external 'SetEvent@kernel32.dll stdcall';
function ReleaseEvent(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function Area(Parent: TWinControl; X, Y, W, H: Integer; Shade: TColor): TPanel;
begin
  Result := TPanel.Create(WizardForm);
  Result.Parent := Parent;
  Result.SetBounds(X, ScaleY(Y), W, ScaleY(H));
  Result.BevelOuter := bvNone;
  Result.ParentBackground := False;
  Result.StyleElements := [];
  Result.Color := Shade;
  Result.Caption := '';
  if (Shade = TileColor) and (H > 30) then
    ApplyShape(Result.Handle, RoundShape(0, 0, W + 1, ScaleY(H) + 1, ScaleX(16), ScaleY(16)), True);
end;

function Note(Parent: TWinControl; X, Y, W, H, Size: Integer; Shade: TColor;
    Bold: Boolean; const Text: String): TLabel;
begin
  Result := TLabel.Create(WizardForm);
  Result.Parent := Parent;
  Result.AutoSize := False;
  Result.Transparent := True;
  Result.ShowAccelChar := False;
  Result.WordWrap := True;
  Result.StyleElements := Result.StyleElements - [seFont];
  Result.Font.Name := 'Malgun Gothic';
  Result.Font.Size := Size;
  Result.Font.Color := Shade;
  if Bold then Result.Font.Style := [fsBold] else Result.Font.Style := [];
  Result.SetBounds(X, ScaleY(Y), W, ScaleY(H));
  Result.Caption := Text;
end;

function Choice(Parent: TPanel; X, Y, W: Integer; const Title: String; Checked: Boolean): TNewCheckBox;
begin
  Result := TNewCheckBox.Create(WizardForm);
  Result.Parent := Parent;
  Result.StyleElements := Result.StyleElements - [seFont];
  Result.Font.Name := 'Malgun Gothic';
  Result.Font.Size := 10;
  Result.Font.Style := [fsBold];
  Result.Font.Color := TextColor;
  Result.Color := Parent.Color;
  Result.SetBounds(X, ScaleY(Y), W, ScaleY(25));
  Result.Caption := '  ' + Title;
  Result.Checked := Checked;
end;

function ActionButton(Parent: TWinControl; X, Y, W: Integer; const Caption: String;
    Handler: TNotifyEvent): TNewButton;
begin
  Result := TNewButton.Create(WizardForm);
  Result.Parent := Parent;
  Result.SetBounds(X, ScaleY(Y), W, ScaleY(30));
  Result.Caption := Caption;
  Result.OnClick := Handler;
end;

procedure Title(Page: TWizardPage; const Heading, Hint: String);
begin
  Page.Surface.StyleElements := [];
  Page.Surface.Color := SurfaceColor;
  Note(Page.Surface, 0, 10, Page.SurfaceWidth, 36, 18, TextColor, True, Heading);
  Note(Page.Surface, 0, 53, Page.SurfaceWidth, 34, 10, SecondaryColor, False, Hint);
end;

function LocalDriveKind(Root: String): Cardinal;
  external 'GetDriveTypeW@kernel32.dll stdcall';
function Uptime: Int64;
  external 'GetTickCount64@kernel32.dll stdcall';

function PlainLocalPath(const Path: String): Boolean;
var Parent: String; Attr: Cardinal;
begin
  Result := False;
  if (Length(Path) < 3) or (Copy(Path, 2, 2) <> ':\') or (Pos('"', Path) <> 0) then Exit;
  if LocalDriveKind(Copy(Path, 1, 3)) <> 3 then Exit;
  Parent := Path;
  while Length(Parent) > 3 do begin
    Attr := ReadAttributes(Parent);
    { Do not follow junctions or hydrate offline/cloud content during discovery. }
    if (Attr = $FFFFFFFF) or ((Attr and $441400) <> 0) then Exit;
    Parent := ExtractFileDir(Parent);
  end;
  Result := True;
end;

function HasData(const Folder: String; Automatic: Boolean): Boolean;
var Base, Data: String;
begin
  Result := False;
  if (Folder = '') or (Pos('"', Folder) <> 0) or (Pos('\\', Folder) = 1) then Exit;
  Base := AddBackslash(Folder);
  if Automatic then begin
    if not PlainLocalPath(Folder) or not FileExists(Base + 'MoaView.exe') or
      FileExists(Base + 'MoaView.install') then Exit;
  end;
  if (not Automatic) and (CompareText(ExtractFileName(Folder), 'Data') = 0) then Data := Base
  else Data := Base + 'Data\';
  if not DirExists(Data) or IsLink(Folder) or IsLink(RemoveBackslashUnlessRoot(Data)) then Exit;
  Result := FileExists(Data + 'settings.json') or FileExists(Data + 'library.sqlite') or
    DirExists(Data + 'Playback\video-3.0.24-945159fc5b-v1');
end;

function AddSource(const Folder: String): Integer;
var Caption, Parent: String;
begin
  Result := SourceFolders.IndexOf(Folder);
  if Result >= 0 then Exit;
  Parent := ExtractFileDir(Folder);
  Caption := ExtractFileName(Folder);
  if Length(Caption) > 30 then Caption := Copy(Caption, 1, 12) + '…' + Copy(Caption, Length(Caption) - 14, 15);
  if Length(Parent) > 30 then Parent := Copy(Parent, 1, 3) + '…' + Copy(Parent, Length(Parent) - 24, 25);
  Result := SourceFolders.Add(Folder);
  SourcePath.Items.Add(Caption + '    ·    ' + Parent);
end;

function SelectedSource: String;
begin
  Result := '';
  if (SourcePath <> nil) and (SourcePath.ItemIndex > 0) then Result := SourceFolders[SourcePath.ItemIndex];
end;

procedure AddCandidate(const Path: String);
var Folder: String;
begin
  Folder := RemoveBackslashUnlessRoot(Path);
  if (SourcePath.Items.Count < 33) and (SourceFolders.IndexOf(Folder) < 0) and HasData(Folder, True) then
    AddSource(Folder);
end;

procedure ScanChildren(const Root, Mask: String; Depth: Integer);
var Entry: TFindRec; Child: String;
begin
  if (Remaining <= 0) or (Uptime >= SearchLimit) or not PlainLocalPath(Root) then Exit;
  if FindFirst(AddBackslash(Root) + Mask, Entry) then
  try
    repeat
      if (Remaining <= 0) or (Uptime >= SearchLimit) then Break;
      if ((Entry.Attributes and $10) <> 0) and ((Entry.Attributes and $441406) = 0) and
          (Entry.Name <> '.') and (Entry.Name <> '..') then begin
        Remaining := Remaining - 1;
        Child := AddBackslash(Root) + Entry.Name;
        AddCandidate(Child);
        if Depth > 1 then ScanChildren(Child, '*MoaView*', Depth - 1);
      end;
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

procedure FindPortable;
var Owner, Source, Profile, Downloads, Root: String; I: Integer;
begin
  Source := ExpandConstant('{src}');
  Profile := GetEnv('USERPROFILE');
  SourceFolders := TStringList.Create;
  SourceFolders.Add('');
  SourcePath.Items.Add('새로 시작  ·  가져오지 않음');
  SourcePath.ItemIndex := 0;
  SearchLimit := Uptime + 1600;
  Remaining := 600;
  { Fast paths first. Check for a local portable EXE and data, never run it. }
  AddCandidate(Source);
  if RegQueryStringValue(HKCU, 'Software\MoaView\Capabilities', 'MoaViewExecutable', Owner) then
    AddCandidate(ExtractFileDir(Owner));
  ScanChildren(Source, '*MoaView*', 2);
  if not WizardSilent then begin
    Downloads := '';
    RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders',
      '{374DE290-123F-4565-9164-39C4925E467B}', Downloads);
    StringChangeEx(Downloads, '%USERPROFILE%', Profile, True);
    if Downloads = '' then Downloads := AddBackslash(Profile) + 'Downloads';
    ScanChildren(Downloads, '*MoaView*', 2);
    ScanChildren(ExpandConstant('{userdesktop}'), '*MoaView*', 2);
    ScanChildren(ExpandConstant('{userdocs}'), '*MoaView*', 2);
    ScanChildren(Profile, '*MoaView*', 2);
    for I := 67 to 90 do begin
      if Uptime >= SearchLimit then Break;
      Root := Chr(I) + ':\';
      if LocalDriveKind(Root) = 3 then begin
        ScanChildren(Root, '*MoaView*', 2);
        ScanChildren(Root + 'PortableApps', '*MoaView*', 2);
        ScanChildren(Root + 'Apps', '*MoaView*', 2);
        ScanChildren(Root + 'Tools', '*MoaView*', 2);
      end;
    end;
    { Also recognize renamed folders in the common extraction locations. }
    ScanChildren(Source, '*', 1);
    ScanChildren(ExpandConstant('{userdesktop}'), '*', 1);
    ScanChildren(Downloads, '*', 1);
    ScanChildren(ExpandConstant('{userdocs}'), '*', 1);
  end;
  Log('MoaView portable candidates ' + IntToStr(SourcePath.Items.Count - 1));
  if SourcePath.Items.Count > 1 then
    SearchStatus.Caption := '자동 검색으로 ' + IntToStr(SourcePath.Items.Count - 1) +
      '곳을 찾았습니다. 설정과 보관함을 가져올 폴더를 선택하세요.'
  else SearchStatus.Caption := '등록 경로와 주요 폴더에서 찾지 못했습니다. 찾아보기로 직접 선택할 수 있습니다.';
end;

function ImportSelected: Boolean;
begin
  Result := (SourcePath <> nil) and (SourcePath.ItemIndex > 0);
end;

procedure SelectedFolder(Sender: TObject);
begin
  if ImportSelected then begin
    SourcePath.Hint := SelectedSource;
    SearchStatus.Caption := '설정·보관함·호환 미디어 확장을 복사하고 기존 모아뷰 연결도 함께 이전합니다.';
  end else begin
    SourcePath.Hint := '';
    SearchStatus.Caption := '설정과 보관함을 가져오려면 목록에서 선택하거나 찾아보기를 누르세요.';
  end;
end;

procedure ChooseFolder(Sender: TObject);
var Folder: String; Index: Integer;
begin
  Folder := '';
  if ImportSelected then Folder := SelectedSource;
  if not BrowseForFolder('포터블 모아뷰가 있는 폴더 또는 그 안의 Data 폴더를 선택하세요.', Folder, False) then Exit;
  Folder := RemoveBackslashUnlessRoot(Folder);
  if not HasData(Folder, False) then begin
    MsgBox('가져올 설정, 보관함 또는 호환되는 미디어 확장을 찾지 못했습니다.', mbError, MB_OK);
    Exit;
  end;
  Index := AddSource(Folder);
  SourcePath.ItemIndex := Index;
  SelectedFolder(nil);
end;

procedure BuildBasics;
var Box: TPanel; W, Inside: Integer;
begin
  Basics := CreateCustomPage(wpSelectDir, '기본 설정', '');
  W := Basics.SurfaceWidth;
  Inside := W - ScaleX(40);
  Title(Basics, '모아뷰를 설치합니다', '현재 Windows 계정에 설치합니다. 관리자 권한은 필요하지 않습니다.');
  Box := Area(Basics.Surface, 0, 85, W, 57, TileColor);
  Note(Box, ScaleX(20), 20, ScaleX(110), 22, 10, Mint, True, '바로 가기');
  StartMenu := Choice(Box, ScaleX(160), 16, ScaleX(184), '시작 메뉴', GetPreviousData('StartMenu', '1') = '1');
  Desktop := Choice(Box, ScaleX(373), 16, W - ScaleX(393), '바탕 화면', GetPreviousData('Desktop', '0') = '1');
  Box := Area(Basics.Surface, 0, 153, W, 115, TileColor);
  if CanImport then begin
    Note(Box, ScaleX(20), 11, Inside, 24, 10, Mint, True, '포터블 데이터');
    SearchStatus := Note(Box, ScaleX(20), 39, Inside, 30, 9, SecondaryColor, False, '이전 설치 위치를 확인하고 있습니다.');
    SourcePath := TNewComboBox.Create(WizardForm);
    SourcePath.Parent := Box;
    SourcePath.Style := csDropDownList;
    SourcePath.DropDownCount := 6;
    SourcePath.SetBounds(ScaleX(20), ScaleY(72), Inside - ScaleX(111), ScaleY(26));
    SourcePath.ShowHint := True;
    FindPortable;
    SourcePath.OnChange := @SelectedFolder;
    ActionButton(Box, W - ScaleX(120), 68, ScaleX(100), '찾아보기…', @ChooseFolder);
  end else begin
    Note(Box, ScaleX(20), 18, Inside, 28, 11, Mint, True, '기존 사용자 데이터 유지');
    Note(Box, ScaleX(20), 51, Inside, 55, 10, SecondaryColor, False,
      '이 PC에 저장된 설정, 보관함과 미디어 확장을 계속 사용합니다.'#13#10 +
      '기존 데이터는 설치하거나 제거할 때 덮어쓰지 않습니다.');
  end;
  Box := Area(Basics.Surface, 0, 279, W, 73, TileColor);
  AutoUpdates := Choice(Box, ScaleX(20), 9, Inside, '모아뷰를 시작할 때 새 버전 확인',
    FileExists(ProfileDirectory + '\automatic-update-check') or
    (not WizardSilent and CanImport and not FileExists(AddBackslash(WizardDirValue) + 'MoaView.install')));
  Note(Box, ScaleX(42), 41, Inside - ScaleX(22), 25, 9, SecondaryColor, False,
    'GitHub에서 정식 버전을 확인합니다. 종료 시 자동 설치는 설정(F2)에서 켤 수 있습니다.');
  Note(Basics.Surface, 0, 365, ScaleX(86), 24, 9, SecondaryColor, True, '설치 위치');
  if CompareText(WizardDirValue, ExpandConstant('{localappdata}\Programs\MoaView')) = 0 then
    Note(Basics.Surface, ScaleX(86), 365, W - ScaleX(86), 24, 9, SecondaryColor, False, '%LOCALAPPDATA%\Programs\MoaView')
  else
    Note(Basics.Surface, ScaleX(86), 365, W - ScaleX(86), 24, 9, SecondaryColor, False, WizardDirValue);
end;

#include "SetupAssociations.iss"

function PlayOption(Parent: TPanel; Y: Integer; const Text: String): TNewRadioButton;
begin
  Result := TNewRadioButton.Create(WizardForm);
  Result.Parent := Parent;
  Result.StyleElements := Result.StyleElements - [seFont];
  Result.Font.Name := 'Malgun Gothic';
  Result.Font.Size := 11;
  Result.Font.Style := [fsBold];
  Result.Font.Color := TextColor;
  Result.SetBounds(ScaleX(20), ScaleY(Y), Parent.Width - ScaleX(210), ScaleY(26));
  Result.Caption := '  ' + Text;
end;

procedure MediaSelection(Sender: TObject);
begin
  if UseExtensions.Checked then begin
    MediaNotice.Font.Color := Mint;
    MediaNotice.Caption := '설치를 시작하면 NuGet.org와 GitHub의 FFmpeg-Builds에서 내려받아 검증합니다.'#13#10 +
      '공급자 라이선스가 적용됩니다. 사진과 동영상은 전송하지 않습니다.';
  end else begin
    MediaNotice.Font.Color := SecondaryColor;
    MediaNotice.Caption := '지금 선택하지 않아도 모아뷰 설정(F2)에서 미디어 확장을 설치할 수 있습니다.';
  end;
end;

procedure BuildMedia;
var W: Integer; Box: TPanel; Amount: TLabel;
begin
  Media := CreateCustomPage(Associations.ID, '미디어', '');
  W := Media.SurfaceWidth;
  Title(Media, '미디어 재생 방식을 선택하세요', 'WebP, AVIF, 카메라 RAW 사진은 두 방식 모두 지원합니다.');
  Box := Area(Media.Surface, 0, 88, W, 191, TileColor);
  UseWindows := PlayOption(Box, 16, 'Windows 기본 재생');
  UseWindows.Checked := True;
  BasicDetail := Note(Box, ScaleX(43), 51, W - ScaleX(60), 36, 9, SecondaryColor, False,
    '이 PC의 코덱으로 영상과 음악, HEIC 사진을 엽니다.');
  Amount := Note(Box, W - ScaleX(196), 20, ScaleX(174), 26, 9, SecondaryColor, True, '추가 다운로드 없음');
  Amount.Alignment := taRightJustify;
  Area(Box, ScaleX(20), 89, W - ScaleX(40), 1, LineColor);
  UseExtensions := PlayOption(Box, 106, '미디어 확장 설치');
  Note(Box, ScaleX(43), 141, W - ScaleX(60), 45, 9, SecondaryColor, False,
    '추가 영상 코덱, 외부 자막, 정밀 프레임 이동과 HEIC 확장 디코딩을 지원합니다.');
  Amount := Note(Box, W - ScaleX(196), 110, ScaleX(174), 26, 9, Mint, True, '약 227 MB');
  Amount.Alignment := taRightJustify;
  MediaNotice := Note(Media.Surface, 0, 293, W, 48, 9, SecondaryColor, False, '');
  Note(Media.Surface, 0, 345, W, 41, 9, SecondaryColor, False,
    'LibRaw · LibVLCSharp(LGPL 2.1), libheif(LGPL 3) 등을 사용합니다. 왼쪽 아래에서 원문을 읽을 수 있습니다.');
  UseWindows.OnClick := @MediaSelection;
  UseExtensions.OnClick := @MediaSelection;
  MediaSelection(nil);
end;

procedure SetStep(Index: Integer);
var I: Integer;
begin
  StepMark.Left := Steps[Index].Left;
  StepMark.Width := ScaleX(89);
  for I := 0 to 2 do begin
    if I = Index then Steps[I].Font.Color := Mint
    else Steps[I].Font.Color := SecondaryColor;
  end;
end;

procedure ChooseLicense(Sender: TObject);
var I, Index: Integer; Section: Boolean; Lines: TStringList;
begin
  Index := -1;
  Section := False;
  Lines := TStringList.Create;
  try
    for I := 0 to GetArrayLength(NoticeLines) - 1 do begin
      if Pos('=== MoaView notice: ', NoticeLines[I]) = 1 then begin
        if Section then Break;
        Index := Index + 1;
        Section := Index = LicenseList.ItemIndex;
      end else if Section then Lines.Add(NoticeLines[I]);
    end;
    LicenseText.Text := Lines.Text;
  finally
    Lines.Free;
  end;
  LicenseText.SelStart := 0;
  LicenseText.SelLength := 0;
end;

procedure ShowLicenses(Sender: TObject);
var Dialog: TSetupForm; Close: TNewButton; W, I: Integer; FileName: String;
begin
  if GetArrayLength(NoticeLines) = 0 then begin
    ExtractTemporaryFile('MoaView-Notices.txt');
    if not LoadStringsFromFile(ExpandConstant('{tmp}\MoaView-Notices.txt'), NoticeLines) then begin
      MsgBox('라이선스 원문을 읽지 못했습니다. 설치 후 licenses 폴더에서 확인할 수 있습니다.', mbError, MB_OK);
      Exit;
    end;
  end;
  Dialog := CreateCustomForm(ScaleX(680), ScaleY(465), True, True);
  try
    Dialog.Caption := 'MoaView  ·  라이선스 및 오픈소스 고지';
    W := Dialog.ClientWidth - ScaleX(40);
    LicenseList := TNewComboBox.Create(Dialog);
    LicenseList.Parent := Dialog;
    LicenseList.Style := csDropDownList;
    LicenseList.SetBounds(ScaleX(20), ScaleY(20), W, ScaleY(28));
    LicenseList.DropDownCount := 12;
    for I := 0 to GetArrayLength(NoticeLines) - 1 do
      if Pos('=== MoaView notice: ', NoticeLines[I]) = 1 then begin
        FileName := Copy(NoticeLines[I], Length('=== MoaView notice: ') + 1, MaxInt);
        if FileName = 'COMPONENTS.txt' then FileName := '구성 요소와 라이선스, 소스 및 교체 안내';
        LicenseList.Items.Add(FileName);
      end;
    LicenseText := TNewMemo.Create(Dialog);
    LicenseText.Parent := Dialog;
    LicenseText.ScrollBars := ssVertical;
    LicenseText.ReadOnly := True;
    LicenseText.WordWrap := True;
    LicenseText.SetBounds(ScaleX(20), ScaleY(60), W, ScaleY(335));
    LicenseList.ItemIndex := 0;
    LicenseList.OnChange := @ChooseLicense;
    ChooseLicense(nil);
    Close := TNewButton.Create(Dialog);
    Close.Parent := Dialog;
    Close.Caption := '닫기';
    Close.SetBounds(W - ScaleX(75), ScaleY(412), ScaleX(95), ScaleY(32));
    Close.ModalResult := mrOk;
    Close.Cancel := True;
    Close.Default := True;
    Dialog.ShowModal;
  finally
    Dialog.Free;
  end;
end;

procedure ContinueInBackground(Sender: TObject);
begin
  if (BackgroundEvent <> 0) and SignalEvent(BackgroundEvent) then begin
    BackgroundButton.Enabled := False;
    TransferStatus.Caption := '백그라운드로 전환하고 있습니다.';
  end;
end;

procedure BuildProgress;
var Box: TPanel; W, Inside: Integer;
begin
  W := WizardForm.InstallingPage.ClientWidth;
  Inside := W - ScaleX(40);
  TransferTitle := Note(WizardForm.InstallingPage, 0, 10, W, 36, 18, TextColor, True, '모아뷰를 설치하고 있습니다');
  TransferHint := Note(WizardForm.InstallingPage, 0, 53, W, 34, 10, SecondaryColor, False,
    '설치한 파일을 확인하고 선택한 설정을 적용합니다.');
  Box := Area(WizardForm.InstallingPage, 0, 88, W, 146, TileColor);
  WizardForm.StatusLabel.Parent := Box;
  WizardForm.StatusLabel.Font.Size := 11;
  WizardForm.StatusLabel.Font.Style := [fsBold];
  WizardForm.StatusLabel.SetBounds(ScaleX(20), ScaleY(19), Inside, ScaleY(30));
  WizardForm.ProgressGauge.Parent := Box;
  WizardForm.ProgressGauge.SetBounds(ScaleX(20), ScaleY(61), Inside, ScaleY(12));
  TransferStatus := Note(Box, ScaleX(20), 95, Inside, 38, 10, Mint, False, 'MoaView   ·   Windows x64');
  BackgroundButton := ActionButton(WizardForm.InstallingPage, W - ScaleX(170), 250, ScaleX(170),
    '백그라운드에서 진행', @ContinueInBackground);
  BackgroundButton.Hide;
end;

procedure BuildFinish;
var Box: TPanel; W, Inside: Integer;
begin
  WizardForm.WizardBitmapImage2.Hide;
  WizardForm.FinishedHeadingLabel.Hide;
  WizardForm.FinishedLabel.Hide;
  W := WizardForm.FinishedPage.ClientWidth;
  Inside := W - ScaleX(80);
  Note(WizardForm.FinishedPage, ScaleX(86), 28, Inside - ScaleX(45), 32, 14, TextColor, True, 'MoaView');
  Note(WizardForm.FinishedPage, ScaleX(193), 36, ScaleX(128), 25, 9, SecondaryColor, False, 'v{#AppVersion}');
  Note(WizardForm.FinishedPage, ScaleX(40), 98, Inside, 46, 18, TextColor, True, '모아뷰 설치를 마쳤습니다');
  FinishedStatus := Note(WizardForm.FinishedPage, ScaleX(40), 148, Inside, 52, 10, Mint, False, '');
  Box := Area(WizardForm.FinishedPage, ScaleX(40), 212, Inside, 104, TileColor);
  Note(Box, ScaleX(20), 16, Inside - ScaleX(40), 30, 11, TextColor, True, '사진이나 폴더를 창에 끌어 놓으세요');
  Note(Box, ScaleX(20), 58, Inside - ScaleX(40), 36, 10, SecondaryColor, False,
    'Ctrl + O    파일 열기                ←  →    이전 · 다음                F2    설정');
  WizardForm.RunList.Font.Size := 10;
  WizardForm.RunList.SetBounds(ScaleX(40), ScaleY(346), Inside, ScaleY(90));
end;

#include "UpdateWizard.iss"

procedure InitializeWizard;
var Top: TPanel; W, Left: Integer;
begin
  WizardForm.StyleElements := WizardForm.StyleElements - [seClient];
  WizardForm.Color := SurfaceColor;
  if SelectUpdateFlow then begin
    BuildUpdateWindow;
    Exit;
  end;
  WizardForm.InnerPage.StyleElements := [];
  WizardForm.InnerPage.Color := SurfaceColor;
  WizardForm.InstallingPage.StyleElements := [];
  WizardForm.InstallingPage.Color := SurfaceColor;
  WizardForm.FinishedPage.StyleElements := [];
  WizardForm.FinishedPage.Color := SurfaceColor;
  W := WizardForm.ClientWidth - ScaleX(40);
  WizardForm.CancelButton.SetBounds(W - ScaleX(92), WizardForm.CancelButton.Top - ScaleY(4), ScaleX(92), ScaleY(30));
  WizardForm.NextButton.SetBounds(W - ScaleX(207), WizardForm.CancelButton.Top, ScaleX(105), ScaleY(30));
  WizardForm.BackButton.SetBounds(W - ScaleX(309), WizardForm.CancelButton.Top, ScaleX(92), ScaleY(30));
  Top := WizardForm.MainPanel;
  Top.StyleElements := [];
  Top.ParentBackground := False;
  Top.Color := SurfaceColor;
  WizardForm.PageNameLabel.Hide;
  WizardForm.PageDescriptionLabel.Hide;
  WizardForm.WizardSmallBitmapImage.SetBounds(ScaleX(40), ScaleY(16), ScaleY(34), ScaleY(34));
  WizardForm.WizardSmallBitmapImage.Stretch := True;
  Note(Top, ScaleX(86), 18, ScaleX(110), 32, 14, TextColor, True, 'MoaView');
  Note(Top, ScaleX(193), 26, ScaleX(105), 25, 9, SecondaryColor, False, 'v{#AppVersion}');
  Left := Top.ClientWidth - ScaleX(356);
  Steps[0] := Note(Top, Left, 23, ScaleX(105), 25, 10, Mint, True, '01   기본 설정');
  Steps[1] := Note(Top, Left + ScaleX(118), 23, ScaleX(105), 25, 10, SecondaryColor, True, '02   파일 연결');
  Steps[2] := Note(Top, Left + ScaleX(237), 23, ScaleX(107), 25, 10, SecondaryColor, True, '03   미디어');
  StepMark := Area(Top, Left, 0, ScaleX(89), 2, Mint);
  StepMark.Top := Top.ClientHeight - ScaleY(2);
  LicenseButton := ActionButton(WizardForm, ScaleX(40), 0, ScaleX(170), '라이선스 및 오픈소스', @ShowLicenses);
  LicenseButton.Top := WizardForm.NextButton.Top;
  BuildBasics;
  BuildAssociations;
  BuildMedia;
  BuildProgress;
  BuildFinish;
  if WizardSilent then begin
    if ExpandConstant('{param:MOAUPDATE|}') = '' then begin
      StartMenu.Checked := False;
      Desktop.Checked := False;
    end;
    if ExpandConstant('{param:UPDATES|}') = '1' then AutoUpdates.Checked := True
    else if ExpandConstant('{param:UPDATES|}') = '0' then AutoUpdates.Checked := False;
    if ExpandConstant('{param:MEDIA|0}') = '1' then UseExtensions.Checked := True;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var Selected: String;
begin
  Result := True;
  if CurPageID = wpFinished then begin
    if WizardForm.NextButton.Visible and WizardForm.NextButton.Enabled and not WizardForm.CancelButton.Visible then
      Log('MoaView Finish invoked, Cancel hidden');
  end;
  if InPlaceUpdate then Exit;
  if (CurPageID = Basics.ID) and ImportSelected then begin
    Selected := SelectedSource;
    Result := HasData(Selected, False);
    if not Result then MsgBox('기존 MoaView.exe와 Data 폴더가 있는 로컬 폴더를 선택하세요.', mbError, MB_OK);
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if InPlaceUpdate then begin
    ShowUpdatePage(CurPageID);
    Exit;
  end;
  LicenseButton.Visible := (CurPageID = Basics.ID) or (CurPageID = Associations.ID) or (CurPageID = Media.ID);
  if CurPageID = Basics.ID then SetStep(0)
  else if CurPageID = Associations.ID then begin
    SetStep(1);
    ShowRegisteredFormats;
  end
  else if CurPageID = Media.ID then begin
    SetStep(2);
    WizardForm.NextButton.Caption := '설치 시작(&I)';
    if ImportSelected or DirExists(ProfileDirectory + '\Playback') then begin
      UseWindows.Caption := '  기존 재생 설정 유지';
      BasicDetail.Caption := '설치된 미디어 확장이 있으면 재사용하고, 없으면 Windows 코덱을 사용합니다.';
    end else begin
      UseWindows.Caption := '  Windows 기본 재생';
      BasicDetail.Caption := '이 PC의 코덱으로 영상과 음악, HEIC 사진을 엽니다.';
    end;
  end else if CurPageID = wpInstalling then begin
    SetStep(2);
    WizardForm.FilenameLabel.Hide;
  end else if CurPageID = wpFinished then begin
    WizardForm.WizardSmallBitmapImage.Parent := WizardForm.FinishedPage;
    WizardForm.WizardSmallBitmapImage.Top := ScaleY(26);
    FinishedStatus.Caption := MediaResult;
    WizardForm.BackButton.Hide;
    WizardForm.CancelButton.Hide;
    WizardForm.NextButton.Caption := '마침(&F)';
    WizardForm.NextButton.Enabled := True;
    WizardForm.NextButton.Show;
    WizardForm.NextButton.Default := True;
    Log('MoaView reached native finish page');
    WizardForm.RunList.Left := ScaleX(40);
    WizardForm.RunList.Top := ScaleY(346);
  end;
end;

function SelectedStartMenu: Boolean;
begin
  Result := not InPlaceUpdate and StartMenu.Checked;
end;

function SelectedDesktop: Boolean;
begin
  Result := not InPlaceUpdate and Desktop.Checked;
end;

function OpenDefaults: Boolean;
begin
  Result := not InPlaceUpdate and Defaults.Checked;
end;

function Flag(Box: TNewCheckBox): String;
begin
  if (Box <> nil) and Box.Enabled and Box.Checked then Result := '1' else Result := '0';
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  if InPlaceUpdate then begin
    SetPreviousData(PreviousDataKey, 'StartMenu', GetPreviousData('StartMenu', '1'));
    SetPreviousData(PreviousDataKey, 'Desktop', GetPreviousData('Desktop', '0'));
    Exit;
  end;
  SetPreviousData(PreviousDataKey, 'StartMenu', Flag(StartMenu));
  SetPreviousData(PreviousDataKey, 'Desktop', Flag(Desktop));
end;
