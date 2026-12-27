@echo off
rem WATER ACCOUNTING OFFLINE ERP - chay tren may nay (SQLite), moi truong Production.
rem Du lieu: %LOCALAPPDATA%\HAK\Production\hak.db ; sao luu: %LOCALAPPDATA%\HAK\Production\backups
rem Production chi cho ghi so khi che do ke toan cua cong ty da duoc xac minh (docs/08).
rem Chi dung chu khong dau va xuong dong CRLF: cmd.exe doc sai tep UTF-8 / LF.
cd /d "%~dp0"
rem Thu muc du lieu do nguoi dung chon (file nam NGOAI thu muc chuong trinh nen go chuong trinh khong mat). Khong co file thi dung %LOCALAPPDATA%\HAK.
rem data-location.txt luu UTF-8 (ten thu muc co the co dau tieng Viet): doi bang ma truoc khi doc.
chcp 65001 >nul
if exist "%LOCALAPPDATA%\HAK\data-location.txt" set /p Hak__DataRoot=<"%LOCALAPPDATA%\HAK\data-location.txt"
set URL=http://127.0.0.1:5080/
set Hak__Environment=Production
rem Dang chay san thi chi mo trinh duyet, khong chay them ban thu hai.
curl.exe -s -o nul --max-time 2 %URL%api/setup/status && goto open
rem Da cai dang dich vu Windows (HakErp): chi mo dich vu, khong chay them ban thu hai tren cung du lieu.
sc query HakErp >nul 2>nul && goto service
start "WATER ACCOUNTING OFFLINE ERP" /min "%~dp0HAK.exe" --urls http://127.0.0.1:5080
echo Dang khoi dong ERP, vui long cho (lan dau co the mat 20-60 giay)...
set /a n=0
:wait
timeout /t 1 /nobreak >nul
curl.exe -s -o nul --max-time 2 %URL%api/setup/status && goto open
set /a n+=1
if %n% lss 90 goto wait
echo.
echo KHONG KHOI DONG DUOC ERP sau 90 giay.
echo Hay chup man hinh cua so "WATER ACCOUNTING OFFLINE ERP" (dang thu nho tren thanh tac vu) va gui cho bo phan ho tro.
pause
exit /b 1
:service
echo ERP duoc cai dang dich vu Windows. Dang cho dich vu san sang...
sc start HakErp >nul 2>nul
set /a n=0
:waitservice
timeout /t 1 /nobreak >nul
curl.exe -s -o nul --max-time 2 %URL%api/setup/status && goto open
set /a n+=1
if %n% lss 90 goto waitservice
echo.
echo DICH VU HakErp KHONG TRA LOI sau 90 giay. Khong mo them ban thu hai de tranh hai ban cung ghi mot so sach.
echo Xem ly do: Event Viewer, Windows Logs, Application, nguon HakErp hoac .NET Runtime.
echo Doi mat khau PostgreSQL xong ma chua khai lai: chay "Doi ket noi PostgreSQL.cmd".
pause
exit /b 1
:open
rem Tu chay khi dang nhap Windows (/nen): chi bat may chu, khong mo trinh duyet.
if /i "%~1"=="/nen" exit /b 0
rem Ve mot lan cho che do "Mo truc tiep": chi tai khoan Windows nay doc duoc khoa. Dang dung che do dang nhap thi ve khong co tac dung.
set TICKET=
for /f "delims=" %%t in ('""%~dp0HAK.exe" --direct-ticket" 2^>nul') do set TICKET=%%t
if defined TICKET (start "" "%URL%#direct=%TICKET%") else (start "" %URL%)
echo.
echo ERP dang chay tai %URL%
sc query HakErp 2>nul | find ": 4 " >nul && (echo ERP dang chay dang dich vu Windows, khong co cua so de dong.) || (echo De tat: dong cua so "WATER ACCOUNTING OFFLINE ERP" dang thu nho tren thanh tac vu.)
timeout /t 8 >nul
