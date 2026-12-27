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
Name: "autostart"; Description: "Tu chay khi dang nhap Windows (can khi may khac truy cap vao may nay)"; GroupDescription: "Khoi dong:"; Flags: unchecked

[InstallDelete]
; Tep giao dien co ten kem ma bam nen moi ban mot ten: xoa ban cu truoc khi chep (chi thu muc chuong trinh, khong dung du lieu).
Type: filesandordirs; Name: "{app}\wwwroot"
; Bieu tuong mang ten cu cua ban truoc: xoa de khong con hai bieu tuong cho cung mot chuong trinh.
Type: files; Name: "{autoprograms}\HAK Accounting.lnk"
Type: files; Name: "{autoprograms}\HAK Accounting - thu nghiem.lnk"
Type: files; Name: "{autoprograms}\HAK - Khoi phuc mat khau quan tri.lnk"
Type: files; Name: "{autodesktop}\HAK Accounting.lnk"

[Files]
Source: "..\..\artifacts\HAK\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\WATER ACCOUNTING OFFLINE ERP"; Filename: "{app}\Chay HAK.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
Name: "{autoprograms}\WATER ACCOUNTING OFFLINE ERP - thu nghiem"; Filename: "{app}\Chay HAK - thu nghiem.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
Name: "{autoprograms}\WATER ERP - Khoi phuc mat khau quan tri"; Filename: "{app}\Khoi phuc mat khau quan tri.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\HAK.exe"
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
begin
  if CurStep = ssPostInstall then
  begin
    ForceDirectories(ExpandConstant('{localappdata}\HAK'));
    ForceDirectories(DataPage.Values[0]);
    { UTF-8 khong BOM: ten thu muc co the co dau tieng Viet; cac tep .cmd doc bang "chcp 65001". }
    SetArrayLength(Lines, 1);
    Lines[0] := DataPage.Values[0];
    SaveStringsToUTF8FileWithoutBOM(LocationFile(), Lines, False);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usDone) and not UninstallSilent then
    MsgBox('Da go chuong trinh WATER ACCOUNTING OFFLINE ERP.' + #13#10 + #13#10 + 'DU LIEU DUOC GIU NGUYEN tai:' + #13#10 + CurrentDataRoot() + #13#10 + #13#10 +
      'Chuong trinh khong xoa du lieu. Muon xoa, hay tu xoa thu muc do sau khi da sao luu.', mbInformation, MB_OK);
end;
