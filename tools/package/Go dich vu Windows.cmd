@echo off
rem Go dich vu Windows cua ERP, tro ve chay bang bieu tuong. Khong dung toi du lieu.
rem Chi dung chu khong dau va xuong dong CRLF: cmd.exe doc sai tep UTF-8 / LF.
cd /d "%~dp0"
echo Moi nguoi dang lam viec tren ERP phai luu va thoat truoc. Windows se hoi quyen quan tri mot lan.
pause
"%~dp0HAK.exe" --service-remove
pause
