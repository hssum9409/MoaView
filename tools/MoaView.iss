; The public payload is extracted and audited by BuildInstaller.ps1.
[Setup]
AppId={code:AppIdentity}
UsePreviousLanguage=no
AppName=MoaView
AppVersion={#AppVersion}
AppVerName=MoaView {#AppVersion}
AppPublisher=MoaView
AppPublisherURL=https://github.com/hssum9409/MoaView
AppUpdatesURL=https://github.com/hssum9409/MoaView/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoTextVersion={#AppVersion}.0
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription=MoaView Setup (Update v1)
Uninstallable=not PortableUpdate
CreateUninstallRegKey=not PortableUpdate
UsePreviousAppDir=not PortableUpdate
DefaultDirName={localappdata}\Programs\MoaView
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=yes
DisableFinishedPage=no
PrivilegesRequired=lowest
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
AppMutex=Local\MoaView.Installed.Running
SetupMutex=Local\MoaView.Setup
CloseApplications=no
AllowCancelDuringInstall=no
RestartApplications=no
UninstallDisplayIcon={app}\MoaView.exe
UninstallDisplayName=MoaView
SetupIconFile=..\src\Viewer.App\MoaView.ico
WizardStyle=modern dark hidebevels
WizardSizePercent=150,145
WizardSmallImageFile={#Brand}
Compression=lzma2/fast
SolidCompression=yes
ExtraDiskSpaceRequired={#PayloadSize}
OutputBaseFilename=MoaView-{#AppVersion}-Setup-x64

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Messages]
SetupWindowTitle=MoaView 설치
ButtonNext=다음(&N)
ButtonBack=이전(&B)
ButtonFinish=마침(&F)

[Files]
Source: "{#Notices}"; DestDir: "{tmp}"; Flags: dontcopy nocompression
; Extract only into Inno's private temporary directory. Activation is transactional below.
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: dontcopy recursesubdirs
Source: "{#Marker}"; DestDir: "{app}"; Flags: dontcopy

[UninstallDelete]
; Explicit paths, never wildcards. Unknown files and all profile data survive removal.
#include UninstallList

[Icons]
Name: "{userprograms}\MoaView"; Filename: "{app}\MoaView.exe"; WorkingDir: "{app}"; Check: SelectedStartMenu
Name: "{userdesktop}\MoaView"; Filename: "{app}\MoaView.exe"; WorkingDir: "{app}"; Check: SelectedDesktop

[Run]
Filename: "{app}\MoaView.exe"; Parameters: "--setup-defaults"; Description: "Windows 기본 앱 설정 열기"; Flags: postinstall skipifsilent runhidden; Check: OpenDefaults
Filename: "{app}\MoaView.exe"; Description: "모아뷰 실행"; Flags: postinstall nowait skipifsilent; Check: not InPlaceUpdate

[UninstallRun]
Filename: "{app}\MoaView.exe"; Parameters: "--setup-remove"; RunOnceId: "RemoveMoaViewRegistration"; Flags: runhidden waituntilterminated skipifdoesntexist

[Code]
var
  Replaced, Written: TStringList;
  Backup: String;
  Committed, Upgrade: Boolean;

function ReadAttributes(Path: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function IsLink(const Path: String): Boolean;
var Attr: Cardinal;
begin
  Attr := ReadAttributes(Path);
  Result := (Attr <> $FFFFFFFF) and ((Attr and $400) <> 0);
end;

function VerificationRoot: String;
begin
  Result := GetEnv('MOAVIEW_SETUP_TEST_ROOT');
end;

function AppIdentity(Param: String): String;
begin
  if VerificationRoot <> '' then Result := 'MoaView.Verify' else Result := 'MoaView';
end;

function ProfileDirectory: String;
begin
  if VerificationRoot <> '' then Result := VerificationRoot + '\MoaView'
  else Result := ExpandConstant('{localappdata}\MoaView');
end;

{ One audited payload for both real updates and isolated installation tests.
  Refuse malformed fixtures before Setup can touch files or an uninstall entry. }
function InitializeSetup: Boolean;
var Root, Leaf: String; I: Integer;
begin
  Root := VerificationRoot;
  Result := (Root = '') and (ExpandConstant('{param:MOAVERIFY|}') = '');
  if Root = '' then Exit;
  Result := False;
  Leaf := ExtractFileName(Root);
  if not WizardSilent or (ExpandConstant('{param:MOAVERIFY|}') <> '1') or
    (CompareText(ExpandConstant('{param:DIR|}'), Root + '\설치 테스트') <> 0) or
    (Length(Leaf) <> 38) or (Copy(Leaf, 1, 6) <> 'setup-') or not DirExists(Root) or IsLink(Root) then Exit;
  for I := 7 to 38 do if Pos(Leaf[I], '0123456789abcdef') = 0 then Exit;
  Result := True;
end;

function CanImport: Boolean;
begin
  Result := not DirExists(ProfileDirectory);
end;

function HasRegistration: Boolean;
var Current: String;
begin
  Result := RegQueryStringValue(HKCU, 'Software\MoaView\Capabilities', 'MoaViewExecutable', Current) and
    (CompareText(Current, AddBackslash(WizardDirValue) + 'MoaView.exe') <> 0);
end;

#include "SetupWizard.iss"

function IsEmpty(const Path: String): Boolean;
var Entry: TFindRec;
begin
  Result := True;
  if FindFirst(AddBackslash(Path) + '*', Entry) then
  try
    repeat
      if (Entry.Name <> '.') and (Entry.Name <> '..') then begin
        Result := False;
        Exit;
      end;
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var App, Root: String; Marker: AnsiString; Existing, Incoming: Int64;
begin
  Result := '';
  App := ExpandConstant('{app}');
  if (VerificationRoot <> '') and (CompareText(App, VerificationRoot + '\설치 테스트') <> 0) then begin
    Result := '설치 검사 경로가 일치하지 않습니다.';
    Exit;
  end;
  Root := AddBackslash(App);
  Backup := Root + '.moaview-rollback';
  Upgrade := DirExists(App) and not IsEmpty(App);
  if IsLink(App) or DirExists(Backup) or FileExists(Backup) then
    Result := '설치 경로가 연결 폴더이거나 이전 복구 파일이 남아 있습니다. 폴더를 확인하세요.'
  else if ManualUpgrade and (not Upgrade or (PreviousVersion(App, False) <> UpdateOldVersion)) then
    Result := '기존 모아뷰 버전이나 폴더가 변경되었습니다. 업데이트를 다시 시작하세요.'
  else if (ExpandConstant('{param:MOAUPDATE|}') <> '') and (not InPlaceUpdate or not Upgrade or
    (CompareText(App, ExpandConstant('{param:DIR|}')) <> 0) or
    not FileExists(Root + 'SHA256SUMS.txt') or not FileExists(Root + 'MoaView.DecodeHost.exe') or
    not FileExists(Root + 'frames\MoaView.FrameReader.exe')) then
    Result := '업데이트할 모아뷰 폴더를 확인할 수 없습니다.'
  else if Upgrade then begin
    if PortableUpdate and ((ReadAttributes(Root + 'MoaView.install') <> $FFFFFFFF) or
       IsLink(Root + 'Data') or FileExists(Root + 'unins000.exe')) then
      Result := '모아뷰 포터블 폴더인지 확인하세요.'
    else if not PortableUpdate and (IsLink(Root + 'MoaView.install') or
       not LoadStringFromFile(Root + 'MoaView.install', Marker) or (Marker <> 'MoaView.PerUser.v1')) then
      Result := '모아뷰 설치판이 아닌 폴더에 덮어쓸 수 없습니다.'
    else if IsLink(Root + 'MoaView.exe') or not GetPackedVersion(Root + 'MoaView.exe', Existing) or
       not StrToVersion('{#AppVersion}.0', Incoming) or (ComparePackedVersion(Existing, Incoming) > 0) or
       (InPlaceUpdate and (ComparePackedVersion(Existing, Incoming) = 0)) then
      Result := '업데이트할 모아뷰 버전을 확인하세요.';
  end;
  if CheckForMutexes('Local\MoaView.Installed.Running') then
    Result := '열려 있는 모아뷰 창을 모두 닫은 뒤 다시 시도하세요.';
  if InPlaceUpdate and (Result <> '') then ShowUpdateProblem(Result);
end;

procedure PreserveOriginal(const Relative: String);
var Target, Parent, Saved, Root: String;
begin
  Root := AddBackslash(ExpandConstant('{app}'));
  Target := Root + Relative;
  Parent := Target;
  repeat
    if IsLink(Parent) then RaiseException('연결된 파일이나 폴더에 설치할 수 없습니다.');
    Parent := ExtractFileDir(Parent);
  until Length(Parent) < Length(Root);
  if not FileExists(Target) then Exit;
  Saved := AddBackslash(Backup) + Relative;
  if not Upgrade or not ForceDirectories(ExtractFileDir(Saved)) or not RenameFile(Target, Saved) then
    RaiseException('이전 파일을 보관하지 못했습니다. 모아뷰를 닫고 다시 시도하세요.');
  Replaced.Add(Relative);
end;

procedure Activate(const Stage, Relative: String);
var Target: String;
begin
  if CompareText(Relative, 'MoaView.exe') <> 0 then PreserveOriginal(Relative);
  Target := ExpandConstant('{app}\') + Relative;
  if not ForceDirectories(ExtractFileDir(Target)) or not CopyFile(Stage + Relative, Target, True) then
    RaiseException('모아뷰 파일을 설치하지 못했습니다. 폴더 권한과 디스크 공간을 확인하세요.');
  Written.Add(Relative);
end;

function RunViewer(const Args: String): Boolean;
var Code: Integer;
begin
  Result := Exec(ExpandConstant('{app}\MoaView.exe'), Args, ExpandConstant('{app}'), SW_HIDE,
    ewWaitUntilTerminated, Code) and (Code = 0);
end;

procedure InstallPayload;
var Manifest, Stage, Line, Relative, Root: String; Lines: TArrayOfString; I, Count: Integer;
begin
  UpdateProgress('새 파일을 준비하는 중', 0);
  WizardForm.StatusLabel.Caption := '모아뷰 설치 파일을 준비하는 중…';
  WizardForm.StatusLabel.Update;
  Stage := ExpandConstant('{tmp}\') + '{app}\';
  Count := ExtractTemporaryFiles('{app}\*');
  Manifest := Stage + 'SHA256SUMS.txt';
  if (CompareText(GetSHA256OfFile(Manifest), '{#ManifestHash}') <> 0) or
     not LoadStringsFromFile(Manifest, Lines) or (GetArrayLength(Lines) + 2 <> Count) then
    RaiseException('모아뷰 파일 목록을 확인할 수 없습니다.');
  if CheckForMutexes('Local\MoaView.Installed.Running') then
    RaiseException('모아뷰를 닫고 다시 시도하세요.');
  { Hide the old entry point until every new dependency is in place. }
  Root := ExpandConstant('{app}\');
  PreserveOriginal('MoaView.exe');
  if not PortableUpdate then Activate(Stage, 'MoaView.install');
  WizardForm.StatusLabel.Caption := '모아뷰를 설치하는 중…';
  WizardForm.StatusLabel.Update;
  WizardForm.ProgressGauge.Max := Count * 2;
  for I := 0 to GetArrayLength(Lines) - 1 do begin
    Line := Lines[I];
    Relative := Copy(Line, 67, MaxInt);
    if (Length(Line) <= 66) or (Copy(Line, 65, 2) <> '  ') then
      RaiseException('설치 파일 목록이 올바르지 않습니다.');
    if CompareText(Relative, 'MoaView.exe') <> 0 then Activate(Stage, Relative);
    if InPlaceUpdate then UpdateProgress('프로그램 파일을 교체하는 중', ((I + 1) * 50) div GetArrayLength(Lines))
    else WizardForm.ProgressGauge.Position := I + 1;
  end;
  Activate(Stage, 'SHA256SUMS.txt');
  Activate(Stage, 'MoaView.exe');
  WizardForm.StatusLabel.Caption := '설치한 파일을 확인하는 중…';
  if CompareText(GetSHA256OfFile(Root + 'SHA256SUMS.txt'), '{#ManifestHash}') <> 0 then
    RaiseException('설치 파일 목록의 무결성을 확인하지 못했습니다.');
  for I := 0 to GetArrayLength(Lines) - 1 do begin
    Line := Lines[I];
    if CompareText(GetSHA256OfFile(Root + Copy(Line, 67, MaxInt)), Copy(Line, 1, 64)) <> 0 then
      RaiseException('모아뷰 설치 파일 검증에 실패했습니다.');
    if InPlaceUpdate then UpdateProgress('파일을 검증하는 중', 50 + ((I + 1) * 45) div GetArrayLength(Lines))
    else WizardForm.ProgressGauge.Position := Count + I + 1;
  end;
  UpdateProgress('새 버전 실행을 확인하는 중', 95);
  if PortableUpdate then begin
    if not RunViewer('--setup-check-portable {#AppVersion}') then
      RaiseException('업데이트한 모아뷰 포터블의 실행을 확인하지 못했습니다.');
  end else if not RunViewer('--setup-check {#AppVersion}') then
    RaiseException('설치한 모아뷰의 실행을 확인하지 못했습니다.');
  Log('MoaView payload verified');
end;

procedure ReceiveMediaProgress(const Line: String; const Failed, FirstLine: Boolean);
var Percent: Integer;
begin
  if Failed then Exit;
  Percent := StrToIntDef(Trim(Line), -1);
  if (Percent < 0) or (Percent > 100) then Exit;
  { ExecAndLogOutput disables its caller. Only restore input to the progress
    page, where navigation and setup cancellation are disabled. The one
    enabled action signals the helper and never starts another install. }
  if FirstLine and BackgroundButton.Visible and not WizardSilent then begin
    WizardForm.Enabled := False;
    WizardForm.Enabled := True;
  end;
  Log('MoaView media progress ' + IntToStr(Percent));
  WizardForm.ProgressGauge.Position := Percent;
  if Percent = 0 then TransferStatus.Caption := '설치된 미디어 파일을 확인하고 있습니다.'
  else if Percent >= 99 then TransferStatus.Caption := '파일의 크기와 SHA-256을 확인하고 있습니다.'
  else if Percent < 63 then TransferStatus.Caption := 'VideoLAN LibVLC   ·   NuGet.org'
  else TransferStatus.Caption := 'FFmpeg   ·   GitHub FFmpeg-Builds';
  if Percent = 0 then WizardForm.StatusLabel.Caption := '미디어 확장 준비 중…'
  else if Percent >= 99 then WizardForm.StatusLabel.Caption := '미디어 파일 검증 중     ' + IntToStr(Percent) + '%'
  else WizardForm.StatusLabel.Caption := '다운로드 중     ' + IntToStr(Percent) + '%';
  WizardForm.StatusLabel.Update;
  TransferStatus.Update;
end;

procedure InstallMedia;
var Code: Integer; Success, Retry, NewData, NewPlayback: Boolean;
begin
  NewData := CanImport;
  NewPlayback := not DirExists(ProfileDirectory + '\Playback');
  TransferTitle.Caption := '미디어 확장을 설치하고 있습니다';
  TransferHint.Caption := '지금 모아뷰를 사용하려면 백그라운드에서 진행하세요. 설치를 마치면 앱에서 알려드립니다.';
  WizardForm.StatusLabel.Show;
  WizardForm.ProgressGauge.Show;
  WizardForm.FilenameLabel.Hide;
  WizardForm.ProgressGauge.Max := 100;
  repeat
    Code := -1;
    Retry := False;
    Success := False;
    BackgroundEvent := NewEvent(0, True, False, 'Local\MoaView.Setup.BackgroundMedia');
    if BackgroundEvent <> 0 then
    try
      ReceiveMediaProgress('0', False, True);
      BackgroundButton.Enabled := True;
      BackgroundButton.Show;
      try
        Success := ExecAndLogOutput(ExpandConstant('{app}\MoaView.exe'), '--setup-media',
            ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code, @ReceiveMediaProgress) and (Code = 0);
      except
        Log('Unable to start the media installer.');
      end;
    finally
      ReleaseEvent(BackgroundEvent);
      BackgroundEvent := 0;
      BackgroundButton.Hide;
    end;
    if Success then begin
      MediaResult := '미디어 확장 설치와 파일 검증을 완료했습니다.';
      Log('MoaView media verified and enabled');
    end else if Code = 10 then begin
      MediaResult := '미디어 확장을 백그라운드에서 설치합니다. 모아뷰가 열려 있으면 완료 시 알려드립니다.';
      Log('MoaView media continues in background');
    end else begin
      MediaResult := '미디어 확장 설치를 마치지 못했습니다. F2에서 다시 시도할 수 있습니다.';
      Log('MoaView media failed');
      Retry := SuppressibleMsgBox('미디어 확장 설치를 다시 시도할까요?'#13#10#13#10 +
        '인터넷 연결과 저장 공간을 확인하세요. 취소를 누르면 모아뷰 설치만 마칩니다.',
        mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
    end;
  until not Retry;
  if not Success and (Code <> 10) then begin
    { Do not block a later portable import after a failed download.
      RemoveDir refuses non-empty folders, including any concurrent user data. }
    if NewPlayback then RemoveDir(ProfileDirectory + '\Playback');
    if NewData then RemoveDir(ProfileDirectory);
  end;
end;

procedure Warn(const Message: String);
begin
  Log(Message);
  SuppressibleMsgBox(Message, mbError, MB_OK, IDOK);
end;

function FinishPayload: Boolean;
var I: Integer; Original, Saved, Parent: String; Restored: Boolean;
begin
  Result := True;
  if Replaced = nil then Exit;
  Restored := True;
  if not Committed then begin
    for I := Written.Count - 1 downto 0 do begin
      Original := ExpandConstant('{app}\') + Written[I];
      if FileExists(Original) and not DeleteFile(Original) then Restored := False;
      if not Upgrade then begin
        Parent := ExtractFileDir(Original);
        while Length(Parent) > Length(ExpandConstant('{app}')) do begin
          RemoveDir(Parent);
          Parent := ExtractFileDir(Parent);
        end;
      end;
    end;
    if not Upgrade then RemoveDir(ExpandConstant('{app}'));
  end;
  Written.Free;
  Written := nil;
  for I := Replaced.Count - 1 downto 0 do begin
    Original := ExpandConstant('{app}\') + Replaced[I];
    Saved := AddBackslash(Backup) + Replaced[I];
    if Committed then
      DeleteFile(Saved)
    else begin
      if not RenameFile(Saved, Original) then Restored := False;
    end;
    Parent := ExtractFileDir(Saved);
    while Length(Parent) > Length(Backup) do begin
      RemoveDir(Parent);
      Parent := ExtractFileDir(Parent);
    end;
  end;
  Replaced.Free;
  Replaced := nil;
  if Backup <> '' then RemoveDir(Backup);
  Result := Restored;
  if Restored and not Committed then Log('MoaView previous files restored');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var Types, Relocate, Reason: String; Imported: Boolean; Code: Integer;
begin
  if CurStep = ssInstall then begin
    Replaced := TStringList.Create;
    Written := TStringList.Create;
    try
      InstallPayload;
    except
      Reason := GetExceptionMessage;
      if InPlaceUpdate then begin
        UpdateProgress('이전 버전으로 복구하는 중', 0);
        if FinishPayload then begin
          ShowUpdateProblem('업데이트하지 못해 이전 버전을 유지했습니다.');
          Warn('업데이트하지 못해 이전 버전을 유지했습니다.'#13#10 + Reason);
        end else
          Warn('일부 파일을 복구하지 못했습니다. 모아뷰 폴더의 .moaview-rollback을 보존하세요.'#13#10 + Reason);
      end else Warn(Reason);
      { Abort at ssInstall is fatal. File-entry callback exceptions alone are not. }
      Abort;
    end;
  end else if CurStep = ssPostInstall then begin
    Committed := True;
    if Upgrade then begin
      if RunViewer('--setup-file-icons') then Log('MoaView file icons checked')
      else Warn('파일 아이콘을 갱신하지 못했습니다. F2에서 파일 연결 등록을 확인하세요.');
    end;
    { Preserve this copy's profile, file associations and shortcut choices. }
    if InPlaceUpdate then begin
      UpdateProgress('기존 미디어 확장을 확인하는 중', 98);
      if PortableUpdate then begin
        if DirExists(ExpandConstant('{app}\Data\Playback')) and not RunViewer('--setup-refresh-portable') then
          Warn('미디어 확장을 확인하지 못했습니다. Windows 기본 재생으로 시작합니다.');
      end else if DirExists(ProfileDirectory + '\Playback') and not RunViewer('--setup-refresh') then
        Warn('미디어 확장을 확인하지 못했습니다. Windows 기본 재생으로 시작합니다.');
      UpdateProgress('업데이트 완료', 100);
      Log('MoaView in-place update verified');
      Exit;
    end;
    MediaResult := '설정과 보관함은 프로그램과 별도로 저장됩니다.';
    Imported := True;
    if ImportSelected then begin
      Imported := RunViewer('--setup-import "' + SelectedSource + '"');
      if not Imported then
        Warn('포터블 데이터를 가져오지 못했습니다. 기존 데이터는 유지됩니다. 폴더와 파일 상태를 확인한 뒤 설치를 다시 실행하세요.');
    end;
    if DirExists(ProfileDirectory + '\Playback') and not RunViewer('--setup-refresh') then
      Warn('미디어 확장을 확인하지 못했습니다. Windows 기본 재생으로 시작합니다.');
    { A single portable selection migrates the existing registration after a
      successful data copy. Never change the user's defaults or drop a format. }
    if Imported and (MovingRegistration or (Additions.Count > 0)) then begin
      if MovingRegistration then Relocate := '1' else Relocate := '0';
      Types := Additions.CommaText;
      if Types = '' then Types := '-';
      if not RunViewer('--setup-register ' + Relocate + ' ' + Types) then
        Warn('파일 연결을 등록하지 못했습니다. 모아뷰 설정(F2)에서 현재 등록 경로를 확인하세요.');
    end;
    if AutoUpdates.Checked <> FileExists(ProfileDirectory + '\automatic-update-check') then begin
      if not RunViewer('--setup-updates ' + Flag(AutoUpdates)) then
        Warn('새 버전 자동 확인 설정을 저장하지 못했습니다. 모아뷰 설정(F2)에서 확인하세요.')
      else Log('MoaView update preference saved');
    end;
    if UseExtensions.Checked then InstallMedia;
  end else if CurStep = ssDone then begin
    Log('MoaView setup completed');
    { Ordinary [Run] checks may run before ssPostInstall has committed the
      upgrade. Only launch after all profile and playback work is complete. }
    if Committed and InPlaceUpdate and (OpenAfterUpdate or
       (WizardSilent and (ExpandConstant('{param:MOARESTART|0}') = '1'))) then begin
      if Exec(ExpandConstant('{app}\MoaView.exe'), '', ExpandConstant('{app}'), SW_SHOWNORMAL,
         ewNoWait, Code) then Log('MoaView updated viewer relaunched')
      else Warn('업데이트가 완료됐습니다. 모아뷰를 직접 실행해 주세요.');
    end;
  end;
end;

procedure DeinitializeSetup;
var I: Integer;
begin
  if SourceFolders <> nil then SourceFolders.Free;
  if Registered <> nil then Registered.Free;
  if Additions <> nil then Additions.Free;
  for I := 0 to LastFormatGroup do if Groups[I] <> nil then Groups[I].Free;
  if not FinishPayload then
    Warn('일부 파일을 복구하지 못했습니다. 모아뷰 폴더의 .moaview-rollback을 보존하고 확인하세요.');
end;
