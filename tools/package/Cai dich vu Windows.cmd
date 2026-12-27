@echo off
rem Cai ERP thanh dich vu Windows (HakErp): tu chay khi bat may, ke ca khi chua ai dang nhap. Dung cung du lieu voi "Chay HAK.cmd".
rem Chi dung chu khong dau va xuong dong CRLF: cmd.exe doc sai tep UTF-8 / LF.
cd /d "%~dp0"
rem Thu muc du lieu do nguoi dung chon (file nam NGOAI thu muc chuong trinh nen go chuong trinh khong mat). Khong co file thi dung %LOCALAPPDATA%\HAK.
rem data-location.txt luu UTF-8 (ten thu muc co the co dau tieng Viet): doi bang ma truoc khi doc.
chcp 65001 >nul
if exist "%LOCALAPPDATA%\HAK\data-location.txt" set /p Hak__DataRoot=<"%LOCALAPPDATA%\HAK\data-location.txt"
set Hak__Environment=Production
echo Dong cua so ERP dang mo (neu co) truoc khi tiep tuc. Windows se hoi quyen quan tri mot lan.
pause
"%~dp0HAK.exe" --service-install
if errorlevel 1 (echo. & echo CHUA CAI XONG. Du lieu khong doi. & pause & exit /b 1)
rem Dich vu da lo viec tu chay: bo bieu tuong tu chay khi dang nhap de khong co hai cach cung luc.
del "%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\WATER ACCOUNTING OFFLINE ERP.lnk" >nul 2>nul
echo Mo ERP bang bieu tuong nhu truoc, hoac vao http://127.0.0.1:5080/
pause
