@echo off
rem HAK - doi thu muc luu du lieu (chi dung chu khong dau; CRLF). Du lieu CU duoc CHEP sang noi moi va GIU NGUYEN o cho cu den khi ban tu xoa.
setlocal
cd /d "%~dp0"
rem data-location.txt luu UTF-8 (ten thu muc co the co dau tieng Viet): doi bang ma truoc khi doc.
chcp 65001 >nul
set "LOC=%LOCALAPPDATA%\HAK\data-location.txt"
set "OLD=%LOCALAPPDATA%\HAK"
if exist "%LOC%" set /p OLD=<"%LOC%"
echo Thu muc du lieu hien tai: %OLD%
rem Chep luc HAK dang ghi co the ra ban CSDL hong.
tasklist /fi "imagename eq HAK.exe" | find /i "HAK.exe" >nul && (echo HAK dang chay. Dong cua so "HAK" tren thanh tac vu roi chay lai tep nay. Khong doi gi. & pause & exit /b 1)
set "NEW="
set /p NEW=Thu muc du lieu MOI (vi du D:\HAK-DuLieu): 
if "%NEW%"=="" (echo Khong doi gi. & pause & exit /b 1)
if /i "%NEW%"=="%OLD%" (echo Trung thu muc cu. Khong doi gi. & pause & exit /b 1)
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
>"%LOC%" echo %NEW%
echo.
echo Da chep du lieu sang %NEW% va ghi nho thu muc moi.
echo Mo HAK bang "Chay HAK.cmd", kiem tra du lieu dung, roi tu xoa thu muc cu %OLD% neu muon.
pause
exit /b 0

:existing
echo.
echo %NEW% DA CO SO SACH. Se khong chep gi de khong ghi de len so sach do.
set "ANS="
set /p ANS=Go C de HAK dung so sach dang co o do, phim khac de thoi: 
if /i not "%ANS%"=="C" (echo Khong doi gi. & pause & exit /b 1)
>"%LOC%" echo %NEW%
echo Da chuyen sang dung so sach o %NEW%. So sach o %OLD% giu nguyen.
pause
