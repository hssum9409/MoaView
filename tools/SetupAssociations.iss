{ The portable Data folder contains settings and the library. File registrations
  belong to the current Windows user, so observe those separately, never UserChoice. }
procedure ReadRegisteredFormats;
var I, J: Integer; Ext, Prog, Owner: String;
begin
  Registered.Clear;
  if not RegQueryStringValue(HKCU, 'Software\MoaView\Capabilities', 'MoaViewExecutable', Owner) or
     (Trim(Owner) = '') then Exit;
  for I := 0 to 2 do
    for J := 0 to Groups[I].Count - 1 do begin
      Ext := Groups[I][J];
      if RegQueryStringValue(HKCU, 'Software\MoaView\Capabilities\FileAssociations', Ext, Prog) and
         (CompareText(Prog, 'MoaView' + Ext) = 0) then begin
        Registered.Add(Ext);
        if Additions.IndexOf(Ext) >= 0 then Additions.Delete(Additions.IndexOf(Ext));
      end;
    end;
end;

function MovingRegistration: Boolean;
begin
  Result := HasRegistration and (ImportSelected or MoveOnly or (Additions.Count > 0));
end;

procedure RefreshFormats;
var I, J, Saved, Extra: Integer; Ext: String; Other: Boolean;
begin
  UpdatingFormats := True;
  try
    Other := HasRegistration;
    for I := 0 to 2 do begin
      Saved := 0;
      Extra := 0;
      for J := 0 to Groups[I].Count - 1 do begin
        Ext := Groups[I][J];
        if Registered.IndexOf(Ext) >= 0 then Saved := Saved + 1
        else if Additions.IndexOf(Ext) >= 0 then Extra := Extra + 1;
      end;
      if Saved + Extra = Groups[I].Count then GroupChecks[I].State := cbChecked
      else if Saved + Extra > 0 then GroupChecks[I].State := cbGrayed
      else GroupChecks[I].State := cbUnchecked;
      GroupChecks[I].Enabled := Saved < Groups[I].Count;
      if Extra > 0 then
        GroupSummary[I].Caption := '기존 ' + IntToStr(Saved) + '개  ·  추가 ' + IntToStr(Extra) + '개'
      else GroupSummary[I].Caption := '기존 연결  ' + IntToStr(Saved) + ' / ' + IntToStr(Groups[I].Count) + '개';
      if Saved = Groups[I].Count then GroupDetails[I].Caption := '연결 목록 보기'
      else GroupDetails[I].Caption := '확장자 선택…';
    end;
    MoveOnlyButton.Visible := Other and not ImportSelected and (Registered.Count > 0) and (Additions.Count = 0);
    if MoveOnly then MoveOnlyButton.Caption := '이전 취소' else MoveOnlyButton.Caption := '연결만 가져오기';
    if Registered.Count = 0 then begin
      FormatHeading.Caption := '연결할 형식을 선택하세요';
      FormatDetail.Caption := '그룹을 체크해 한꺼번에 추가하거나 확장자를 직접 고를 수 있습니다.';
    end else if Other and not MovingRegistration then begin
      FormatHeading.Caption := '포터블판에 연결된 형식 ' + IntToStr(Registered.Count) + '개';
      FormatDetail.Caption := '새 형식을 추가하면 기존 연결도 함께 옮깁니다. 선택하지 않으면 그대로 둡니다.';
    end else begin
      if Other then FormatHeading.Caption := '기존 연결 ' + IntToStr(Registered.Count) + '개를 설치판으로 가져옵니다'
      else FormatHeading.Caption := '기존 연결 ' + IntToStr(Registered.Count) + '개를 유지합니다';
      if Registered.Count = Groups[0].Count + Groups[1].Count + Groups[2].Count then
        FormatDetail.Caption := '지원하는 모든 확장자가 이미 등록되어 있습니다. 아래에서 목록을 확인할 수 있습니다.'
      else FormatDetail.Caption := '기존 항목은 그대로 유지됩니다. 추가로 연결할 형식만 선택하세요.';
    end;
  finally
    UpdatingFormats := False;
  end;
end;

procedure ToggleMoveOnly(Sender: TObject);
begin
  MoveOnly := not MoveOnly;
  RefreshFormats;
end;

procedure ToggleGroup(Sender: TObject);
var I, J, Index: Integer; Ext: String; All: Boolean;
begin
  if UpdatingFormats then Exit;
  I := TNewCheckBox(Sender).Tag;
  All := True;
  for J := 0 to Groups[I].Count - 1 do begin
    Ext := Groups[I][J];
    if (Registered.IndexOf(Ext) < 0) and (Additions.IndexOf(Ext) < 0) then All := False;
  end;
  for J := 0 to Groups[I].Count - 1 do begin
    Ext := Groups[I][J];
    Index := Additions.IndexOf(Ext);
    if All then begin
      if Index >= 0 then Additions.Delete(Index);
    end else if (Index < 0) and (Registered.IndexOf(Ext) < 0) then Additions.Add(Ext);
  end;
  RefreshFormats;
end;

procedure EditFormats(Sender: TObject);
var Dialog: TSetupForm; List: TNewCheckListBox; Apply, Close: TNewButton;
    I, J, Index, W: Integer; Ext, Sub: String; Present, ReadOnly: Boolean;
begin
  I := TNewButton(Sender).Tag;
  ReadOnly := not GroupChecks[I].Enabled;
  Dialog := CreateCustomForm(ScaleX(478), ScaleY(451), True, True);
  try
    Dialog.Caption := Trim(GroupChecks[I].Caption) + '  ·  기존 연결과 추가할 확장자';
    W := Dialog.ClientWidth - ScaleX(40);
    List := TNewCheckListBox.Create(Dialog);
    List.Parent := Dialog;
    List.SetBounds(ScaleX(20), ScaleY(19), W, ScaleY(360));
    List.MinItemHeight := ScaleY(28);
    List.ShowLines := False;
    List.Font.Size := 10;
    for J := 0 to Groups[I].Count - 1 do begin
      Ext := Groups[I][J];
      Present := Registered.IndexOf(Ext) >= 0;
      if Present then Sub := '기존 연결' else Sub := '';
      List.AddCheckBox(Uppercase(Ext), Sub, 0, Present or (Additions.IndexOf(Ext) >= 0), not Present, False, False, nil);
    end;
    Apply := TNewButton.Create(Dialog);
    Apply.Parent := Dialog;
    Apply.SetBounds(W - ScaleX(178), ScaleY(397), ScaleX(93), ScaleY(32));
    Apply.Caption := '적용';
    Apply.ModalResult := mrOk;
    Apply.Visible := not ReadOnly;
    Apply.Default := not ReadOnly;
    Close := TNewButton.Create(Dialog);
    Close.Parent := Dialog;
    Close.SetBounds(W - ScaleX(74), ScaleY(397), ScaleX(94), ScaleY(32));
    if ReadOnly then Close.Caption := '닫기' else Close.Caption := '취소';
    Close.ModalResult := mrCancel;
    Close.Cancel := True;
    if (Dialog.ShowModal = mrOk) and not ReadOnly then begin
      for J := 0 to Groups[I].Count - 1 do begin
        Ext := Groups[I][J];
        Index := Additions.IndexOf(Ext);
        if Registered.IndexOf(Ext) < 0 then begin
          if (Index < 0) and List.Checked[J] then Additions.Add(Ext)
          else if (Index >= 0) and not List.Checked[J] then Additions.Delete(Index);
        end;
      end;
      RefreshFormats;
    end;
  finally
    Dialog.Free;
  end;
end;

procedure FormatTile(I, X, W: Integer; const Kind, Examples, Extensions: String);
var Tile: TPanel;
begin
  Groups[I] := TStringList.Create;
  Groups[I].CommaText := Extensions;
  Tile := Area(Associations.Surface, X, 181, W, 138, TileColor);
  GroupChecks[I] := Choice(Tile, ScaleX(18), 10, W - ScaleX(30), Kind, False);
  GroupChecks[I].Tag := I;
  GroupChecks[I].OnClick := @ToggleGroup;
  Note(Tile, ScaleX(18), 40, W - ScaleX(28), 22, 9, SecondaryColor, False, Examples);
  GroupSummary[I] := Note(Tile, ScaleX(18), 65, W - ScaleX(28), 22, 9, Mint, True, '');
  GroupDetails[I] := ActionButton(Tile, ScaleX(16), 94, W - ScaleX(32), '', @EditFormats);
  GroupDetails[I].Tag := I;
end;

procedure BuildAssociations;
var W, Step: Integer; Box: TPanel;
begin
  Registered := TStringList.Create;
  Additions := TStringList.Create;
  Associations := CreateCustomPage(Basics.ID, '파일 연결', '');
  W := Associations.SurfaceWidth;
  Title(Associations, '어떤 파일을 연결할까요?', '탐색기에서 ‘연결 프로그램’ 후보로 등록합니다. 기본 앱은 Windows에서 직접 선택합니다.');
  Box := Area(Associations.Surface, 0, 85, W, 83, TileColor);
  FormatHeading := Note(Box, ScaleX(20), 13, W - ScaleX(178), 26, 11, Mint, True, '');
  FormatDetail := Note(Box, ScaleX(20), 45, W - ScaleX(40), 32, 9, SecondaryColor, False, '');
  MoveOnlyButton := ActionButton(Box, W - ScaleX(155), 10, ScaleX(135), '연결만 가져오기', @ToggleMoveOnly);
  Step := (W + ScaleX(12)) div 3;
  FormatTile(0, 0, Step - ScaleX(12), '일반 사진', 'JPG · WebP · AVIF', '{#Pictures}');
  FormatTile(1, Step, Step - ScaleX(12), '카메라 RAW', 'CR3 · NEF · ARW', '{#RawPictures}');
  FormatTile(2, Step * 2, W - Step * 2, '동영상', 'MP4 · MKV · MOV', '{#Videos}');
  Box := Area(Associations.Surface, 0, 331, W, 45, SurfaceColor);
  Defaults := Choice(Box, ScaleX(2), 5, W - ScaleX(8), '설치 완료 후 Windows 기본 앱 설정 열기', False);
end;

procedure ShowRegisteredFormats;
begin
  if ImportSelected then MoveOnly := False;
  ReadRegisteredFormats;
  RefreshFormats;
end;
