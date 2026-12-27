; WATER ACCOUNTING OFFLINE ERP - bo cai dat Windows (Inno Setup 6). Dong goi thu muc artifacts\HAK do tools\package\package.ps1 tao ra.
; Bien dich: iscc /DAppVersion=1.0.0 tools\package\HAK.iss  ->  artifacts\HAK-Setup.exe
; Cai theo nguoi dung (khong can quyen quan tri). Du lieu nam o %LOCALAPPDATA%\HAK\<Production|Test> nen go chuong trinh khong mat du lieu.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{FB0C342C-8351-4596-B623-5B80118D1B32}
AppName=WATER ACCOUNTING OFFLINE ERP
AppVersion={#AppVersion}
AppPublisher=HAK Group
DefaultDirName={localappdata}\Programs\HAK
DefaultGroupName=WATER ACCOUNTING OFFLINE ERP
PrivilegesRequired=lowest
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible
OutputDir=..\..\artifacts
OutputBaseFilename=HAK-Setup
Compression=lzma2/max
SolidCompression=yes
DisableProgramGroupPage=yes
WizardStyle=modern
UninstallDisplayName=WATER ACCOUNTING OFFLINE ERP

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Tao bieu tuong ngoai man hinh (Desktop)"; GroupDescription: "Bieu tuong:"
; Da co dich vu thi khong hoi lai: go hoac cai lai bang hai tep .cmd trong Start Menu.
Name: "manual"; Description: "Chi chay khi mo bang bieu tuong"; GroupDescription: "Khoi dong:"; Flags: exclusive; Check: not ServiceInstalled
Name: "autostart"; Description: "Tu chay khi dang nhap Windows"; GroupDescription: "Khoi dong:"; Flags: exclusive unchecked; Check: not ServiceInstalled
Name: "service"; Description: "Dich vu Windows: tu chay khi bat may, chua ai dang nhap cung chay (may chu, truy cap tu xa; can quyen quan tri)"; GroupDescription: "Khoi dong:"; Flags: exclusive unchecked; Check: not ServiceInstalled

[InstallDelete]
; Tep giao dien co ten kem ma bam nen moi ban mot ten: xoa ban cu truoc khi chep (chi thu muc chuong trinh, khong dung du lieu).
Type: filesandordirs; Name: "{app}\wwwroot"
; Bieu tuong mang ten cu cua ban truoc: xoa de khong con hai bieu tuong cho cung mot chuong trinh.
Type: files; Name: "{autoprograms}\HAK Accounting.lnk"
Type: files; Name: "{autoprograms}\HAK Accounting - thu nghiem.lnk"
Type: files; Name: "{autoprograms}\HAK - Khoi phuc mat khau quan tri.lnk"
Type: files; Name: "{autodesktop}\HAK Accounting.lnk"
; Bo chon tu chay khi dang nhap (hoac chuyen sang dich vu) thi bieu tuong cu phai mat theo.
Type: files; Name: "{userstartup}\WATER ACCOUNTING OFFLINE ERP.lnk"; Tasks: not autostart

[Files]
Source: "..\..\artifacts\HAK\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\WATER ACCOUNTING OFFLINE ERP"; Filename: "{app}\Chay HAK.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
Name: "{autoprograms}\WATER ACCOUNTING OFFLINE ERP - thu nghiem"; Filename: "{app}\Chay HAK - thu nghiem.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
Name: "{autoprograms}\WATER ERP - Khoi phuc mat khau quan tri"; Filename: "{app}\Khoi phuc mat khau quan tri.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
Name: "{autoprograms}\WATER ERP - Cai dich vu Windows"; Filename: "{app}\Cai dich vu Windows.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
Name: "{autoprograms}\WATER ERP - Go dich vu Windows"; Filename: "{app}\Go dich vu Windows.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
Name: "{autoprograms}\WATER ERP - Doi ket noi PostgreSQL"; Filename: "{app}\Doi ket noi PostgreSQL.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
Name: "{autodesktop}\WATER ACCOUNTING OFFLINE ERP"; Filename: "{app}\Chay HAK.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"; Tasks: desktopicon
Name: "{userstartup}\WATER ACCOUNTING OFFLINE ERP"; Filename: "{app}\Chay HAK.cmd"; Parameters: "/nen"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"; Flags: runminimized; Tasks: autostart

[Run]
Filename: "{app}\Chay HAK.cmd"; WorkingDir: "{app}"; Description: "Mo WATER ACCOUNTING OFFLINE ERP ngay"; Flags: postinstall nowait skipifsilent shellexec

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c taskkill /im HAK.exe /f"; Flags: runhidden; RunOnceId: "StopHak"

[Code]
{ Thu muc du lieu: nguoi dung chon luc cai (mac dinh %LOCALAPPDATA%\HAK hoac noi da chon truoc do). Luu vao %LOCALAPPDATA%\HAK\data-location.txt,
  tep nay nam NGOAI thu muc chuong trinh nen go chuong trinh hoac cai lai khong lam mat thu muc du lieu cung nhu viec chon noi luu. }
var
  DataPage: TInputDirWizardPage;
  StopCode: Integer;

function Sc(Params: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\sc.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function ServiceInstalled(): Boolean;
begin
  Result := Sc('query HakErp');
end;

{ Chay HAK.exe --service-...; loi thi tra ly do. HAK.exe tu hoi quyen quan tri Windows. Lenh khong co gia tri phai dung cuoi. }
function ServiceCommand(Command, Root: String): String;
var
  Code: Integer;
  Report, Params: String;
  Lines: TArrayOfString;
  I: Integer;
begin
  Report := ExpandConstant('{tmp}\dich-vu.txt');
  Params := '"--service-result=' + Report + '"';
  if Root <> '' then
    Params := Params + ' "--Hak:DataRoot=' + AddBackslash(Root) + '."';
  if Exec(ExpandConstant('{app}\HAK.exe'), Params + ' ' + Command, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
    Result := ''
  else
  begin
    Result := 'Ma loi ' + IntToStr(Code);
    if LoadStringsFromFile(Report, Lines) then
      for I := 0 to GetArrayLength(Lines) - 1 do
        Result := Result + #13#10 + Lines[I];
  end;
end;

{ Dich vu giu HAK.exe nen phai dung truoc khi chep ban moi. Nguoi cai da duoc cap quyen dung, mo dich vu nen khong hoi lai quyen quan tri. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  I: Integer;
begin
  Result := '';
  if not ServiceInstalled() then
    Exit;
  Sc('stop HakErp');
  for I := 1 to 60 do
  begin
    if Exec(ExpandConstant('{cmd}'), '/c sc query HakErp | find ": 1 "', '', SW_HIDE, ewWaitUntilTerminated, StopCode) and (StopCode = 0) then
      Exit;
    Sleep(1000);
  end;
  Result := 'Khong dung duoc dich vu ERP (HakErp). Dung dich vu nay trong Services roi cai lai. Du lieu khong doi.';
end;

function LocationFile(): String;
begin
  Result := ExpandConstant('{localappdata}\HAK\data-location.txt');
end;

function CurrentDataRoot(): String;
var
  Lines: TArrayOfString;
begin
  Result := ExpandConstant('{localappdata}\HAK');
  if LoadStringsFromFile(LocationFile(), Lines) and (GetArrayLength(Lines) > 0) and (Trim(Lines[0]) <> '') then
    Result := Trim(Lines[0]);
end;

procedure InitializeWizard();
begin
  DataPage := CreateInputDirPage(wpSelectDir, 'Thu muc luu du lieu', 'Chon noi luu so sach cua ERP',
    'Du lieu (co so du lieu, anh dinh kem, ban sao luu, khoa chu) se nam o thu muc nay va se KHONG bi xoa khi go chuong trinh. ' +
    'Nen chon o dia khac o Windows hoac o co sao luu (vi du D:\HAK-DuLieu). Co the doi sau bang "Doi thu muc du lieu.cmd".', False, '');
  DataPage.Add('');
  DataPage.Values[0] := CurrentDataRoot();
end;

function HasData(Root: String): Boolean;
begin
  Result := FileExists(AddBackslash(Root) + 'Production\hak.db') or FileExists(AddBackslash(Root) + 'Test\hak.db');
end;

{ May da co so sach (cai de / cai lai): KHONG hoi thu muc du lieu. Chon noi khac o day chi doi duong dan, khong chep du lieu, nen HAK se mo ra trong tron.
  Doi noi luu bang "Doi thu muc du lieu.cmd" (co chep du lieu). }
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = DataPage.ID) and HasData(CurrentDataRoot());
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoDirInfo + NewLine + NewLine + 'Thu muc luu so sach:' + NewLine + Space + DataPage.Values[0];
  if HasData(DataPage.Values[0]) then
    Result := Result + NewLine + Space + '(da co so sach, duoc giu nguyen)';
  if MemoTasksInfo <> '' then
    Result := Result + NewLine + NewLine + MemoTasksInfo;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Lines: TArrayOfString;
  Why: String;
begin
  if CurStep = ssPostInstall then
  begin
    ForceDirectories(ExpandConstant('{localappdata}\HAK'));
    ForceDirectories(DataPage.Values[0]);
    { UTF-8 khong BOM: ten thu muc co the co dau tieng Viet; cac tep .cmd doc bang "chcp 65001". }
    SetArrayLength(Lines, 1);
    Lines[0] := DataPage.Values[0];
    SaveStringsToUTF8FileWithoutBOM(LocationFile(), Lines, False);
    if ServiceInstalled() then
      Sc('start HakErp')
    else if WizardIsTaskSelected('service') then
    begin
      Why := ServiceCommand('--service-install', DataPage.Values[0]);
      if Why <> '' then
      begin
        Log('service-install: ' + Why);
        SuppressibleMsgBox('Chuong trinh da cai xong nhung CHUA cai duoc dich vu Windows. ERP van mo duoc bang bieu tuong.' + #13#10 + #13#10 + Why + #13#10 + #13#10 +
          'Cai lai sau: Start Menu, "WATER ERP - Cai dich vu Windows".', mbError, MB_OK, IDOK);
      end;
    end;
  end;
end;

{ Go chuong trinh ma de lai dich vu thi Windows se mai tim mot tep khong con. Khong go duoc dich vu thi khong go chuong trinh. }
function InitializeUninstall(): Boolean;
var
  Why: String;
begin
  Result := True;
  if not ServiceInstalled() then
    Exit;
  if SuppressibleMsgBox('ERP dang cai dang dich vu Windows. Dung va go dich vu cung chuong trinh? Du lieu duoc giu nguyen. Windows co the hoi quyen quan tri.', mbConfirmation, MB_YESNO, IDYES) <> IDYES then
  begin
    Result := False;
    Exit;
  end;
  Why := ServiceCommand('--service-remove', '');
  if Why <> '' then
  begin
    Log('service-remove: ' + Why);
    SuppressibleMsgBox('Chua go duoc dich vu nen chua go chuong trinh.' + #13#10 + #13#10 + Why, mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usDone) and not UninstallSilent then
    MsgBox('Da go chuong trinh WATER ACCOUNTING OFFLINE ERP.' + #13#10 + #13#10 + 'DU LIEU DUOC GIU NGUYEN tai:' + #13#10 + CurrentDataRoot() + #13#10 + #13#10 +
      'Chuong trinh khong xoa du lieu. Muon xoa, hay tu xoa thu muc do sau khi da sao luu.', mbInformation, MB_OK);
end;
