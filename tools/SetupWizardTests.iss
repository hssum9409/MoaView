; Silent build-time fixture only. No files, shortcuts, registration or uninstall entry.
[Setup]
AppId=MoaView.WizardTests
AppName=MoaView Wizard Tests
AppVersion={#AppVersion}
DefaultDirName={tmp}\MoaView-WizardTests
PrivilegesRequired=lowest
SetupArchitecture=x64
CreateAppDir=no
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
  Candidate := ExpandConstant('{src}\MoaView-portable-wizard-test-long-folder');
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
    (GroupChecks[2].State = cbGrayed), 'partial groups');
  ToggleGroup(GroupChecks[0]);
  Require(GroupChecks[0].Checked and (Additions.Count = Groups[0].Count - 1) and
    (Additions.IndexOf('.jpg') < 0), 'add only missing photos');
  ToggleGroup(GroupChecks[1]);
  ToggleGroup(GroupChecks[0]);
  Require((GroupChecks[0].State = cbGrayed) and (Additions.Count = Groups[1].Count) and
    (Registered.Count = 2), 'preserve old formats and other group choices');
  ToggleGroup(GroupChecks[1]);
  Require((Additions.Count = 0) and MovingRegistration, 'import without additions');
  Registered.Clear;
  for I := 0 to 2 do Registered.AddStrings(Groups[I]);
  RefreshFormats;
  for I := 0 to 2 do
    Require(GroupChecks[I].Checked and not GroupChecks[I].Enabled and GroupDetails[I].Enabled,
      'show all saved formats in group ' + IntToStr(I));
  SourcePath.ItemIndex := 0;
  ShowRegisteredFormats;
  Require(not MovingRegistration, 'changing back to a clean start resets migration');
  Log('MoaView wizard regression passed');
end;
