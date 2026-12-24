{ The same verified payload serves legacy handoffs, manual upgrades and in-app
  updates. Do not construct the installation pages or scan portable profiles. }
var
  UpdatePage: TWizardPage;
  UpdatePanel, UpdateBar, UpdateFill: TPanel;
  UpdateStatus, UpdatePercent, UpdateFrom, UpdateTo: TLabel;
  UpdateAction: TNewButton;
  UpdateOldVersion: String;
  ManualUpgrade, OpenAfterUpdate, UpdateBlocked: Boolean;

function PortableUpdate: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:MOAUPDATE|}') = 'portable');
end;

function InPlaceUpdate: Boolean;
begin
  Result := ManualUpgrade or PortableUpdate or
    (WizardSilent and (ExpandConstant('{param:MOAUPDATE|}') = 'installed'));
end;

function PreviousVersion(const Folder: String; Portable: Boolean): String;
var Root: String; Marker: AnsiString; Existing, Incoming: Int64; Major, Minor, Patch, Build: Word;
begin
  Result := '';
  Root := AddBackslash(Folder);
  if IsLink(Folder) or IsLink(Root + 'MoaView.exe') then Exit;
  if not Portable and (IsLink(Root + 'MoaView.install') or
    not LoadStringFromFile(Root + 'MoaView.install', Marker) or (Marker <> 'MoaView.PerUser.v1')) then Exit;
  if not GetPackedVersion(Root + 'MoaView.exe', Existing) or
     not StrToVersion('{#AppVersion}.0', Incoming) or (ComparePackedVersion(Existing, Incoming) >= 0) then Exit;
  UnpackVersionComponents(Existing, Major, Minor, Patch, Build);
  Result := IntToStr(Major) + '.' + IntToStr(Minor) + '.' + IntToStr(Patch);
end;

function SelectUpdateFlow: Boolean;
begin
  { Versions 0.8.x start the downloaded Setup without command-line switches.
    A manual launch over an older installation should look exactly the same. }
  if InPlaceUpdate or (not WizardSilent and (ExpandConstant('{param:MOAUPDATE|}') = '')) then
    UpdateOldVersion := PreviousVersion(WizardDirValue, PortableUpdate);
  ManualUpgrade := (not WizardSilent) and (UpdateOldVersion <> '');
  Result := InPlaceUpdate;
end;

procedure LaunchUpdatedViewer(Sender: TObject);
begin
  OpenAfterUpdate := True;
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure RetryUpdate(Sender: TObject);
begin
  { Inno disables Next after a preflight failure. Return to the single
    confirmation page and run all checks again on the user's request. }
  WizardForm.BackButton.OnClick(WizardForm.BackButton);
  if (WizardForm.CurPageID = UpdatePage.ID) and WizardForm.NextButton.Enabled then
    WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure UpdateButton(Button: TNewButton; X, W: Integer);
begin
  Button.SetBounds(X, ScaleY(96), W, ScaleY(34));
  Button.Font.Name := 'Malgun Gothic';
  Button.Font.Size := 10;
  Button.BringToFront;
end;

procedure BuildUpdateWindow;
var W, Left: Integer; Edition: String;
begin
  WizardForm.Caption := '모아뷰 업데이트';
  WizardForm.ClientWidth := ScaleX(364);
  WizardForm.ClientHeight := ScaleY(150);
  W := WizardForm.ClientWidth;
  WizardForm.OuterNotebook.Hide;
  WizardForm.Bevel.Hide;
  WizardForm.BackButton.Hide;
  UpdatePage := CreateCustomPage(wpSelectDir, '모아뷰 업데이트', '');
  UpdatePanel := Area(WizardForm, 0, 0, W, 150, SurfaceColor);

  Left := ScaleX(22);
  UpdateFrom := Note(UpdatePanel, Left, 16, W, 30, 15, TextColor, True, UpdateOldVersion);
  UpdateFrom.WordWrap := False;
  UpdateFrom.AutoSize := True;
  Left := Left + UpdateFrom.Width + ScaleX(9);
  Note(UpdatePanel, Left, 16, ScaleX(30), 30, 15, SecondaryColor, False, '→');
  UpdateTo := Note(UpdatePanel, Left + ScaleX(30), 16, W - Left - ScaleX(36), 30, 15, Mint, True, '{#AppVersion}');
  UpdateStatus := Note(UpdatePanel, ScaleX(22), 52, W - ScaleX(44), 42, 10, SecondaryColor, False,
    '설정과 보관함은 그대로 유지됩니다.');
  UpdatePercent := Note(UpdatePanel, W - ScaleX(84), 20, ScaleX(62), 24, 11, Mint, True, '');
  UpdatePercent.Alignment := taRightJustify;
  UpdateBar := Area(UpdatePanel, ScaleX(22), 109, W - ScaleX(44), 6, LineColor);
  UpdateFill := Area(UpdateBar, 0, 0, 0, 6, Mint);
  UpdateBar.Hide;
  UpdateAction := ActionButton(WizardForm, 0, 96, ScaleX(116), '모아뷰 열기(&O)', @LaunchUpdatedViewer);
  UpdateAction.Hide;
  if PortableUpdate then Edition := '포터블' else Edition := '설치판';
  Log('MoaView update window: ' + Edition + ' ' + UpdateOldVersion + ' -> {#AppVersion}');
end;

procedure UpdateProgress(const Status: String; Percent: Integer);
var Width: Integer;
begin
  if UpdatePanel = nil then Exit;
  Width := (UpdateBar.Width * Percent) div 100;
  if (UpdateFill.Width = Width) and (UpdateStatus.Caption = Status) then Exit;
  UpdateStatus.Caption := Status;
  UpdatePercent.Caption := IntToStr(Percent) + '%';
  UpdateFill.Width := Width;
  UpdatePanel.Update;
  UpdateBar.Update;
  UpdateFill.Update;
end;

procedure ShowUpdateProblem(const Reason: String);
begin
  if UpdatePanel = nil then Exit;
  UpdateBlocked := True;
  UpdateStatus.Caption := Reason;
  UpdatePercent.Caption := '';
  UpdateBar.Hide;
  UpdatePanel.Update;
end;

procedure ShowUpdatePage(PageID: Integer);
var Right: Integer;
begin
  Right := WizardForm.ClientWidth - ScaleX(22);
  WizardForm.Caption := '모아뷰 업데이트';
  WizardForm.BackButton.Hide;
  UpdateAction.Hide;
  if PageID = UpdatePage.ID then begin
    UpdateBlocked := False;
    UpdateButton(WizardForm.CancelButton, Right - ScaleX(212), ScaleX(88));
    UpdateButton(WizardForm.NextButton, Right - ScaleX(116), ScaleX(116));
    WizardForm.CancelButton.Caption := '나중에';
    WizardForm.NextButton.Caption := '업데이트(&U)';
    WizardForm.NextButton.Show;
    Log('MoaView update ready');
  end else if (PageID = wpPreparing) and ManualUpgrade and UpdateBlocked then begin
    WizardForm.NextButton.Hide;
    UpdateButton(WizardForm.CancelButton, Right - ScaleX(212), ScaleX(88));
    WizardForm.CancelButton.Caption := '닫기';
    UpdateButton(UpdateAction, Right - ScaleX(116), ScaleX(116));
    UpdateAction.Caption := '다시 시도(&R)';
    UpdateAction.OnClick := @RetryUpdate;
    UpdateAction.Show;
  end else if PageID = wpInstalling then begin
    WizardForm.CancelButton.Hide;
    WizardForm.NextButton.Hide;
    UpdateBar.Show;
    UpdateProgress('새 파일을 준비하는 중', 0);
    Log('MoaView update progress');
  end else if PageID = wpFinished then begin
    WizardForm.CancelButton.Hide;
    UpdateBar.Hide;
    UpdateStatus.Caption := '업데이트를 마쳤습니다.';
    UpdatePercent.Caption := '';
    UpdateButton(WizardForm.NextButton, Right - ScaleX(212), ScaleX(88));
    WizardForm.NextButton.Caption := '닫기(&C)';
    WizardForm.NextButton.Default := False;
    WizardForm.NextButton.Enabled := True;
    WizardForm.NextButton.Show;
    UpdateButton(UpdateAction, Right - ScaleX(116), ScaleX(116));
    UpdateAction.Caption := '모아뷰 열기(&O)';
    UpdateAction.OnClick := @LaunchUpdatedViewer;
    UpdateAction.Default := True;
    UpdateAction.Show;
    Log('MoaView update finished');
  end;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if InPlaceUpdate then Confirm := False;
end;
