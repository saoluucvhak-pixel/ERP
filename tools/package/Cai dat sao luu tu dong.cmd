@echo off
rem HAK - cai dat sao luu tu dong hang ngay (CHI dung chu khong dau; tep nay luu CRLF).
rem Hoi: mat khau sao luu (>= 12 ky tu), gio sao luu, thu muc chep them ra NGOAI may nay (o mang, USB, thu muc dong bo).
rem Luu vao bien moi truong CUA TAI KHOAN WINDOWS NAY (setx). Mat khau sao luu: cat rieng, mat la mat ban sao luu.
rem Cach nen dung: HAK > Quan tri > Sao luu > Cai dat sao luu tu dong. Neu da luu o do thi cac gia tri dat bang tep nay KHONG con tac dung.
setlocal
rem Bien dat bang setx chi tai khoan Windows nay doc duoc, dich vu khong thay.
sc query HakErp >nul 2>nul && (echo ERP dang cai dang dich vu Windows. Cai sao luu trong phan mem: Quan tri, Sao luu, Cai dat sao luu tu dong. Khong doi gi. & pause & exit /b 1)
echo.
echo === CAI DAT SAO LUU TU DONG HAK ===
rem Mat khau doc va ghi trong MOT lenh PowerShell, khong qua bien cmd: mat khau co dau nhay kep, dau va, dau mu hay dau phan tram van giu nguyen.
powershell -NoProfile -Command "$s=Read-Host 'Mat khau sao luu (>=12 ky tu)' -AsSecureString; $b=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($s); try { $p=[Runtime.InteropServices.Marshal]::PtrToStringBSTR($b) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b) }; if ($p.Length -lt 12) { exit 1 }; [Environment]::SetEnvironmentVariable('HAK_BACKUP_PASSPHRASE', $p, 'User'); exit 0"
if errorlevel 1 (echo Mat khau phai tu 12 ky tu. Khong thay doi gi. & pause & exit /b 1)
set "BTIME=22:00"
set /p BTIME=Gio sao luu hang ngay HH:mm [22:00]: 
set "COPY="
set /p COPY=Thu muc chep them ra ngoai may nay (vd D:\SaoLuuHAK hoac \\may-chu\sao-luu), de trong neu chua co: 
setx Hak__AutoBackup__Enabled true >nul
setx Hak__AutoBackup__Time "%BTIME%" >nul
if defined COPY setx Hak__AutoBackup__CopyPath "%COPY%" >nul
echo.
echo Da cai dat. Hay TAT HAK va mo lai bang "Chay HAK.cmd" de ap dung.
echo Luu y: neu da luu cai dat trong HAK ^> Quan tri ^> Sao luu thi HAK dung cai dat do.
echo Kiem tra: HAK ^> Quan tri ^> Sao luu (muc "Sao luu tu dong").
pause
