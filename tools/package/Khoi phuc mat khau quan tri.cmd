@echo off
rem Dat lai mat khau quan tri he thong (docs/08 muc 8). Tat HAK truoc khi chay. Hanh dong duoc ghi nhat ky kiem toan.
cd /d "%~dp0"
rem Thu muc du lieu do nguoi dung chon (file nam NGOAI thu muc chuong trinh nen go chuong trinh khong mat). Khong co file thi dung %LOCALAPPDATA%\HAK.
rem data-location.txt luu UTF-8 (ten thu muc co the co dau tieng Viet): doi bang ma truoc khi doc.
chcp 65001 >nul
if exist "%LOCALAPPDATA%\HAK\data-location.txt" set /p Hak__DataRoot=<"%LOCALAPPDATA%\HAK\data-location.txt"
set Hak__Environment=Production
rem Dang cai dang dich vu Windows thi dung dich vu truoc, xong mo lai.
set SERVICE=
sc query HakErp >nul 2>nul && set SERVICE=1
if defined SERVICE sc stop HakErp >nul 2>nul
if defined SERVICE timeout /t 5 /nobreak >nul
set /p HAKUSER=Ten dang nhap quan tri: 
"%~dp0HAK.exe" --reset-admin-password %HAKUSER%
if defined SERVICE sc start HakErp >nul 2>nul && echo Da mo lai dich vu ERP.
pause
