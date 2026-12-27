@echo off
rem WATER ACCOUNTING OFFLINE ERP - doi thu muc luu du lieu (chi dung chu khong dau; CRLF). Du lieu CU duoc CHEP sang noi moi va GIU NGUYEN o cho cu den khi ban tu xoa.
setlocal
cd /d "%~dp0"
rem data-location.txt luu UTF-8 (ten thu muc co the co dau tieng Viet): doi bang ma truoc khi doc.
chcp 65001 >nul
set "LOC=%LOCALAPPDATA%\HAK\data-location.txt"
set "OLD=%LOCALAPPDATA%\HAK"
if exist "%LOC%" set /p OLD=<"%LOC%"
echo Thu muc du lieu hien tai: %OLD%
rem Dich vu ghi san duong dan du lieu luc cai: doi o day ma khong cai lai thi dich vu va bieu tuong mo hai so khac nhau.
sc query HakErp >nul 2>nul && (echo ERP dang cai dang dich vu Windows. Chay "Go dich vu Windows.cmd", doi thu muc, roi chay "Cai dich vu Windows.cmd". Khong doi gi. & pause & exit /b 1)
rem Chep luc HAK dang ghi co the ra ban CSDL hong.
tasklist /fi "imagename eq HAK.exe" | find /i "HAK.exe" >nul && (echo ERP dang chay. Dong cua so "WATER ACCOUNTING OFFLINE ERP" tren thanh tac vu roi chay lai tep nay. Khong doi gi. & pause & exit /b 1)
set "NEW="
set /p NEW=Thu muc du lieu MOI (vi du D:\HAK-DuLieu): 
if "%NEW%"=="" (echo Khong doi gi. & pause & exit /b 1)
if /i "%NEW%"=="%OLD%" (echo Trung thu muc cu. Khong doi gi. & pause & exit /b 1)
rem Chay tu PowerShell 7 thi bien nay tro sang thu vien cua ban 7, Windows PowerShell khong nap duoc lenh cua no. Bo trong de no tu lay mac dinh.
set "PSModulePath="
rem Noi moi nam trong noi cu (hoac nguoc lai): xoa thu muc cu sau nay se mat luon so sach moi.
powershell -NoProfile -Command "$o=[IO.Path]::GetFullPath($env:OLD).TrimEnd('\')+'\'; $n=[IO.Path]::GetFullPath($env:NEW).TrimEnd('\')+'\'; if ($o.StartsWith($n,'OrdinalIgnoreCase') -or $n.StartsWith($o,'OrdinalIgnoreCase')) { exit 3 }" <nul
if errorlevel 1 (echo Thu muc moi va thu muc cu nam trong nhau, hoac duong dan khong hop le. Chon thu muc rieng. Khong doi gi. & pause & exit /b 1)
if not exist "%NEW%" mkdir "%NEW%"
if not exist "%NEW%" (echo Khong tao duoc thu muc %NEW%. & pause & exit /b 1)
rem Noi moi da co so sach: KHONG chep de len. Chi chuyen sang dung so sach do khi nguoi dung dong y.
if exist "%NEW%\Production\hak.db" goto existing
if exist "%NEW%\Test\hak.db" goto existing
for %%e in (Production Test) do if exist "%OLD%\%%e" (
  echo Dang chep %%e ...
  robocopy "%OLD%\%%e" "%NEW%\%%e" /E /COPY:DAT /R:2 /W:2 /NFL /NDL /NJH /NJS >nul
  if errorlevel 8 (echo LOI khi chep %%e. Khong doi gi. & pause & exit /b 1)
)
echo Dang doi chieu tung tep ...
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; function HashOf($p) { $r=[IO.File]::OpenRead($p); try { [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($r)) } finally { $r.Dispose() } }; foreach ($e in 'Production','Test') { $s=Join-Path $env:OLD $e; if (Test-Path -LiteralPath $s) { $s=(Get-Item -LiteralPath $s).FullName; foreach ($f in Get-ChildItem -LiteralPath $s -Recurse -File -Force) { $t=Join-Path (Join-Path $env:NEW $e) $f.FullName.Substring($s.Length+1); if ((HashOf $f.FullName) -ne (HashOf $t)) { Write-Host $f.FullName; exit 4 } } } }" <nul
if errorlevel 1 (echo LOI: ban chep khong giong ban goc, hoac chua doi chieu duoc. Van dung thu muc cu %OLD%. Xoa ban chep do dang trong %NEW% roi chay lai. & pause & exit /b 1)
>"%LOC%" echo %NEW%
echo.
echo Da chep va doi chieu du lieu sang %NEW%, da ghi nho thu muc moi.
echo Mo ERP bang bieu tuong, kiem tra du lieu dung, roi moi xoa hai thu muc con Production va Test trong %OLD% neu muon.
echo KHONG xoa tep %LOC%: tep nay ghi noi dang luu so sach.
pause
exit /b 0

:existing
echo.
echo %NEW% DA CO SO SACH. Se khong chep gi de khong ghi de len so sach do.
set "ANS="
set /p ANS=Go C de ERP dung so sach dang co o do, phim khac de thoi: 
if /i not "%ANS%"=="C" (echo Khong doi gi. & pause & exit /b 1)
>"%LOC%" echo %NEW%
echo Da chuyen sang dung so sach o %NEW%. So sach o %OLD% giu nguyen.
pause
