; Silent build-time fixture only. No files, shortcuts, registration or uninstall entry.
[Setup]
AppId=MoaView.WizardTests
AppName=MoaView Wizard Tests
AppVersion={#AppVersion}
VersionInfoVersion=0.0.1.0
DefaultDirName={tmp}\MoaView-WizardTests
PrivilegesRequired=lowest
SetupArchitecture=x64
; Keep the real directory selection logic so WizardDirValue honors /DIR.
CreateAppDir=yes
Uninstallable=no
DisableDirPage=yes
DisableProgramGroupPage=yes
WizardStyle=modern dark hidebevels
WizardSizePercent=150,145
OutputBaseFilename=WizardTests

[Code]
function InitializeSetup: Boolean;
begin
  Result := WizardSilent;
end;

function ReadAttributes(Path: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function IsLink(const Path: String): Boolean;
begin
  Result := (ReadAttributes(Path) and $400) <> 0;
end;

function ProfileDirectory: String;
begin
  Result := ExpandConstant('{tmp}\MoaView');
end;

function CanImport: Boolean;
begin
  Result := True;
end;

function HasRegistration: Boolean;
begin
  Result := True;
end;

#include "SetupWizard.iss"

procedure Require(Condition: Boolean; const Name: String);
begin
  if not Condition then begin
    Log('FAIL ' + Name);
    Abort;
  end;
  Log('PASS ' + Name);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var Candidate: String; I, Index: Integer;
begin
  if CurStep <> ssInstall then Exit;
  if InPlaceUpdate then begin
    Require((UpdatePage <> nil) and (Basics = nil) and (Associations = nil) and (Media = nil) and
      (SourceFolders = nil), 'updater skips installation choices and portable discovery');
    Require((UpdateOldVersion = '0.0.1') and (UpdateFrom.Caption = UpdateOldVersion) and
      (UpdateTo.Caption = '{#AppVersion}'), 'update shows installed and target versions');
    Require((WizardForm.Caption = '모아뷰 업데이트') and not WizardForm.OuterNotebook.Visible and
      not WizardForm.BackButton.Visible and not WizardForm.CancelButton.Visible and UpdateBar.Visible,
      'update progress uses the dedicated window');
    Require((WizardForm.ClientWidth <= ScaleX(380)) and (WizardForm.ClientHeight <= ScaleY(160)) and
      (UpdateFrom.Left + UpdateFrom.Width < UpdateTo.Left) and (UpdateTo.Left < UpdatePercent.Left),
      'compact updater displays versions side by side');
    UpdateProgress('파일을 검증하는 중', 73);
    Require((UpdatePercent.Caption = '73%') and (UpdateFill.Width = UpdateBar.Width * 73 div 100),
      'update progress reflects completed work');
    Require(not SelectedDesktop and not SelectedStartMenu and not OpenDefaults,
      'update does not change shortcuts or open default app settings');
    ManualUpgrade := True;
    ShowUpdateProblem('close other viewers');
    WizardForm.NextButton.Enabled := False;
    ShowUpdatePage(wpPreparing);
    Require(UpdateAction.Visible and UpdateAction.Enabled and not WizardForm.NextButton.Visible and
      (UpdateAction.Caption = '다시 시도(&R)') and (UpdateStatus.Caption = 'close other viewers') and
      not UpdateBar.Visible and (UpdatePercent.Caption = ''), 'retry remains available after a blocked update');
    ManualUpgrade := False;
    ShowUpdatePage(wpFinished);
    Require(UpdateAction.Visible and (UpdateAction.Caption = '모아뷰 열기(&O)') and
      WizardForm.NextButton.Visible and WizardForm.NextButton.Enabled and not UpdateBar.Visible and
      not WizardForm.CancelButton.Visible, 'update finish offers open and close');
    Log('MoaView update regression passed');
    Exit;
  end;
  Require((UpdatePage = nil) and (Basics <> nil) and (Media <> nil), 'new install still uses the full wizard');
  Candidate := ExpandConstant('{src}\MoaView-portable-wizard-test-long-folder');
  Require(PreviousVersion(Candidate, False) = '', 'a portable folder never triggers an installed update');
  Index := SourceFolders.IndexOf(Candidate);
  Require((Index > 0) and not ImportSelected and not MovingRegistration, 'automatic discovery is opt-in');
  SourcePath.ItemIndex := Index;
  SelectedFolder(nil);
  Require((SelectedSource = Candidate) and NextButtonClick(Basics.ID), 'full path behind a shortened label');
  ShowRegisteredFormats;
  { Use in-memory selections only. Registry contents may vary on the build machine. }
  Registered.Clear;
  Registered.Add('.jpg');
  Registered.Add('.mp4');
  RefreshFormats;
  Require(MovingRegistration and not MoveOnlyButton.Visible, 'one import also moves registrations');
  Require((GroupChecks[0].State = cbGrayed) and not GroupChecks[1].Checked and
    (GroupChecks[2].State = cbGrayed) and not GroupChecks[3].Checked and not GroupChecks[4].Checked, 'partial groups');
  Require((Groups[3].Count = 2) and (Groups[3].IndexOf('.epub') >= 0) and
    (Groups[3].IndexOf('.pdf') >= 0) and (Groups[3].IndexOf('.zip') < 0),
    'ebook group only contains epub and pdf');
  Require((Groups[4].Count = 10) and (Groups[4].IndexOf('.mp3') >= 0) and
    (Groups[4].IndexOf('.flac') >= 0) and (Groups[4].IndexOf('.m4a') >= 0) and
    (Groups[4].IndexOf('.aif') >= 0) and (Groups[4].IndexOf('.mp4') < 0),
    'audio group contains music file types only');
  Require((GroupChecks[1].Parent.Left >= GroupChecks[0].Parent.Left + GroupChecks[0].Parent.Width) and
    (GroupChecks[2].Parent.Top >= GroupChecks[0].Parent.Top + GroupChecks[0].Parent.Height) and
    (GroupChecks[3].Parent.Left >= GroupChecks[2].Parent.Left + GroupChecks[2].Parent.Width) and
    (GroupChecks[4].Parent.Top >= GroupChecks[2].Parent.Top + GroupChecks[2].Parent.Height) and
    (Defaults.Parent.Top >= GroupChecks[3].Parent.Top + GroupChecks[3].Parent.Height) and
    (Defaults.Parent.Left >= GroupChecks[4].Parent.Left + GroupChecks[4].Parent.Width) and
    (Defaults.Parent.Top + Defaults.Parent.Height <= Associations.SurfaceHeight),
    'association tiles and defaults checkbox do not overlap');
  ToggleGroup(GroupChecks[0]);
  Require(GroupChecks[0].Checked and (Additions.Count = Groups[0].Count - 1) and
    (Additions.IndexOf('.jpg') < 0), 'add only missing photos');
  ToggleGroup(GroupChecks[1]);
  ToggleGroup(GroupChecks[0]);
  Require((GroupChecks[0].State = cbGrayed) and (Additions.Count = Groups[1].Count) and
    (Registered.Count = 2), 'preserve old formats and other group choices');
  ToggleGroup(GroupChecks[3]);
  Require(GroupChecks[3].Checked and (Additions.Count = Groups[1].Count + Groups[3].Count) and
    (Additions.IndexOf('.epub') >= 0) and (Additions.IndexOf('.pdf') >= 0) and
    (Additions.IndexOf('.zip') < 0), 'ebook opt-in adds only epub and pdf');
  ToggleGroup(GroupChecks[3]);
  ToggleGroup(GroupChecks[1]);
  Require((Additions.Count = 0) and MovingRegistration, 'import without additions');
  Registered.Clear;
  Registered.Add('.epub');
  RefreshFormats;
  Require((GroupChecks[3].State = cbGrayed) and GroupChecks[3].Enabled and
    not GroupChecks[0].Checked and not GroupChecks[1].Checked and not GroupChecks[2].Checked,
    'partial ebook registration stays independent');
  ToggleGroup(GroupChecks[3]);
  Require(GroupChecks[3].Checked and (Additions.Count = 1) and (Additions.IndexOf('.pdf') >= 0),
    'complete missing ebook format only');
  Additions.Clear;
  Registered.Clear;
  Registered.Add('.mp3');
  RefreshFormats;
  Require((GroupChecks[4].State = cbGrayed) and GroupChecks[4].Enabled and
    not GroupChecks[2].Checked, 'partial audio registration stays independent of video');
  ToggleGroup(GroupChecks[4]);
  Require(GroupChecks[4].Checked and (Additions.Count = Groups[4].Count - 1) and
    (Additions.IndexOf('.mp3') < 0) and (Additions.IndexOf('.wav') >= 0),
    'audio opt-in keeps existing MP3 and adds missing formats');
  ToggleGroup(GroupChecks[4]);
  Require((Additions.Count = 0) and (Registered.IndexOf('.mp3') >= 0),
    'clearing audio preserves registered MP3');
  Registered.Clear;
  for I := 0 to LastFormatGroup do Registered.AddStrings(Groups[I]);
  RefreshFormats;
  for I := 0 to LastFormatGroup do
    Require(GroupChecks[I].Checked and not GroupChecks[I].Enabled and GroupDetails[I].Enabled,
      'show all saved formats in group ' + IntToStr(I));
  SourcePath.ItemIndex := 0;
  ShowRegisteredFormats;
  Require(not MovingRegistration, 'changing back to a clean start resets migration');
  Log('MoaView wizard regression passed');
end;
